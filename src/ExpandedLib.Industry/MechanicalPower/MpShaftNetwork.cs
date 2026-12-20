using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>
/// The physical shaft network, type "mpshaft": one rigid run whose nodes, joints and implicit step live in a
/// <see cref="MpShaftStore"/>. Runs merge by momentum, a split keeps the run's speed, and a run with a node in an
/// unloaded chunk holds still whole.
/// </summary>
internal sealed class MpShaftNetwork(BlockNetworkModSystem system)
  : BlockNetwork(system),
    INetworkPlacementCheck
#if GAME_GE_1_22
    ,
    ExpandedLib.Recording.IRecordedRun
#endif
{
  public override string NetworkType => "mpshaft";

  /// <summary>Milliseconds between the run's steps.</summary>
  internal const int IntervalMs = 200;

  public override int StepIntervalMs => IntervalMs;

  public override bool SupportsPartialSplit => true;

  private float _pendingInertia;
  private float _pendingSpeed;
  private readonly Dictionary<NodeKey, MpShaftRunState> _pending = [];

  // The nodes the last Sync took in at their own saved speeds, and those it took in at rest beside them, until BuildJoints joins them.
  private readonly HashSet<NodeKey> _restored = [];
  private readonly List<NodeKey> _unsaved = [];
  private float _clockS;
  private long _steps;
  private readonly MpReadingGate _gate = new();
  private readonly GameClockCursor _clock = new();
  private bool _jointsStale = true;
  private readonly List<(int Edge, IMpEnergyLink Link)> _links = [];
  private readonly Dictionary<IMpEnergyLink, int> _slipping = [];
  private readonly Dictionary<IMpEnergyLink, bool> _built = [];
  private readonly HashSet<IMpEnergyLink> _catching = [];
  private readonly Dictionary<IMpEnergyLink, float> _catch = [];

  // The torque, N*m at the input's own speed, each link released over its cap would have carried locked; held while it slips.
  private readonly Dictionary<IMpEnergyLink, float> _demand = [];

  // The share of its catch torque each catch cut down by MeetCatches carries in the store this step.
  private readonly Dictionary<IMpEnergyLink, float> _met = [];
  private int _edgesSolved;
  private const int AngleSendTicks = 5;
  private const float AngleSendMoved = 0.02f;
  private NodeKey?[] _anchors = [];
  private float[] _sentSpeed = [];
  private int _anchorTopology = -1;
  private float[] _drawn = [];
  private IMpEnergyProducer?[] _producers = [];
  private int[] _senses = [];
  private Dictionary<NodeKey, float> _drawnByKey = [];

  // Each node's group momentum before BuildJoints last rebuilt the store, kg*m^2*rad/s, zero or more.
  private Dictionary<NodeKey, float> _heldByKey = [];
  private int _sendTicks;

  /// <summary>Overrides <c>MpShaftFailure</c> for this run when set.</summary>
  internal bool? FailureOverride { get; set; }

  /// <summary>The run's node store and joints.</summary>
  public MpShaftStore Store { get; private set; } = new();

  /// <summary>Reference speed of the run in rad/s, signed; of the fastest of its rigid parts while a slipping or open link holds them apart. A restored speed not yet taken into the store is mixed in by momentum.</summary>
  public float Speed {
    get {
      int group = FastestGroup();
      float own = group >= 0 ? Store.ReflectedInertia(group) : 0f;
      float live = group >= 0 ? Store.Speed(group) : 0f;
      var (pendingInertia, pendingMomentum) = PendingTotals();
      float total = own + pendingInertia;
      return total > 0f ? (own * live + pendingMomentum) / total : live;
    }
  }

  // The group with the largest speed in magnitude, the first of equals; -1 when the store has none.
  private int FastestGroup() {
    int fastest = Store.GroupCount - 1;
    for (int g = fastest - 1; g >= 0; g--)
      if (MathF.Abs(Store.Speed(g)) >= MathF.Abs(Store.Speed(fastest)))
        fastest = g;
    return fastest;
  }

#if GAME_GE_1_22
  float ExpandedLib.Recording.IRecordedRun.SpeedRadS => Speed;

  float ExpandedLib.Recording.IRecordedRun.TorqueNm
  {
    get
    {
      float torque = 0f;
      foreach (int node in Store.Nodes.Values)
        torque = MathF.Max(torque, Store.NodeTorque(node));
      return torque;
    }
  }
#endif

  /// <summary>The run's reading at node <paramref name="key"/> after the last tick.</summary>
  /// <returns><see cref="MpRunReading.None"/> when the run holds no such node.</returns>
  internal MpRunReading Read(NodeKey key) =>
    Store.Nodes.TryGetValue(key, out int node)
      ? new MpRunReading(Store.NodeSpeed(node), Store.AvailableTorque(node)) {
        DrawnSpeedRadS =
          Store.NodeSpeed(node) * (node < _drawn.Length ? _drawn[node] : 1f),
        DrawnSense = node < _drawn.Length && _drawn[node] < 0f ? -1 : 1,
        Step = _steps,
        AngleRad = Store.NodeAngle(node),
        SettlingSpeedRadS = Store.NodeSettling(node),
        LoadNm = Store.OpposingTorque(node),
      }
      : MpRunReading.None;

  /// <summary>The largest torque the joints of the cell at <paramref name="pos"/> carried after the last tick.</summary>
  /// <param name="pos">The cell; each of its nodes in the run counts.</param>
  /// <returns>N*m at the node's own speed, zero or more; 0 when the run holds no node of the cell.</returns>
  public float NodeTorqueNm(BlockPos pos) {
    float torque = 0f;
    foreach (var (key, node) in Store.Nodes)
      if (key.Pos.Equals(pos))
        torque = MathF.Max(torque, Store.NodeTorque(node));
    return torque;
  }

  /// <summary>The speed of the cell at <paramref name="pos"/> after the last tick.</summary>
  /// <param name="pos">The cell; its first node in the run counts.</param>
  /// <returns>rad/s, signed, at the node's own speed (its run's reference speed times its gear ratio); 0 when the run holds no node of the cell.</returns>
  public float NodeSpeedRadS(BlockPos pos) {
    foreach (var (key, node) in Store.Nodes)
      if (key.Pos.Equals(pos))
        return Store.NodeSpeed(node);
    return 0f;
  }

  /// <summary>The torque the link block at <paramref name="pos"/> carried from its input to its output after the last tick; while the link slips, the torque it slips at.</summary>
  /// <param name="pos">The cell of the link's entity; the first link of the run with a port in it counts.</param>
  /// <returns>N*m at the output port's own speed, zero or more; 0 when the run holds no link at the cell.</returns>
  public float CarriedNm(BlockPos pos) {
    foreach (var (edge, link) in _links)
      if (link.From.Pos.Equals(pos) || link.To.Pos.Equals(pos)) {
        float ratio = Store.RatioOf(Store.IndexOf(link.To));
        return edge < _edgesSolved && ratio != 0f
          ? MathF.Abs(Store.EdgeTorque(edge) / ratio)
          : 0f;
      }
    foreach (var link in _slipping.Keys)
      if (
        Store.Nodes.ContainsKey(link.From)
        && Store.Nodes.ContainsKey(link.To)
        && (link.From.Pos.Equals(pos) || link.To.Pos.Equals(pos))
      )
        return MathF.Max(0f, SlipNm(link, SlipEnds(link).Delta));
    return 0f;
  }

  /// <summary>The largest torque a link with a port in the cell at <paramref name="pos"/> puts on the line that drives it after the last tick; while a link slips, the torque it slips at.</summary>
  /// <param name="pos">The cell of a port of the link.</param>
  /// <returns>N*m at the driving end's own speed, zero or more; 0 when the run holds no link at the cell.</returns>
  public float DragNm(BlockPos pos) {
    float drag = 0f;
    foreach (var (edge, link) in _links)
      if (
        edge < _edgesSolved
        && (link.From.Pos.Equals(pos) || link.To.Pos.Equals(pos))
      ) {
        float torque = Store.EdgeTorque(edge);
        float ratio = Store.RatioOf(
          Store.IndexOf(torque >= 0f ? link.From : link.To)
        );
        if (ratio != 0f)
          drag = MathF.Max(drag, MathF.Abs(torque / ratio));
      }
    foreach (var link in _slipping.Keys)
      if (
        Store.Nodes.ContainsKey(link.From)
        && Store.Nodes.ContainsKey(link.To)
        && (link.From.Pos.Equals(pos) || link.To.Pos.Equals(pos))
      )
        drag = MathF.Max(drag, SlipNm(link, SlipEnds(link).Delta));
    return drag;
  }

  /// <summary>The torque a link with a port in the cell at <paramref name="pos"/> was asked to carry locked when it last started to slip over its <see cref="IMpEnergyLink.CapNm"/>; held until it stops slipping.</summary>
  /// <param name="pos">The cell of a port of the link; of several such links slipping over their caps, the largest demand counts.</param>
  /// <returns>N*m at the link's input node's own speed, above its cap; 0 when the run holds no such link, while it holds or is open, and while it slips for another reason than its cap: freewheeling, engaged with its sides apart, or refused by the run.</returns>
  public float DemandNm(BlockPos pos) {
    float demand = 0f;
    foreach (var (link, nm) in _demand)
      if (link.From.Pos.Equals(pos) || link.To.Pos.Equals(pos))
        demand = MathF.Max(demand, nm);
    return demand;
  }

  private (float Inertia, float Momentum) PendingTotals() {
    float inertia = _pendingInertia;
    float momentum = _pendingInertia * _pendingSpeed;
    foreach (var run in _pending.Values) {
      inertia += run.Inertia;
      momentum += run.Inertia * run.Speed;
    }
    return (inertia, momentum);
  }

  public override void OnTick(
    IBlockAccessor world,
    float dt,
    BlockNetworkModSystem manager
  ) {
    double now = manager.ServerWorld?.Calendar?.TotalHours ?? -1d;
    float hours = (float)_clock.Advance(now);
    if (dt <= 0f)
      return;
    if (NodeKeys.Any(k => world.GetChunkAtBlockPos(k.Pos) == null)) {
      SendAngles(world, true);
      return;
    }
    Sync(world);
    if (_built.Any(b => b.Key.Engaged != b.Value))
      _jointsStale = true;
    if (_jointsStale)
      BuildJoints(world);
    SetNodeData(world);
    MeetCatches(dt);
    for (int pass = 0; pass < 2 && ReleaseOverCap(dt); pass++) {
      BuildJoints(world);
      SetNodeData(world);
      MeetCatches(dt);
    }
    StepSplit(world, dt, MathF.Max(0f, hours));
    Store.SolveSettling(DriveAt);
    TakeLines(world);
    AccrueStrain(world, MathF.Max(0f, hours));
    _clockS += dt;
    _steps++;
    foreach (var (key, node) in Store.Nodes) {
      if (EntityOf(world, key.Pos) is not IMpEnergySegment segment)
        continue;
      float torque =
        Store.NodeResidualTorque(node) + Store.NodeDeclaredTorque(node);
      var reading = new MpSegmentReading(
        torque,
        segment.RatingNm,
        segment.Strain,
        Store.NodeSpeed(node),
        segment.Size
      );
      if (_gate.TryAdmit(key, reading, _clockS, out var admitted))
        segment.StoreReading(admitted);
    }
    int fastest = FastestGroup();
    State = new MpShaftRunState(
      fastest >= 0 ? Store.Speed(fastest) : 0f,
      fastest >= 0 ? Store.ReflectedInertia(fastest) : 0f
    );
    BroadcastUpdate(world);
    SendAngles(world, false);
  }

  // Tells every client each run's angle and speed: all runs every AngleSendTicks ticks, and at once when a run's speed has moved by more than AngleSendMoved of it or stopped. A suspended run is sent at speed 0.
  private void SendAngles(IBlockAccessor world, bool suspended) {
    if (Store.GroupCount == 0)
      return;
    if (_anchorTopology != Store.Topology)
      RefreshAnchors(world);
    int[] runs =
    [
      .. Enumerable.Range(0, _anchors.Length).Where(g => _anchors[g] != null),
    ];
    float[] speeds = [.. runs.Select(g => suspended ? 0f : Store.Speed(g))];
    bool due = ++_sendTicks >= AngleSendTicks;
    for (int i = 0; i < runs.Length && !due; i++)
      due = SpeedMoved(_sentSpeed[runs[i]], speeds[i]);
    if (!due)
      return;
    _sendTicks = 0;
    for (int i = 0; i < runs.Length; i++)
      _sentSpeed[runs[i]] = speeds[i];
    MpRunAngles.Send(
      new MpRunAnglePacket {
        X = [.. runs.Select(g => _anchors[g]!.Value.Pos.X)],
        Y = [.. runs.Select(g => _anchors[g]!.Value.Pos.Y)],
        Z = [.. runs.Select(g => _anchors[g]!.Value.Pos.Z)],
        Slot = [.. runs.Select(g => (int)_anchors[g]!.Value.Slot)],
        Angle = [.. runs.Select(Store.Angle)],
        Speed = speeds,
      }
    );
  }

  private static bool SpeedMoved(float sent, float speed) =>
    float.IsNaN(sent)
    || (speed == 0f && sent != 0f)
    || MathF.Abs(speed - sent)
      > AngleSendMoved * MathF.Max(MathF.Abs(sent), 1f);

  // A run is named by its least node key, which survives the renumbering of groups; each cell's turning parts are told theirs.
  private void RefreshAnchors(IBlockAccessor world) {
    _anchors = new NodeKey?[Store.GroupCount];
    _sentSpeed = new float[Store.GroupCount];
    Array.Fill(_sentSpeed, float.NaN);
    foreach (var (key, node) in Store.Nodes) {
      int g = Store.GroupOf(node);
      if (_anchors[g] is not { } least || AnchorOrder(key, least) < 0)
        _anchors[g] = key;
    }
    (_drawn, int[] parts) = DrawnSenses(world);
    KeepDrawnSenses(parts);
    foreach (var (key, node) in Store.Nodes)
      EntityOf(world, key.Pos)
        ?.GetBehavior<BEBehaviorTurningParts>()
        ?.SetRun(
          key.Slot,
          _anchors[Store.GroupOf(node)]!.Value,
          Store.RatioOf(node) * _drawn[node]
        );
    _anchorTopology = Store.Topology;
    _sendTicks = AngleSendTicks;
  }

  // Each connected part keeps the drawn senses it had whatever its least key: they are negated when its reference node, the node drawn before whose group held the most momentum (the least such key on a tie), had the other sense. The store is not touched.
  private void KeepDrawnSenses(int[] parts) {
    var reference = new Dictionary<int, (float Held, NodeKey Key, int Node)>();
    foreach (var (key, node) in Store.Nodes) {
      if (!_drawnByKey.ContainsKey(key))
        continue;
      float held = _heldByKey.GetValueOrDefault(key);
      if (
        !reference.TryGetValue(parts[node], out var best)
        || held > best.Held
        || (held == best.Held && AnchorOrder(key, best.Key) < 0)
      )
        reference[parts[node]] = (held, key, node);
    }
    var flipped = reference
      .Where(r => _drawnByKey[r.Value.Key] * _drawn[r.Value.Node] < 0f)
      .Select(r => r.Key)
      .ToHashSet();
    for (int n = 0; n < _drawn.Length; n++)
      if (flipped.Contains(parts[n]))
        _drawn[n] = -_drawn[n];
    _drawnByKey = Store.Nodes.ToDictionary(n => n.Key, n => _drawn[n.Value]);
  }

  // The drawn sense of each node in the built layout, by a walk over every joint and every link in any state from the least key of each connected component, and the component each node is in, named by its root's index; the first sense a node is reached with stands, and no run's split or a link's state changes it.
  private (float[] Drawn, int[] Parts) DrawnSenses(IBlockAccessor world) {
    var keys = new NodeKey[Store.NodeCount];
    foreach (var (key, node) in Store.Nodes)
      keys[node] = key;
    var around = new List<(int Far, BlockFacing? Own, BlockFacing? Theirs)>[
      keys.Length
    ];
    for (int n = 0; n < keys.Length; n++)
      around[n] = [];
    for (int e = 0; e < Store.EdgeCount; e++) {
      var (a, b, faceA, faceB) = Store.EdgeAt(e);
      around[a].Add((b, faceA, faceB));
      around[b].Add((a, faceB, faceA));
    }
    foreach (var link in _built.Keys)
      if (
        Store.Nodes.TryGetValue(link.From, out int from)
        && Store.Nodes.TryGetValue(link.To, out int to)
      ) {
        around[from].Add((to, null, null));
        around[to].Add((from, null, null));
      }
    var drawn = new float[keys.Length];
    var parts = new int[keys.Length];
    var queue = new Queue<int>();
    var order = Comparer<NodeKey>.Create(AnchorOrder);
    foreach (
      int root in Enumerable.Range(0, keys.Length).OrderBy(n => keys[n], order)
    ) {
      if (drawn[root] != 0f)
        continue;
      drawn[root] = 1f;
      queue.Enqueue(root);
      while (queue.Count > 0) {
        int node = queue.Dequeue();
        parts[node] = root;
        foreach (
          var (far, own, theirs) in around[node]
            .OrderBy(j => keys[j.Far], order)
        ) {
          if (drawn[far] != 0f)
            continue;
          drawn[far] =
            drawn[node]
            * SenseAcross(world, keys[node], own)
            * SenseAcross(world, keys[far], theirs);
          queue.Enqueue(far);
        }
      }
    }
    for (int n = 0; n < drawn.Length; n++)
      if (drawn[n] == 0f)
        drawn[n] = 1f;
    return (drawn, parts);
  }

  private static int SenseAcross(
    IBlockAccessor world,
    NodeKey key,
    BlockFacing? face
  ) {
    if (face == null || EntityOf(world, key.Pos) is not { } be)
      return 1;
    var sense =
      be as IMpEnergySense
      ?? be.Behaviors.OfType<IMpEnergySense>().FirstOrDefault();
    return sense != null && sense.SenseAt(key.Slot, face) < 0 ? -1 : 1;
  }

  /// <summary>The block entity that answers for the node at <paramref name="pos"/>: the principal's when the cell is a structure filler hosting the node, otherwise the cell's own.</summary>
  private static BlockEntity? EntityOf(IBlockAccessor world, BlockPos pos) =>
    world.GetBlockEntity(pos)
      is BlockEntityStructureFiller { Principal: { } principal }
      ? world.GetBlockEntity(principal)
      : world.GetBlockEntity(pos);

  private static int AnchorOrder(NodeKey a, NodeKey b) {
    int order = a.Pos.X.CompareTo(b.Pos.X);
    if (order == 0)
      order = a.Pos.Y.CompareTo(b.Pos.Y);
    if (order == 0)
      order = a.Pos.Z.CompareTo(b.Pos.Z);
    return order != 0 ? order : a.Slot.CompareTo(b.Slot);
  }

  // The drive torque of a node at node speed v, as SetDrive stores it for the node's producer and applied sense.
  private float DriveAt(int node, float v) =>
    node < _producers.Length && _producers[node] is { } producer
      ? _senses[node] * MathF.Max(0f, producer.DriveTorque(_senses[node] * v))
      : 0f;

  private void SetNodeData(IBlockAccessor world) {
    if (_anchorTopology != Store.Topology)
      RefreshAnchors(world);
    if (_producers.Length != Store.NodeCount) {
      _producers = new IMpEnergyProducer?[Store.NodeCount];
      _senses = new int[Store.NodeCount];
    }
    foreach (var (edge, link) in _links) {
      int output = Store.IndexOf(link.To);
      float ratio = Store.RatioOf(output);
      float carried =
        edge < _edgesSolved && ratio != 0f
          ? Store.EdgeTorque(edge) / ratio
          : 0f;
      Store.SetMesh(output, link.Efficiency, carried);
    }
    foreach (var (key, node) in Store.Nodes) {
      var be = EntityOf(world, key.Pos);
      float inertia = (be as IMpEnergyStorage)?.Inertia ?? 0f;
      float rise = inertia - Store.InertiaOf(node);
      if (rise > 0f) {
        float n = Store.RatioOf(node);
        Store.Mix(Store.GroupOf(node), rise * n * n, 0f);
      }
      Store.SetInertia(node, inertia);
      float w = Store.NodeSpeed(node);
      var consumer =
        be as IMpEnergyConsumer
        ?? be?.Behaviors?.OfType<IMpEnergyConsumer>().FirstOrDefault();
      Store.SetStanding(
        node,
        ((be as IMpEnergySegment)?.StandingNm ?? 0f)
          + (consumer?.StandingNm ?? 0f)
      );
      Store.SetRating(node, (be as IMpEnergySegment)?.RatingNm ?? 0f);
      var producer =
        be as IMpEnergyProducer
        ?? be?.Behaviors?.OfType<IMpEnergyProducer>().FirstOrDefault();
      int sense = (producer?.DriveSense ?? 1) < 0 ? -1 : 1;
      if (_drawn[node] < 0f)
        sense = -sense;
      _producers[node] = producer;
      _senses[node] = sense;
      Store.SetDrive(
        node,
        producer?.DriveTorque(sense * w) ?? 0f,
        producer?.DriveSlope(sense * w) ?? 0f,
        sense
      );
      Store.SetLoad(
        node,
        consumer?.LoadTorque(w) ?? 0f,
        consumer?.LoadSlope(w) ?? 0f
      );
      if (consumer is IMpEnergyMeanLoad mean)
        Store.SetMeanLoad(node, mean.MeanLoadTorque(w));
      var declared =
        consumer as IMpEnergyReadingLoad
        ?? be?.Behaviors?.OfType<IMpEnergyReadingLoad>().FirstOrDefault();
      if (declared != null)
        Store.SetReadingLoad(node, declared.ReadingTorqueNm);
      else
        Store.ClearReadingLoad(node);
      Store.SetSlip(node, 0f);
    }
    _met.Clear();
    foreach (var (link, heading) in _slipping)
      AddLinkSlip(Store, link, heading, 1f);
  }

  // Adds scale times the torque a slipping link carries to the nodes at its two ends in store.
  private void AddLinkSlip(
    MpShaftStore store,
    IMpEnergyLink link,
    int heading,
    float scale
  ) {
    var (input, output, delta) = SlipEnds(link);
    float direction = delta != 0f ? MathF.Sign(delta) : heading;
    float torque =
      scale
      * MathF.Max(0f, SlipNm(link, delta != 0f ? delta : direction * 1e-6f));
    store.AddSlip(input, -direction * torque * DrawnOf(input));
    store.AddSlip(
      output,
      direction * torque * link.Ratio * link.Sign * DrawnOf(output)
    );
  }

  // A catch whose sides would cross within the step carries only the part that meets them at its end; after SetNodeData.
  private void MeetCatches(float dt) {
    foreach (var link in _catch.Keys) {
      if (!_slipping.TryGetValue(link, out int heading))
        continue;
      float gap = SlipEnds(link).Delta;
      var full = Store.Clone();
      full.Step(dt, float.PositiveInfinity);
      float carried = GapIn(full, link);
      if (gap == 0f || carried * gap > 0f)
        continue;
      var free = Store.Clone();
      AddLinkSlip(free, link, heading, -1f);
      free.Step(dt, float.PositiveInfinity);
      float left = GapIn(free, link);
      if (left * gap <= 0f || left == carried)
        continue;
      float share = left / (left - carried);
      AddLinkSlip(Store, link, heading, share - 1f);
      _met[link] = share;
    }
  }

  // Input over output speed in store, in each port's own drawn sense, as SlipEnds reads it in the run.
  private float GapIn(MpShaftStore store, IMpEnergyLink link) {
    int input = store.IndexOf(link.From);
    int output = store.IndexOf(link.To);
    return store.NodeSpeed(input) * DrawnOf(input)
      - store.NodeSpeed(output) * DrawnOf(output) * link.Ratio * link.Sign;
  }

  // The torque a slipping link carries: its catch, under the bound set when it entered with its sides apart, else its slip.
  private float SlipNm(IMpEnergyLink link, float relativeSpeed) =>
    _catch.TryGetValue(link, out float bound)
      ? link.CatchTorque(relativeSpeed, bound)
      : link.SlipTorque(relativeSpeed);

  // Input over output speed taken to the input's side, each in its port's own drawn sense; zero when the sides turn as the link's ratio holds them.
  private (int Input, int Output, float Delta) SlipEnds(IMpEnergyLink link) {
    int input = Store.IndexOf(link.From);
    int output = Store.IndexOf(link.To);
    float delta = OwnSpeed(input) - OwnSpeed(output) * link.Ratio * link.Sign;
    return (input, output, delta);
  }

  // A node's speed in its own drawn sense rather than its run anchor's.
  private float OwnSpeed(int node) => Store.NodeSpeed(node) * DrawnOf(node);

  // A node added since the last anchor refresh is taken in the sense of the run's frame.
  private float DrawnOf(int node) =>
    node >= 0 && node < _drawn.Length ? _drawn[node] : 1f;

  // Tries the step with every locked link held; a link that must carry more than its cap starts to slip, in the direction it would have carried. Returns true when any did.
  private bool ReleaseOverCap(float dt) {
    if (_links.Count == 0)
      return false;
    var trial = Store.Clone();
    trial.Step(dt, float.PositiveInfinity);
    trial.SolveTorquePath();
    bool released = false;
    foreach (var (edge, link) in _links) {
      float ratio = trial.RatioOf(trial.IndexOf(link.From));
      float carried = trial.EdgeTorque(edge);
      if (ratio == 0f)
        continue;
      int heading =
        MathF.Sign(carried)
        * MathF.Sign(ratio)
        * (int)DrawnOf(trial.IndexOf(link.From));
      float demand = MathF.Abs(carried / ratio);
      bool freewheels = link.Freewheels(heading);
      if (!freewheels && demand <= link.CapNm * 1.0001f)
        continue;
      _slipping[link] = heading;
      if (freewheels)
        _demand.Remove(link);
      else
        _demand[link] = demand;
      released = true;
    }
    return released;
  }

  // Steps the tick in parts: a slipping link whose sides cross the matched speed in a part is stepped only to the crossing, locked there if its holding torque is under its cap, and the rest of the tick is stepped locked.
  private void StepSplit(IBlockAccessor world, float dt, float hours) {
    float left = dt;
    var before = SlipSpeeds();
    for (int split = 0; ; split++) {
      var saved =
        before.Count > 0 && split <= _built.Count ? Store.Clone() : null;
      Store.Step(left, float.PositiveInfinity);
      if (saved == null || EarliestCrossing(before) is not var (link, fraction)) {
        Store.SolveTorquePath();
        _edgesSolved = Store.EdgeCount;
        AdvanceLinks(left, hours * left / dt, before);
        return;
      }
      Store = saved;
      float part = fraction * left;
      Store.Step(part, float.PositiveInfinity);
      Store.SolveTorquePath();
      _edgesSolved = Store.EdgeCount;
      AdvanceLinks(part, hours * part / dt, before);
      _slipping.Remove(link);
      _demand.Remove(link);
      _catching.Add(link);
      _jointsStale = true;
      left -= part;
      if (left <= 1e-5f)
        return;
      BuildJoints(world);
      SetNodeData(world);
      for (int pass = 0; pass < 2 && ReleaseOverCap(left); pass++) {
        BuildJoints(world);
        SetNodeData(world);
      }
      before = SlipSpeeds();
    }
  }

  // The slipping link whose sides crossed the matched speed earliest in the step just taken, and how far through the step that was.
  private (IMpEnergyLink Link, float Fraction)? EarliestCrossing(
    Dictionary<IMpEnergyLink, float> before
  ) {
    (IMpEnergyLink, float)? earliest = null;
    foreach (var (link, start) in before) {
      float end = SlipEnds(link).Delta;
      if (start * end >= 0f)
        continue;
      float fraction = start / (start - end);
      if (earliest is not var (_, soonest) || fraction < soonest)
        earliest = (link, fraction);
    }
    return earliest;
  }

  private Dictionary<IMpEnergyLink, float> SlipSpeeds() {
    var speeds = new Dictionary<IMpEnergyLink, float>();
    foreach (var link in _slipping.Keys)
      speeds[link] = SlipEnds(link).Delta;
    return speeds;
  }

  // Slipping links wear by the power they dissipate and lock again when their sides meet; worn-out links break.
  private void AdvanceLinks(
    float dt,
    float hours,
    Dictionary<IMpEnergyLink, float> before
  ) {
    bool failure = FailureOverride ?? ExlibValues.MpShaftFailure;
    foreach (var link in _built.Keys.ToList()) {
      float power = 0f;
      if (before.TryGetValue(link, out float start)) {
        var (input, output, delta) = SlipEnds(link);
        power =
          SlipNm(link, start)
          * _met.GetValueOrDefault(link, 1f)
          * (MathF.Abs(start) + MathF.Abs(delta))
          / 2f;
        float scale = MathF.Max(
          MathF.Abs(Store.NodeSpeed(input)),
          MathF.Abs(Store.NodeSpeed(output) * link.Ratio)
        );
        if (
          start != 0f
          && (
            start * delta <= 0f
            || (
              MathF.Abs(delta) < MathF.Abs(start)
              && MathF.Abs(delta) <= 0.01f * scale
            )
          )
        ) {
          _slipping.Remove(link);
          _demand.Remove(link);
          _catch.Remove(link);
          _catching.Add(link);
          _jointsStale = true;
        }
      }
      bool freewheeling = false;
      if (_slipping.TryGetValue(link, out int heading)) {
        float gap = SlipEnds(link).Delta;
        freewheeling = link.Freewheels(gap != 0f ? MathF.Sign(gap) : heading);
      }
      link.SetFreewheeling(
        freewheeling,
        Store.Nodes.TryGetValue(link.From, out int from) ? OwnSpeed(from) : 0f
      );
      if (
        _demand.TryGetValue(link, out float over)
        && _slipping.TryGetValue(link, out int sense)
      )
        link.Carried(over, sense >= 0, hours);
      link.Advance(dt, hours, power);
      if (!_slipping.ContainsKey(link) && _built[link])
        foreach (var (edge, edgeLink) in _links)
          if (edgeLink == link && edge < _edgesSolved) {
            int input = Store.IndexOf(link.From);
            float ratio = Store.RatioOf(Store.IndexOf(link.To));
            float inputRatio = Store.RatioOf(input);
            if (ratio != 0f && inputRatio != 0f) {
              float carried = Store.EdgeTorque(edge);
              float flow = carried * Store.NodeSpeed(input) / inputRatio;
              link.Carried(MathF.Abs(carried / ratio), flow >= 0f, hours);
            }
            break;
          }
      if (failure && link.WornOut) {
        link.Break();
        _jointsStale = true;
      }
    }
  }

  // Below this own speed in rad/s a side of a line-taking coupling counts as standing.
  private const float StandRadS = 0.01f;

  // Driver: the one powered side, else the turning one; taken while the driven side stands, or once at once by a
  // coupling not carried since both sides stood. Never while the run borders an unloaded chunk.
  private void TakeLines(IBlockAccessor world) {
    Dictionary<NodeKey, List<NodeKey>>? graph = null;
    bool? whole = null;
    foreach (var (link, engaged) in _built) {
      if (
        !engaged
        || link is not BEBehaviorMpOverrun { TakesLine: true } coupling
        || !Store.Nodes.TryGetValue(link.From, out int from)
        || !Store.Nodes.TryGetValue(link.To, out int to)
      )
        continue;
      float fromSpeed = OwnSpeed(from);
      float toSpeed = OwnSpeed(to);
      bool fromStands = MathF.Abs(fromSpeed) < StandRadS;
      bool toStands = MathF.Abs(toSpeed) < StandRadS;
      if (
        fromStands
        && toStands
        && coupling.Carried
        && (whole ??= Whole(world))
      )
        coupling.Carried = false;
      graph ??= PowerGraph();
      bool fromPowered = ReachesProducer(world, graph, link.From);
      bool toPowered = ReachesProducer(world, graph, link.To);
      if (!fromPowered && !toPowered)
        continue;
      bool fresh = !coupling.Carried && fromPowered != toPowered;
      bool fromDrives = fromPowered != toPowered ? fromPowered : toStands;
      float driverSpeed = fromDrives ? fromSpeed : toSpeed;
      int sense =
        MathF.Abs(driverSpeed) >= StandRadS ? MathF.Sign(driverSpeed)
        : fromDrives ? coupling.Sense
        : -coupling.Sense;
      if (
        fromDrives && sense == coupling.Sense
        || !fresh && !(fromDrives ? toStands : fromStands)
      ) {
        if (
          !fromStands
          && !toStands
          && !coupling.Overrunning
          && MathF.Sign(fromSpeed) == coupling.Sense
        )
          coupling.Carried = true;
        continue;
      }
      if (!(whole ??= Whole(world)))
        continue;
      if (fromDrives)
        coupling.Take(link.From, link.To, sense);
      else
        coupling.Take(link.To, link.From, sense);
      if (fresh)
        coupling.Carried = true;
      _slipping.Remove(link);
      _demand.Remove(link);
      _catch.Remove(link);
      _jointsStale = true;
    }
  }

  // True when no cell of the run has a side neighbour in an unloaded chunk. Chunk columns load whole, so the cells
  // above and below share the cell's own; a run on the world's edge never counts as whole.
  private bool Whole(IBlockAccessor world) =>
    NodeKeys
      .Select(k => k.Pos)
      .Distinct()
      .All(pos =>
        BlockFacing.HORIZONTALS.All(face =>
          world.GetChunkAtBlockPos(pos.AddCopy(face)) != null
        )
      );

  // The ways power can reach a node: every face crossing and engaged link both ways, a declared overrun from its
  // driven side only, and no line-taking coupling.
  private Dictionary<NodeKey, List<NodeKey>> PowerGraph() {
    var next = new Dictionary<NodeKey, List<NodeKey>>();
    void Join(NodeKey a, NodeKey b) {
      if (!next.TryGetValue(a, out var list))
        next[a] = list = [];
      list.Add(b);
    }
    var keys = new NodeKey[Store.NodeCount];
    foreach (var (key, node) in Store.Nodes)
      keys[node] = key;
    for (int e = 0; e < Store.EdgeCount; e++) {
      var (a, b, faceA, _) = Store.EdgeAt(e);
      if (faceA == null)
        continue;
      Join(keys[a], keys[b]);
      Join(keys[b], keys[a]);
    }
    foreach (var (link, engaged) in _built) {
      if (!engaged)
        continue;
      if (link is BEBehaviorMpOverrun overrun) {
        if (!overrun.TakesLine)
          Join(link.To, link.From);
        continue;
      }
      Join(link.From, link.To);
      Join(link.To, link.From);
    }
    return next;
  }

  private static bool ReachesProducer(
    IBlockAccessor world,
    Dictionary<NodeKey, List<NodeKey>> graph,
    NodeKey start
  ) {
    var seen = new HashSet<NodeKey> { start };
    var queue = new Queue<NodeKey>();
    queue.Enqueue(start);
    while (queue.Count > 0) {
      NodeKey key = queue.Dequeue();
      var be = EntityOf(world, key.Pos);
      if (
        (
          be as IMpEnergyProducer
          ?? be?.Behaviors?.OfType<IMpEnergyProducer>().FirstOrDefault()
        ) != null
      )
        return true;
      foreach (NodeKey near in graph.GetValueOrDefault(key) ?? [])
        if (seen.Add(near))
          queue.Enqueue(near);
    }
    return false;
  }

  private void AccrueStrain(IBlockAccessor world, float hours) {
    bool failure = FailureOverride ?? ExlibValues.MpShaftFailure;
    float tau = ExlibValues.MpStrainTauHours;
    List<Action>? failed = null;
    foreach (var cell in Store.Nodes.GroupBy(n => EntityOf(world, n.Key.Pos))) {
      var be = cell.Key;
      var meshes = be is IMpEnergyMeshes m && be is IMpEnergySegment ? m : null;
      var meshFaces = meshes?.MeshFaces ?? [];
      float load = 0f;
      float torque = 0f;
      Dictionary<BlockFacing, float>? faceLoad = null;
      Dictionary<BlockFacing, float>? faceTorque = null;
      foreach (var n in cell) {
        if (meshFaces.Count == 0) {
          load = MathF.Max(load, Store.NodeLoad(n.Value));
          torque = MathF.Max(torque, Store.NodeTorque(n.Value));
          continue;
        }
        float own = 0f;
        float ownTorque = 0f;
        foreach (var (face, jointLoad, jointTorque) in Store.Joints(n.Value))
          if (face != null && meshFaces.Contains(face)) {
            faceLoad ??= [];
            faceTorque ??= [];
            faceLoad[face] = MathF.Max(
              faceLoad.GetValueOrDefault(face),
              jointLoad
            );
            faceTorque[face] = MathF.Max(
              faceTorque.GetValueOrDefault(face),
              jointTorque
            );
          } else {
            own = MathF.Max(own, jointLoad);
            ownTorque = MathF.Max(ownTorque, jointTorque);
          }
        load = MathF.Max(load, own);
        torque = MathF.Max(torque, ownTorque);
      }
      float speed = cell.Max(n => MathF.Abs(Store.NodeSpeed(n.Value)));
      if (be is IMpEnergySegment segment) {
        float over = load - 1f;
        if (over > 0f)
          segment.Strain = MathF.Min(1f, segment.Strain + over * hours / tau);
        float ultimate = segment.UltimateNm;
        if (ultimate > 0f && torque >= ultimate)
          segment.Strain = 1f;
        if (failure && segment.Strain >= 1f)
          (failed ??= []).Add(segment.Part);
        if (meshes != null)
          foreach (BlockFacing face in meshFaces) {
            float faceOver = (faceLoad?.GetValueOrDefault(face) ?? 0f) - 1f;
            float strain = meshes.MeshStrain(face);
            if (faceOver > 0f)
              strain = MathF.Min(1f, strain + faceOver * hours / tau);
            float meshUltimate = meshes.MeshUltimateNm(face);
            float faceLimit = meshUltimate > 0f ? meshUltimate : ultimate;
            if (
              faceLimit > 0f
              && (faceTorque?.GetValueOrDefault(face) ?? 0f) >= faceLimit
            )
              strain = 1f;
            if (strain != meshes.MeshStrain(face))
              meshes.SetMeshStrain(face, strain);
            if (failure && strain >= 1f) {
              BlockFacing stripped = face;
              (failed ??= []).Add(() => meshes.Strip(stripped));
            }
          }
      }
      if (be is IMpEnergyRim { RimLimitRadS: > 0f } rim) {
        float over = speed / rim.RimLimitRadS - 1f;
        if (over > 0f)
          rim.RimStrain = MathF.Min(1f, rim.RimStrain + over * hours / tau);
        if (failure && rim.RimStrain >= 1f)
          (failed ??= []).Add(rim.Burst);
      }
    }
    if (failed != null)
      foreach (var fail in failed)
        fail();
  }

  // A restore that belongs to no node joins the first group by momentum before the nodes do; a node enters in a group of its own, at its own saved speed, at that group's for as many as the unkeyed restore stands for, or at rest, and the joints built next join it by momentum at their ratio.
  private void Sync(IBlockAccessor world) {
    if (Store.GroupCount == 0)
      Store.AddGroup();
    if (_pendingInertia > 0f)
      Store.Mix(0, _pendingInertia, _pendingSpeed);
    float unkeyedLeft = _pendingInertia;
    float unkeyedSpeed = Store.Speed(0);
    foreach (var key in NodeKeys) {
      if (Store.Nodes.ContainsKey(key))
        continue;
      float inertia =
        (EntityOf(world, key.Pos) as IMpEnergyStorage)?.Inertia ?? 0f;
      float speed = 0f;
      if (_pending.TryGetValue(key, out var saved)) {
        speed = saved.Speed;
        _restored.Add(key);
      } else if (unkeyedLeft > 0f) {
        speed = unkeyedSpeed;
        unkeyedLeft -= inertia;
      } else
        _unsaved.Add(key);
      Store.AddNode(key, Store.AddGroup(speed), inertia, 0f);
      _jointsStale = true;
    }
    _pendingInertia = 0f;
    _pendingSpeed = 0f;
    _pending.Clear();
  }

  // Joins the nodes just loaded over their rigid joints, the unsaved ones taking the speed of the saved, so a link between two saved speeds is judged on them. A link with no saved speed on one side is left to lock.
  private void JoinRestored(List<MpShaftJoint> joints) {
    var rigid = new MpShaftStore();
    rigid.TakeLoose(Store, NodeKeys);
    var weights = new List<(int Node, float Inertia)>();
    foreach (var key in _unsaved)
      if (rigid.Nodes.TryGetValue(key, out int node)) {
        weights.Add((node, rigid.InertiaOf(node)));
        rigid.SetInertia(node, 0f);
      }
    MpShaftJoints.Apply(rigid, joints.Where(j => j.Link == null));
    foreach (var (node, inertia) in weights)
      rigid.SetInertia(node, inertia);
    Store = rigid;
    var saved = _restored
      .Where(Store.Nodes.ContainsKey)
      .Select(k => Store.GroupOf(Store.IndexOf(k)))
      .ToHashSet();
    foreach (var link in _built.Keys)
      if (
        !saved.Contains(Store.GroupOf(Store.IndexOf(link.From)))
        || !saved.Contains(Store.GroupOf(Store.IndexOf(link.To)))
      )
        _catching.Add(link);
  }

  // The store is rebuilt from the graph, so a joint whose crossing or link is gone is dropped and a merged run's seam joined.
  private void BuildJoints(IBlockAccessor world) {
    var joints = MpShaftJoints.Gather(
      world,
      NodeKeys,
      pos => NetworkMembership.Resolve(world, pos, NetworkType),
      pos => MpShaftJoints.LinksOf(world, pos)
    );
    _anchorTopology = -1;
    _built.Clear();
    var apart = new HashSet<NodeKey>();
    foreach (var cell in NodeKeys.Select(k => k.Pos).Distinct())
      foreach (var link in MpShaftJoints.LinksOf(world, cell))
        if (NodeKeys.Contains(link.From) && NodeKeys.Contains(link.To)) {
          _built[link] = link.Engaged;
          apart.Add(link.From);
          apart.Add(link.To);
        }
    if (_restored.Count > 0)
      JoinRestored(joints);
    _restored.Clear();
    _unsaved.Clear();
    foreach (var link in _slipping.Keys.ToList())
      if (!_built.TryGetValue(link, out bool engaged) || !engaged) {
        _slipping.Remove(link);
        _demand.Remove(link);
      }
    foreach (var link in _catch.Keys.ToList())
      if (!_built.ContainsKey(link))
        _catch.Remove(link);
    var entering = new List<IMpEnergyLink>();
    foreach (var (link, engaged) in _built)
      if (
        engaged
        && !_slipping.ContainsKey(link)
        && !_catching.Contains(link)
        && Store.Nodes.ContainsKey(link.From)
        && Store.Nodes.ContainsKey(link.To)
      ) {
        var (input, output, delta) = SlipEnds(link);
        float scale = MathF.Max(
          MathF.Abs(Store.NodeSpeed(input)),
          MathF.Abs(Store.NodeSpeed(output) * link.Ratio)
        );
        if (MathF.Abs(delta) > 0.01f * scale) {
          _slipping[link] = MathF.Sign(delta);
          entering.Add(link);
        }
      }
    _catching.Clear();
    foreach (var link in entering)
      _catch[link] = CatchBound(world, link, joints);
    joints.RemoveAll(j => j.Link != null && _slipping.ContainsKey(j.Link));
    var rebuilt = new MpShaftStore();
    rebuilt.TakeLoose(Store, NodeKeys);
    foreach (var refused in MpShaftJoints.Apply(rebuilt, joints))
      if (refused.Link != null) {
        _slipping[refused.Link] = 1;
        _catch.Remove(refused.Link);
      }
    rebuilt.Settle(apart);
    float[] held =
    [
      .. Enumerable
        .Range(0, Store.GroupCount)
        .Select(g => MathF.Abs(Store.ReflectedInertia(g) * Store.Speed(g))),
    ];
    _heldByKey = Store.Nodes.ToDictionary(
      n => n.Key,
      n => held[Store.GroupOf(n.Value)]
    );
    Store = rebuilt;
    _edgesSolved = 0;
    _links.Clear();
    foreach (var joint in joints)
      if (joint.Link != null) {
        int edge = Store.EdgeIndex(
          Store.IndexOf(joint.Input),
          Store.IndexOf(joint.Output)
        );
        if (edge >= 0)
          _links.Add((edge, joint.Link));
      }
    _jointsStale = false;
  }

  // The least rating on a link's path, at the link's own shafts; infinity when nothing on it is rated. A locked mesh counts by its rating, a belt, coupling or clutch does not. Walks the rigid joints and locked links of the run on both sides, never past a slipping link.
  private float CatchBound(
    IBlockAccessor world,
    IMpEnergyLink link,
    List<MpShaftJoint> joints
  ) {
    var open = joints
      .Where(j => j.Link == null || !_slipping.ContainsKey(j.Link))
      .ToList();
    var driven = CatchWalk(link.To, open);
    var driver = CatchWalk(link.From, open);
    float boundNm = float.PositiveInfinity;
    foreach (var (key, n) in driven.Concat(driver)) {
      var be = EntityOf(world, key.Pos);
      if (be is IMpEnergySegment { RatingNm: > 0f } segment)
        boundNm = MathF.Min(boundNm, segment.RatingNm * n);
    }
    foreach (var joint in open) {
      float meshNm = (joint.Link as MpMesh)?.RatingNm ?? -1f;
      foreach (
        var (key, rating) in new[]
        {
          (joint.Input, joint.InputRatingNm),
          (joint.Output, joint.OutputRatingNm),
          (joint.Output, meshNm),
        }
      ) {
        if (rating <= 0f)
          continue;
        if (
          driven.TryGetValue(key, out float n) || driver.TryGetValue(key, out n)
        )
          boundNm = MathF.Min(boundNm, rating * n);
      }
    }
    return boundNm;
  }

  // Each node reachable from start over the open joints, with its speed over start's speed in magnitude.
  private static Dictionary<NodeKey, float> CatchWalk(
    NodeKey start,
    List<MpShaftJoint> open
  ) {
    var reached = new Dictionary<NodeKey, float> { [start] = 1f };
    var queue = new Queue<NodeKey>();
    queue.Enqueue(start);
    while (queue.Count > 0) {
      NodeKey key = queue.Dequeue();
      float n = reached[key];
      foreach (var joint in open) {
        if (joint.Ratio <= 0f)
          continue;
        if (joint.Input.Equals(key) && !reached.ContainsKey(joint.Output)) {
          reached[joint.Output] = n / joint.Ratio;
          queue.Enqueue(joint.Output);
        } else if (joint.Output.Equals(key) && !reached.ContainsKey(joint.Input)) {
          reached[joint.Input] = n * joint.Ratio;
          queue.Enqueue(joint.Input);
        }
      }
    }
    return reached;
  }

  /// <summary>Tries the joints <paramref name="block"/> would add at <paramref name="pos"/>, with every joint the run already has, on a copy of the store; the run itself is not touched.</summary>
  /// <param name="world">The accessor the joints are read through.</param>
  /// <param name="pos">The cell the block would fill.</param>
  /// <param name="block">The variant about to be placed; a block that is no network member is accepted.</param>
  /// <param name="failureCode">Set to <c>exlib-mpshaft-jam</c> when a new joint closes a ring whose ratio or sign product is not 1; empty otherwise.</param>
  /// <returns>False when a new joint would jam the run.</returns>
  public bool AcceptsMember(
    IBlockAccessor world,
    BlockPos pos,
    Block block,
    out string failureCode
  ) {
    failureCode = "";
    if (block is not INetworkMember member)
      return true;
    var links = (block as IMpEnergyLinkSource)?.LinksAt(world, pos) ?? [];
    if (
      !MpShaftJoints.Jams(
        world,
        Store.Clone(),
        NodeKeys,
        pos,
        member,
        links,
        p => NetworkMembership.Resolve(world, p, NetworkType),
        p => MpShaftJoints.LinksOf(world, p)
      )
    )
      return true;
    failureCode = "exlib-mpshaft-jam";
    return false;
  }

  public override void OnTopologyChanged() {
    _jointsStale = true;
    _gate.Retain(NodeKeys);
    foreach (
      var key in _pending.Keys.Where(k => !NodeKeys.Contains(k)).ToList()
    )
      _pending.Remove(key);
    if (Store.Nodes.Keys.All(NodeKeys.Contains))
      return;
    var kept = new MpShaftStore();
    kept.Take(Store, NodeKeys);
    Store = kept;
    _edgesSolved = 0;
    _links.Clear();
  }

  public override void OnMerge(BlockNetwork other, IBlockAccessor world) {
    var run = (MpShaftNetwork)other;
    Store.Take(run.Store, run.Store.Nodes.Keys.ToHashSet());
    foreach (var (key, drawn) in run._drawnByKey)
      _drawnByKey[key] = drawn;
    RestoreState(new MpShaftRunState(run._pendingSpeed, run._pendingInertia));
    foreach (var (key, saved) in run._pending)
      RestoreState(key, saved);
  }

  public override void OnSplitFragment(
    BlockNetwork original,
    IBlockAccessor world
  ) => throw new NotSupportedException("An mpshaft run splits by node keys.");

  public override void OnSplitFragment(
    BlockNetwork original,
    IReadOnlySet<NodeKey> fragmentKeys
  ) {
    var run = (MpShaftNetwork)original;
    Store.Take(run.Store, fragmentKeys);
    foreach (var (key, drawn) in run._drawnByKey)
      if (fragmentKeys.Contains(key))
        _drawnByKey[key] = drawn;
    foreach (var (key, saved) in run._pending)
      if (fragmentKeys.Contains(key))
        _pending[key] = saved;
    if (run._pendingInertia > 0f) {
      _pendingInertia = run._pendingInertia;
      _pendingSpeed = run._pendingSpeed;
      run._pendingInertia = 0f;
      run._pendingSpeed = 0f;
    }
  }

  public override void InheritStateFrom(BlockNetwork source) {
    if (source is not MpShaftNetwork run)
      return;
    Store = run.Store;
    foreach (var (key, drawn) in run._drawnByKey)
      _drawnByKey[key] = drawn;
    foreach (var (key, saved) in run._pending)
      RestoreState(key, saved);
    RestoreState(new MpShaftRunState(run._pendingSpeed, run._pendingInertia));
  }

  /// <summary>Takes a saved run into this one by momentum: with a restore already waiting, or with the nodes already in the store, the speed becomes the mean weighted by inertia. Anything but an <see cref="MpShaftRunState"/> is ignored. The restore belongs to no node, so a split hands it whole to the first fragment taken.</summary>
  public override void RestoreState(object? state) {
    if (state is not MpShaftRunState run || run.Inertia <= 0f)
      return;
    float total = _pendingInertia + run.Inertia;
    _pendingSpeed =
      (_pendingInertia * _pendingSpeed + run.Inertia * run.Speed) / total;
    _pendingInertia = total;
  }

  /// <summary>Takes a saved run into this one on behalf of node <paramref name="key"/>, by momentum with any restore already waiting for that node. A split hands it to the fragment holding the node, and removing the node drops it.</summary>
  /// <param name="key">The flywheel node whose block entity saved the run.</param>
  /// <param name="run">The saved run; ignored when its inertia is zero or less, and dropped at the next step when the node already turns in this run.</param>
  public void RestoreState(NodeKey key, MpShaftRunState run) {
    if (run.Inertia <= 0f)
      return;
    if (_pending.TryGetValue(key, out var waiting)) {
      float total = waiting.Inertia + run.Inertia;
      run = new MpShaftRunState(
        (waiting.Inertia * waiting.Speed + run.Inertia * run.Speed) / total,
        total
      );
    }
    _pending[key] = run;
  }

  /// <summary>Writes the run at node <paramref name="key"/> as <paramref name="ownInertia"/> of it, for a flywheel's block entity to save: the node's own speed, so each side of a slipping link keeps its own.</summary>
  /// <param name="key">The flywheel's node; before the run takes it in, the speed waiting for it is written, else the run's.</param>
  /// <param name="host">The flywheel's tree.</param>
  /// <param name="ownInertia">The flywheel's inertia in kg*m^2.</param>
  public void SaveRun(NodeKey key, ITreeAttribute host, float ownInertia) {
    float speed =
      Store.Nodes.TryGetValue(key, out int node) ? Store.NodeSpeed(node)
      : _pending.TryGetValue(key, out var waiting) ? waiting.Speed
      : Speed;
    MpShaftSave.WriteRun(host, new MpShaftRunState(speed, ownInertia));
  }

  /// <summary>Takes the run saved in <paramref name="host"/> into this one for node <paramref name="key"/> by <see cref="RestoreState(NodeKey, MpShaftRunState)"/>.</summary>
  /// <param name="key">The flywheel node whose block entity holds <paramref name="host"/>.</param>
  /// <param name="host">The flywheel's tree.</param>
  /// <returns>False when the tree holds no readable run, or when node <paramref name="key"/> already turns in this run,
  /// which keeps its live speed.</returns>
  public bool TryRestoreRun(NodeKey key, ITreeAttribute host) {
    if (
      Store.Nodes.ContainsKey(key) || !MpShaftSave.TryReadRun(host, out var run)
    )
      return false;
    RestoreState(key, run);
    return true;
  }
}
