using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Machines;
using ExpandedLib.Networks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ExpandedLib.Industry.Machining;

/// <summary>
/// A machine tool on an "mpshaft" run: while engaged and driven it pays the mounted piece's cut in joules, counted in
/// game seconds, for the job <see cref="MachiningJobRegistry"/> gives the piece's code and a step its
/// <see cref="MachineKind"/> declares; a finished job leaves its result, byproducts and tool wear.
/// </summary>
/// <remarks>
/// A kind that declares <see cref="MachineFeed.Held"/> feed, the default, cuts only while a player holds its feed control
/// through <see cref="Hold"/>; a <see cref="MachineFeed.Self"/> kind is started and stopped.
/// Slots: work 0, tool 1, chips 2 (take-only). The work slot holds one piece. An input with several jobs waits
/// mounted until <see cref="Hold"/> finds a diagram of one of them in the holding player's off hand; that diagram
/// fixes the job for the piece. The run is read at <see cref="DriveCell"/> through <see cref="ReadDrive"/>.
/// Each tick credits its real seconds times the calendar's speed of time and speed multiplier; an unloaded chunk runs no
/// tick and a calendar jump adds no seconds, so neither credits, and a world with no calendar credits nothing.
/// </remarks>
public abstract class BlockEntityMachineTool
  : BlockEntityMachineStation,
    IMpEnergyConsumer,
    IControlBoxSource {
  /// <summary>Slot index of the mounted piece.</summary>
  public const int WorkSlot = 0;

  /// <summary>Slot index of the fitted tool.</summary>
  public const int ToolSlot = 1;

  /// <summary>Slot index of the chips: byproducts and a worn tool's drop. Take-only.</summary>
  public const int ChipsSlot = 2;

  // Fraction of a job a saved float may fall short of its turn-over by.
  private const double TurnSlack = 1e-5d;

  // Real milliseconds between ticks; a tick credits its own real seconds scaled to game seconds.
  private const int TickMs = 250;

  /// <summary>Milliseconds of <c>World.ElapsedMilliseconds</c> a hold lasts without a refresh; the cut tick drops a hold older than this.</summary>
  public const int HoldLapseMs = 1000;

  private readonly HostMembership _membership;
  private bool _running;
  private bool _cutting;
  private bool _driven;

  // Speed in rad/s, unsigned, and spare torque in N*m of the drive at the last cut tick; 0 on a still drive.
  private float _driveRadS;
  private float _driveNm;
  private readonly Dictionary<string, long> _holds = [];
  private string? _piece;
  private string? _step;
  private string? _diagram;
  private double _joules;
  private double _turns;
  private double _lastAngle = double.NaN;
  private long _lastStep;
  private bool _turned;
  private float _rate;
  private MountedPieceRenderer? _pieceRenderer;
  private MachineCutVerdict _verdict;

  /// <summary>The machine tool's place on the mpshaft run; carries no state, reads the live network each tick. A machine whose drive cell is not its own cell joins no node: the node on that cell is the drive.</summary>
  private sealed class HostMembership(BlockEntityMachineTool owner)
    : BEBehaviorNetworkMember(owner) {
    public override string NetworkType {
      get => "mpshaft";
      protected set { }
    }

    private bool OwnsNode => owner.DriveCell.Equals(owner.Pos);

    public override void Initialize(ICoreAPI api, JsonObject properties) {
      if (OwnsNode) {
        base.Initialize(api, properties);
        return;
      }
      NetworkSystem = api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    }

    public override void OnBlockRemoved() {
      if (OwnsNode)
        base.OnBlockRemoved();
    }
  }

  protected BlockEntityMachineTool() {
    // Added in the constructor: BlockEntity fans FromTreeAttributes and Initialize out over Behaviors.
    _membership = new HostMembership(this);
    Behaviors.Add(_membership);
  }

  /// <summary>The network manager this machine is registered with; the setter writes through for test injection.</summary>
  public BlockNetworkModSystem? NetworkSystem {
    get => _membership.NetworkSystem;
    protected set => _membership.NetworkSystem = value;
  }

  public override string InventoryClassName => "machinetool";

  /// <summary>The machine kind of this block, or null when its block names none that is declared.</summary>
  protected virtual MachineKind? Kind => MachineKind.Of(Block);

  /// <summary>The jobs the machine cuts from.</summary>
  protected virtual MachiningJobRegistry Jobs => MachiningJobRegistry.Shared;

  /// <summary>The materials the jobs' energies come from.</summary>
  protected virtual CuttingMaterialRegistry Materials =>
    CuttingMaterialRegistry.Shared;

  /// <summary>The machine kinds block info names as working a piece.</summary>
  protected virtual MachineKindRegistry Kinds => MachineKindRegistry.Shared;

  /// <summary>The run the machine's node is on, read at <see cref="DriveCell"/>.</summary>
  /// <returns><see cref="MpRunReading.None"/> while the node is on no run, as after a load before the network re-forms.</returns>
  protected virtual MpRunReading ReadDrive() =>
    MpRun.Read(NetworkSystem, NodeKey.Centre(DriveCell));

  /// <summary>The cell whose mpshaft node carries the drive; the machine's own cell by default. A block whose node sits on a structure filler names that cell.</summary>
  protected virtual BlockPos DriveCell => Pos;

  /// <summary>Whether the machine is engaged.</summary>
  public bool IsRunning => _running;

  /// <summary>Whether the last cut tick credited the cut. Set on the server and synced; false while stopped, undriven, starved or unable to cut.</summary>
  public bool IsCutting => _cutting;

  /// <summary>Fraction of the current job done, 0 to 1: drive turns over its strokes on a stroke job, energy delivered on
  /// any other; 0 when nothing is mounted or no job applies.</summary>
  public double Progress {
    get {
      (MachiningJob? job, MachineKindStep? step) = CurrentJob();
      if (job is null || step is null)
        return 0d;
      if (job.Strokes is int strokes)
        return Math.Clamp(_turns / strokes, 0d, 1d);
      float energy = MachineCut.GameEnergy(job, step, Materials);
      return energy <= 0f ? 0d : Math.Clamp(_joules / energy, 0d, 1d);
    }
  }

  /// <summary>True while the cut stands at its job's <see cref="MachiningJob.TurnAt"/> and the piece is not turned over:
  /// nothing is credited until <see cref="TurnOver"/>. Reads synced state, so it answers the same on the client.</summary>
  public bool AwaitsTurn =>
    !_turned
    && CurrentJob().Job?.TurnAt is float at
    && Progress >= at - TurnSlack;

  /// <summary>Whether the mounted piece was turned over for the second part of its job. Set on the server, synced, saved
  /// and carried by a piece taken out part cut.</summary>
  public bool IsTurned => _turned;

  /// <summary>Turns the mounted piece over, so its cut can go on past the job's <see cref="MachiningJob.TurnAt"/>. Server
  /// side.</summary>
  /// <returns>False, with nothing changed, unless <see cref="AwaitsTurn"/>.</returns>
  public virtual bool TurnOver() {
    if (!AwaitsTurn)
      return false;
    _turned = true;
    MarkDirty();
    return true;
  }

  /// <summary>Whole drive turns counted on the current stroke job; 0 when nothing is mounted or the job is counted by
  /// energy. Set on the server and synced.</summary>
  public int StrokesDone =>
    CurrentJob().Job?.Strokes is > 0 ? (int)Math.Floor(_turns) : 0;

  /// <summary>The job's progress fraction gained per real second over the last cut tick: above 1 for a job shorter than
  /// a second, 0 while not cutting. Set on the server and synced, so a client can carry <see cref="Progress"/> between
  /// syncs.</summary>
  public float ProgressRate => _rate;

  /// <summary>The fraction of <see cref="MountClip"/> gained per real second over the last cut tick:
  /// <see cref="ProgressRate"/>, faster by its side's share of the cut on a job that is turned over.</summary>
  protected float ClipRate =>
    CurrentJob().Job?.TurnAt is float at
      ? _rate / (_turned ? 1f - at : at)
      : _rate;

  /// <summary>The verdict of the last tick while engaged; <see cref="MachineCutVerdict.Ready"/> before the first.</summary>
  public MachineCutVerdict Verdict => _verdict;

  protected override MachineSlotSpec[] SlotSpecs {
    get {
      List<MachineSlotSpec> specs =
      [
        MachineSlotSpec.AnyInput(),
        MachineSlotSpec.Input(stack => MachineTool.KindOf(stack) != null),
        MachineSlotSpec.Output(),
      ];
      return [.. specs];
    }
  }

  protected override void DeclareState(ExBlockState state) =>
    state
      .Bool("toolRunning", () => _running, v => _running = v)
      .Bool("toolCutting", () => _cutting, v => _cutting = v)
      .Bool("toolDriven", () => _driven, v => _driven = v)
      .Float("toolDriveRadS", () => _driveRadS, v => _driveRadS = v)
      .Float("toolDriveNm", () => _driveNm, v => _driveNm = v)
      .String("toolPiece", () => _piece, v => _piece = v)
      .String("toolStep", () => _step, v => _step = v)
      .String("toolDiagram", () => _diagram, v => _diagram = v)
      .Double("toolJoules", () => _joules, v => _joules = v)
      .Double("toolTurns", () => _turns, v => _turns = v)
      .Bool("toolTurned", () => _turned, v => _turned = v)
      .Float("toolRate", () => _rate, v => _rate = v)
      .Enum("toolVerdict", () => _verdict, v => _verdict = v);

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldForResolving
  ) {
    bool was = _cutting;
    base.FromTreeAttributes(tree, worldForResolving);
    if (Api is { Side: EnumAppSide.Client } && was != _cutting)
      OnCuttingChanged(_cutting);
  }

  /// <summary>The spindle's turn in radians, 0 to 2 pi, about the kind's spindle line in the block frame, positive by the
  /// right hand about the line's axis. Null lets the renderer turn the piece at <see cref="MachineSpindle.DegreesPerSecond"/>
  /// while the machine cuts. Client side; read each frame.</summary>
  protected internal virtual float? SpindleAngleRad => null;

  /// <summary>Called on the client when <see cref="IsCutting"/> flips, with its new value.</summary>
  /// <param name="cutting">Whether the machine is now cutting.</param>
  protected virtual void OnCuttingChanged(bool cutting) { }

  public override void Initialize(ICoreAPI api) {
    base.Initialize(api);
    Inventory[WorkSlot].MaxSlotStackSize = 1;
    Inventory.SlotModified += OnSlotModified;
    if (api.Side == EnumAppSide.Server)
      RegisterGameTickListener(OnCutTick, TickMs);
    else if (api is ICoreClientAPI capi)
      AttachRenderer(capi);
  }

  public override void OnExchanged(Block block) {
    base.OnExchanged(block);
    if (Api is ICoreClientAPI capi)
      AttachRenderer(capi);
  }

  public override void OnBlockRemoved() {
    base.OnBlockRemoved();
    DetachRenderer();
  }

  public override void OnBlockUnloaded() {
    base.OnBlockUnloaded();
    DetachRenderer();
  }

  private void AttachRenderer(ICoreClientAPI capi) {
    DetachRenderer();
    if (this.IsOverAir() || !MachineToolRenderer.TakesRenderer(Kind))
      return;
    _pieceRenderer = new MountedPieceRenderer(capi, this);
    capi.Event.RegisterRenderer(_pieceRenderer, EnumRenderStage.Opaque);
  }

  private void DetachRenderer() {
    _pieceRenderer?.Dispose();
    _pieceRenderer = null;
  }

  /// <summary>The mounted piece, its anchor, its kind's spindle, the block's rotation, the carrier drawn with the
  /// piece and the mount's own rotation, for the renderer that places them.</summary>
  /// <returns>Null when the work slot is empty, no anchor applies or the kind takes no renderer. The spindle is null for
  /// a kind that declares none. The carrier is the shape location of the matching <see cref="MachineMount.Carrier"/>,
  /// null when the mount names none or the anchor came from a step. The turn is the mount's
  /// <see cref="MachineMount.Rotation"/>, zero when the anchor came from a step.</returns>
  internal (
    ItemStack Piece,
    MachineAnchor Anchor,
    MachineSpindle? Spindle,
    Vec3f Rotation,
    string? Carrier,
    Vector3 Turn
  )? MountedDraw() {
    if (
      !MachineToolRenderer.TakesRenderer(Kind)
      || Inventory[WorkSlot].Itemstack is not { } piece
      || FindMount(piece) is not var (anchor, carrier, turn)
    )
      return null;
    CompositeShape? shape = Block?.Shape;
    return (
      piece,
      anchor,
      Kind!.Spindle,
      new Vec3f(
        shape?.rotateX ?? 0f,
        shape?.rotateY ?? 0f,
        shape?.rotateZ ?? 0f
      ),
      carrier,
      turn
    );
  }

  /// <summary>The pose a clip gives the machine shape's element <paramref name="element"/>, for a piece mounted at an
  /// anchor whose <see cref="MachineAnchor.Parent"/> it is. Reads the machine's animator; client side, each frame.</summary>
  /// <param name="element">Shape element name.</param>
  /// <returns>A column-major 4x4 matrix in blocks that takes a point of the element at rest to where the clip poses it;
  /// null when the machine has no animator or the shape has no such element, which leaves the piece at rest.</returns>
  protected internal virtual float[]? ParentPose(string element) =>
    GetBehavior<BEBehaviorAnimatable>()?.animUtil?.animator is { } animator
      ? MachineToolRenderer.ElementDelta(animator, element)
      : null;

  /// <summary>How the mounted piece is drawn off its mount while the player turns it over: moved by <c>Offset</c>, voxels
  /// of the block's north frame, and turned by <c>AngleRad</c> about the X axis through the centre of its selection box.
  /// Both zero by default. Client side; read each frame.</summary>
  protected internal virtual (Vector3 Offset, float AngleRad) PieceTurn =>
    (Vector3.Zero, 0f);

  /// <summary>The matrix of <see cref="PieceTurn"/> for the mounted piece.</summary>
  /// <param name="anchor">The anchor the piece is mounted at.</param>
  /// <param name="rotation">The mount's rotation, degrees.</param>
  /// <returns>A column-major 4x4 matrix in blocks of the block's north frame; null for no turn, an empty work slot or a
  /// piece with no box.</returns>
  internal float[]? TurnedOver(MachineAnchor anchor, Vector3 rotation) {
    (Vector3 offset, float angle) = PieceTurn;
    if (
      (offset == Vector3.Zero && angle == 0f)
      || Inventory[WorkSlot].Itemstack is not { Collectible: { } } piece
      || PieceBox(piece, anchor, rotation, null) is not { } box
    )
      return null;
    Vector3 centre =
      new Vector3(box.X1 + box.X2, box.Y1 + box.Y2, box.Z1 + box.Z2) / 32f;
    Vector3 to = centre + offset / 16f;
    float[] m = Mat4f.Create();
    Mat4f.Translate(m, m, to.X, to.Y, to.Z);
    Mat4f.RotateX(m, m, angle);
    Mat4f.Translate(m, m, -centre.X, -centre.Y, -centre.Z);
    return m;
  }

  /// <summary>Adds the mounted piece's item mesh at its step's anchor, turned with the block. The piece after a cut is
  /// drawn at the anchor of the step whose job yields it. Adds nothing when the work slot
  /// is empty, no anchor applies or the kind takes the block-entity renderer (a spindle or a parented anchor), which
  /// draws its piece.</summary>
  /// <returns>The behaviours' answer: true leaves the block's own mesh out of the chunk while an animator draws it.</returns>
  public override bool OnTesselation(
    ITerrainMeshPool mesher,
    ITesselatorAPI tesselator
  ) {
    bool skip = base.OnTesselation(mesher, tesselator);
    if (
      Api is ICoreClientAPI capi
      && MachineToolRenderer.DrawsInChunk(Kind)
      && Inventory[WorkSlot].Itemstack is { } piece
      && FindMount(piece) is var (anchor, carrier, turn)
    ) {
      CompositeShape? rotation = Block?.Shape;
      float[] transform = MachineAnchors.Compose(
        anchor,
        new Vec3f(
          rotation?.rotateX ?? 0f,
          rotation?.rotateY ?? 0f,
          rotation?.rotateZ ?? 0f
        ),
        null,
        0f,
        null,
        turn
      );
      MachineToolRenderer.AddPiece(capi, mesher, tesselator, piece, transform);
      MachineToolRenderer.AddCarrier(
        capi,
        mesher,
        tesselator,
        carrier,
        transform
      );
    }
    return skip;
  }

  /// <summary>The anchor the piece is drawn at, the carrier its mount names and the mount's rotation: the piece's mount
  /// first, then the current step's anchor, then the anchor of the step whose job yields the piece.</summary>
  /// <returns>Null when no anchor applies. The carrier is null and the turn zero when the anchor came from a step.</returns>
  private (MachineAnchor Anchor, string? Carrier, Vector3 Turn)? FindMount(
    ItemStack piece
  ) {
    if (Kind is not { } kind || piece.Collectible is not { } collectible)
      return null;
    string code = collectible.Code.ToString();
    MachineMount? mount = kind.Mounts.FirstOrDefault(m =>
      string.Equals(m.Item, code, StringComparison.OrdinalIgnoreCase)
    );
    string? name = mount?.Anchor;
    name ??= CurrentJob().Step?.Anchor;
    if (name is null)
      foreach (MachiningJob job in Jobs.All)
        if (
          string.Equals(job.Output, code, StringComparison.OrdinalIgnoreCase)
          && kind.StepOf(job.Step)?.Anchor is { } made
        ) {
          name = made;
          break;
        }
    foreach (MachineAnchor anchor in kind.Anchors)
      if (string.Equals(anchor.Name, name, StringComparison.OrdinalIgnoreCase))
        return (anchor, mount?.Carrier, mount?.Rotation ?? Vector3.Zero);
    return null;
  }

  /// <summary>The animation clip that shows the mounted piece's cut and how far along it is. Reads synced state and the
  /// registries only, so it answers the same on the client.</summary>
  /// <returns>The current job's clip at <see cref="Progress"/> while its input is mounted, from 0 to 1 for each side of a
  /// job with a <see cref="MachiningJob.TurnAt"/>; the clip of the job whose
  /// output is mounted at 1; null when the work slot is empty or no such job names a clip.</returns>
  public (string Clip, float Fraction)? MountClip {
    get {
      if (
        Inventory[WorkSlot].Itemstack?.Collectible?.Code?.ToString()
          is not { } code
        || Kind is not { } kind
      )
        return null;
      if (CurrentJob().Job is { Clip: { } clip } current)
        return (clip, ClipFraction(current));
      foreach (MachiningJob job in Jobs.All)
        if (
          job.Clip is { } made
          && string.Equals(job.Output, code, StringComparison.OrdinalIgnoreCase)
          && kind.StepOf(job.Step) is not null
        )
          return (made, 1f);
      return null;
    }
  }

  private float ClipFraction(MachiningJob job) {
    float done = (float)Progress;
    if (job.TurnAt is not float at)
      return done;
    return Math.Clamp(_turned ? (done - at) / (1f - at) : done / at, 0f, 1f);
  }

  /// <summary>Engages a self-fed machine: the cut counts game time from now, tick by tick while loaded.</summary>
  /// <returns>False when it is already engaged, its block names no declared kind or its kind is held.</returns>
  public bool TryStart() {
    if (_running || Kind is not { Feed: MachineFeed.Self })
      return false;
    _running = true;
    SyncPiece();
    MarkDirty();
    return true;
  }

  /// <summary>Takes the mounted piece out of the work slot. A piece part cut leaves with its job's progress in its
  /// attributes (<see cref="WorkProgress"/>), and the same kind of machine resumes from them when it takes the piece
  /// again. Server side.</summary>
  /// <returns>The piece, or null when the work slot is empty.</returns>
  public ItemStack? TakeWork() {
    ItemSlot slot = Inventory[WorkSlot];
    if (slot.Itemstack is not { } piece)
      return null;
    Carry(piece);
    slot.Itemstack = null;
    slot.MarkDirty();
    return piece;
  }

  private void Carry(ItemStack piece) {
    (MachiningJob? job, MachineKindStep? step) = CurrentJob();
    double within = job?.Strokes is null ? _joules : _turns;
    if (job is null || step is null || Kind is not { } kind || within <= 0d)
      return;
    WorkProgress.Clear(piece.Attributes);
    piece.Attributes.SetString(
      WorkProgress.RouteKey,
      WorkProgress.MachineRoute(kind.Code, step.Step)
    );
    piece.Attributes.SetFloat(WorkProgress.WithinKey, (float)within);
    if (_diagram is not null)
      piece.Attributes.SetString(WorkProgress.FixtureKey, _diagram);
    if (_turned)
      piece.Attributes.SetBool(WorkProgress.TurnedKey, true);
  }

  private void Resume(ItemStack piece) {
    if (
      !WorkProgress.TryParseMachine(
        WorkProgress.Route(piece.Attributes),
        out string code,
        out string name
      )
      || Kind is not { } kind
      || !string.Equals(code, kind.Code, StringComparison.OrdinalIgnoreCase)
    )
      return;
    _diagram = piece.Attributes.GetString(WorkProgress.FixtureKey);
    (MachiningJob? job, MachineKindStep? step) = CurrentJob();
    if (
      job is null
      || step is null
      || !string.Equals(step.Step, name, StringComparison.OrdinalIgnoreCase)
    ) {
      _diagram = null;
      return;
    }
    float within = Math.Max(WorkProgress.Within(piece.Attributes), 0f);
    if (job.Strokes is int strokes)
      _turns = Math.Min(within, strokes - 1);
    else
      _joules = Math.Min(within, MachineCut.GameEnergy(job, step, Materials));
    _turned =
      job.TurnAt is not null
      && piece.Attributes.GetBool(WorkProgress.TurnedKey);
    WorkProgress.Clear(piece.Attributes);
  }

  /// <summary>Disengages the machine and, on a held kind, drops every hold; the joules already delivered stay with the piece.</summary>
  public void Stop() {
    _holds.Clear();
    ForgetAngle();
    if (!_running)
      return;
    _running = false;
    _cutting = false;
    _rate = 0f;
    MarkDirty();
  }

  /// <summary>Begins or refreshes <paramref name="playerUid"/>'s hold on the feed control of a held kind and engages
  /// the machine. When the mounted input has several jobs and none is fixed yet, a diagram of one of them in the
  /// player's off hand fixes it for this piece; the diagram stays with the player. A press that begins a hold while the mounted input still needs a diagram sends the player an in-game error naming the diagrams. The hold lapses on the cut tick once <see cref="HoldLapseMs"/> pass without a refresh. Holds are not
  /// saved. Does nothing on a self-fed kind or a block that names no declared kind. Server side.</summary>
  /// <param name="playerUid">Unique id of the holding player.</param>
  public void Hold(string playerUid) {
    if (Kind is not { Feed: MachineFeed.Held } || Api is null)
      return;
    bool pressed = !_holds.ContainsKey(playerUid);
    _holds[playerUid] = Api.World.ElapsedMilliseconds;
    bool changed = SyncPiece();
    changed |= FixDiagram(playerUid);
    if (pressed && DiagramsNeeded() is { Count: > 0 } needed)
      (Api.World.PlayerByUid(playerUid) as IServerPlayer)?.SendIngameError(
        "machine-tool-needs-diagram",
        Lang.Get("exlib:machine-tool-needs-diagram", string.Join(" / ", needed))
      );
    if (!_running) {
      _running = true;
      changed = true;
    }
    if (changed)
      MarkDirty();
  }

  /// <summary>Ends <paramref name="playerUid"/>'s hold; the machine disengages with the last one and keeps its joules.
  /// Does nothing for a player who holds nothing.</summary>
  /// <param name="playerUid">Unique id of the releasing player.</param>
  public void Release(string playerUid) {
    if (!_holds.Remove(playerUid) || _holds.Count > 0)
      return;
    ForgetAngle();
    _running = false;
    _cutting = false;
    _rate = 0f;
    MarkDirty();
  }

  private void DropLapsedHolds() {
    long now = Api.World.ElapsedMilliseconds;
    foreach (string uid in _holds.Keys.ToList())
      if (now - _holds[uid] >= HoldLapseMs)
        _holds.Remove(uid);
    if (_holds.Count == 0)
      ForgetAngle();
  }

  private void ForgetAngle() => _lastAngle = double.NaN;

  private bool SetCutting(bool cutting) {
    if (_cutting == cutting)
      return false;
    _cutting = cutting;
    if (!cutting)
      _rate = 0f;
    return true;
  }

  #region Network

  /// <inheritdoc/>
  public float LoadTorque(float speed) {
    if (!_running || Kind is not { } kind)
      return 0f;
    (MachiningJob? job, MachineKindStep? step) = CurrentJob();
    if (
      job is null
      || step is null
      || MachineCut.Energy(job, step.Motion, Materials) <= 0f
    )
      return 0f;
    return Evaluate(job, kind, step, 1f) == MachineCutVerdict.Ready
      ? MachineCut.LoadTorque(kind, step, true)
      : 0f;
  }

  /// <inheritdoc/>
  public float StandingNm => IsBuilt ? Kind?.StandingNm ?? 0f : 0f;

  /// <summary>Whether the machine is complete and so loads its line by its kind's standing torque, engaged or not. True by default; a machine built in stages answers false until its last stage is paid.</summary>
  protected virtual bool IsBuilt => true;

  #endregion

  #region The cut

  private (MachiningJob? Job, MachineKindStep? Step) CurrentJob() {
    string? code = Inventory[WorkSlot].Itemstack?.Collectible?.Code?.ToString();
    if (code is null || Kind is not { } kind)
      return (null, null);
    foreach (MachineKindStep step in kind.Steps) {
      List<MachiningJob> offered = OfferedJobs(kind, step.Step, code);
      if (offered.Count == 0)
        continue;
      MachiningJob job =
        offered.Count == 1
          ? offered[0]
          : offered.FirstOrDefault(j => SameCode(j.Fixture, _diagram))
            ?? offered.FirstOrDefault(j => j.Fixture is null)
            ?? offered[0];
      return (job, step);
    }
    return (null, null);
  }

  private List<MachiningJob> OfferedJobs(
    MachineKind kind,
    string? step,
    string? code
  ) => [.. Jobs.JobsFor(step, code).Where(j => MachineCut.OffersTo(j, kind))];

  private static bool SameCode(string? a, string? b) =>
    a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

  private bool DiagramMet(MachiningJob? job, MachineKind kind) =>
    job?.Fixture is null
    || SameCode(job.Fixture, _diagram)
    || OfferedJobs(kind, job.Step, job.Input).Count == 1;

  private bool FixDiagram(string playerUid) {
    if (
      _diagram is not null
      || Kind is not { } kind
      || Inventory[WorkSlot].Itemstack?.Collectible?.Code?.ToString()
        is not { } code
    )
      return false;
    string? held = Api
      .World.PlayerByUid(playerUid)
      ?.Entity?.LeftHandItemSlot?.Itemstack?.Collectible?.Code?.ToString();
    if (held is null)
      return false;
    foreach (MachineKindStep step in kind.Steps) {
      List<MachiningJob> offered = OfferedJobs(kind, step.Step, code);
      if (offered.Count == 0)
        continue;
      if (
        offered.Count > 1
        && offered.FirstOrDefault(j => SameCode(j.Fixture, held)) is { } pick
      ) {
        _diagram = pick.Fixture;
        _joules = 0d;
        _turns = 0d;
        _turned = false;
        return true;
      }
      return false;
    }
    return false;
  }

  /// <summary>The names of the diagrams one of which the player must hold in the off hand for the mounted piece's cut to begin.</summary>
  /// <returns>The names, one per job; empty when the work slot is empty, the piece has no job here, one job or a job already fixed.</returns>
  public IReadOnlyList<string> DiagramsNeeded() {
    if (
      _diagram is not null
      || Kind is not { } kind
      || Inventory[WorkSlot].Itemstack?.Collectible?.Code?.ToString()
        is not { } code
    )
      return [];
    foreach (MachineKindStep step in kind.Steps) {
      List<MachiningJob> offered = OfferedJobs(kind, step.Step, code);
      if (offered.Count == 0)
        continue;
      return offered.Count < 2
        ? []
        :
        [
          .. offered
            .Where(j => j.Fixture is not null)
            .Select(j => Stack(j.Fixture!, 1)?.GetName() ?? j.Fixture!),
        ];
    }
    return [];
  }

  private MachineToolSpec? ToolSpec() =>
    FittedTool is { } tool
    && MachineTool.TryParse(
      tool.Collectible.Attributes?[MachineTool.AttributeKey],
      out MachineToolSpec spec,
      out _
    )
      ? spec
      : null;

  /// <summary>The tool seat: <see cref="ToolSlot"/>, fitted by a stack whose machine-tool attribute parses. The cut,
  /// the block info and the drawing all read it, so a stack that is no tool is neither worked with nor drawn.</summary>
  protected ToolMount Tooling { get; } =
    new(
      ToolSlot,
      stack =>
        MachineTool.TryParse(
          stack.Collectible.Attributes?[MachineTool.AttributeKey],
          out MachineToolSpec _,
          out _
        )
    );

  /// <summary>The fitted tool, or null when the tool slot is empty or holds no tool.</summary>
  public ItemStack? FittedTool => Tooling.Fitted(Inventory);

  /// <summary>Whether a tool is fitted; what the cut, the info and the drawing all go by.</summary>
  public bool HasTool => Tooling.IsFitted(Inventory);

  private MachineCutVerdict Evaluate(
    MachiningJob? job,
    MachineKind kind,
    MachineKindStep? step,
    float speed
  ) {
    if (AwaitsTurn)
      return MachineCutVerdict.TurnDue;
    return MachineCut.Verdict(
      job,
      kind,
      ToolSpec(),
      DiagramMet(job, kind),
      job is null || ChipsAccept(job.Byproducts),
      speed
    );
  }

  private bool SyncPiece() {
    string? piece = Inventory[WorkSlot]
      .Itemstack?.Collectible?.Code?.ToString();
    string? step = CurrentJob().Step?.Step;
    if (piece == _piece && step == _step)
      return false;
    _piece = piece;
    _step = step;
    _diagram = null;
    _joules = 0d;
    _turns = 0d;
    _turned = false;
    ForgetAngle();
    if (
      Api?.Side == EnumAppSide.Server
      && Inventory[WorkSlot].Itemstack is { } mounted
    )
      Resume(mounted);
    return true;
  }

  private void OnSlotModified(int slot) {
    if (slot == WorkSlot ? SyncPiece() : slot is ToolSlot or ChipsSlot)
      MarkDirty(true);
  }

  /// <summary>Runs on the server at the start of every cut tick, held or not, before lapsed holds drop and before
  /// any credit.</summary>
  /// <param name="dt">Seconds since the last tick, about 0.25.</param>
  /// <returns>False to credit nothing this tick: the holds and the run stay, and <see cref="IsCutting"/> reads
  /// false.</returns>
  protected virtual bool BeforeCut(float dt) => true;

  private void OnCutTick(float dt) {
    if (Kind is not { } kind)
      return;
    MpRunReading drive = ReadDrive();
    bool driven = drive.SpeedRadS != 0f;
    float driveRadS = MathF.Abs(drive.SpeedRadS);
    float driveNm = driven ? drive.AvailableTorqueNm : 0f;
    if (
      driven != _driven
      || MathF.Round(Rpm(driveRadS)) != MathF.Round(Rpm(_driveRadS))
      || MathF.Round(driveNm) != MathF.Round(_driveNm)
    ) {
      _driven = driven;
      _driveRadS = driveRadS;
      _driveNm = driveNm;
      MarkDirty();
    }
    if (!BeforeCut(dt)) {
      ForgetAngle();
      if (SetCutting(false))
        MarkDirty();
      return;
    }
    if (kind.Feed == MachineFeed.Held) {
      DropLapsedHolds();
      if (_holds.Count == 0) {
        ForgetAngle();
        if (_running || _cutting) {
          _running = false;
          _cutting = false;
          _rate = 0f;
          MarkDirty();
        }
        return;
      }
    }
    if (!_running)
      return;
    bool changed = SyncPiece();
    bool redraw = changed;

    MpRunReading reading = ReadDrive();
    if (reading == MpRunReading.None) {
      ForgetAngle();
      changed |= SetCutting(false);
      if (changed)
        MarkDirty(redraw);
      return;
    }
    double gameSeconds = Api.World.Calendar is { } calendar
      ? dt * (double)calendar.SpeedOfTime * calendar.CalendarSpeedMul
      : 0d;
    float speed = MathF.Abs(reading.SpeedRadS);

    (MachiningJob? job, MachineKindStep? step) = CurrentJob();
    MachineCutVerdict verdict = Evaluate(job, kind, step, speed);
    if (verdict != _verdict) {
      _verdict = verdict;
      changed = true;
    }
    bool cutting = false;
    if (verdict == MachineCutVerdict.Ready) {
      float? turnAt = _turned ? null : job!.TurnAt;
      float energy = MachineCut.GameEnergy(job!, step!, Materials);
      if (energy <= 0f) {
        changed |= SetCutting(false);
        if (changed)
          MarkDirty(redraw);
        return;
      }
      if (job!.Strokes is int strokes) {
        bool first = double.IsNaN(_lastAngle) || reading.Step < _lastStep;
        double turned = first
          ? 0d
          : Math.Abs(reading.AngleRad - _lastAngle) / (2d * Math.PI);
        _lastAngle = reading.AngleRad;
        _lastStep = reading.Step;
        int before = (int)Math.Floor(_turns);
        _turns += turned;
        cutting = turned > 0d;
        _rate = cutting ? (float)(turned / strokes / dt) : 0f;
        changed |= cutting && (int)Math.Floor(_turns) != before;
        double goal = strokes * (double)(turnAt ?? 1f);
        if (_turns >= goal) {
          if (turnAt is null)
            Complete(job!);
          else {
            _turns = goal;
            ForgetAngle();
            OnTurnDue(job!);
          }
          changed = true;
        }
      } else {
        double goal = energy * (double)(turnAt ?? 1f);
        double remaining = goal - _joules;
        double credit = MachineCut.Credit(
          MachineCut.LoadTorque(kind, step, true),
          speed,
          gameSeconds,
          remaining
        );
        _joules += credit;
        cutting = credit > 0d;
        _rate = cutting ? (float)(credit / energy / dt) : 0f;
        changed |= cutting;
        if (credit >= remaining) {
          if (turnAt is null)
            Complete(job!);
          else {
            _joules = goal;
            OnTurnDue(job!);
          }
          changed = true;
        }
      }
    } else {
      ForgetAngle();
    }
    changed |= SetCutting(cutting);
    if (changed)
      MarkDirty(redraw);
  }

  private void Complete(MachiningJob job) {
    ItemStack? result = Stack(job.Output, job.Count);
    if (result is null) {
      Api.Logger.Warning(
        "[exlib] {0} job output '{1}' names no item or block; the cut produced nothing.",
        Block?.Code?.Path ?? "machine tool",
        job.Output
      );
      _joules = 0d;
      _turns = 0d;
      ForgetAngle();
      return;
    }
    Inventory[WorkSlot].Itemstack = result;
    Inventory[WorkSlot].MarkDirty();
    foreach (MachiningByproduct byproduct in job.Byproducts)
      if (Stack(byproduct.Code, byproduct.Count) is { } chips)
        PutInChips(chips);
    if (MachineToolWear.Apply(Inventory[ToolSlot], job.Wear) is { } spent)
      PutInChips(spent);
    _piece = result.Collectible.Code.ToString();
    _step = CurrentJob().Step?.Step;
    _diagram = null;
    _joules = 0d;
    _turns = 0d;
    _turned = false;
    ForgetAngle();
    OnJobDone(job);
  }

  /// <summary>Called on the server once a job's output is in the work slot, after its byproducts, the tool's wear and
  /// the piece, step and diagram state are settled, and before the tick marks the entity dirty. The base does
  /// nothing.</summary>
  /// <param name="job">The job that finished.</param>
  protected virtual void OnJobDone(MachiningJob job) { }

  /// <summary>Called on the server once the cut reaches its job's <see cref="MachiningJob.TurnAt"/> with the piece not
  /// turned over, before the tick marks the entity dirty. The base does nothing.</summary>
  /// <param name="job">The job that stopped.</param>
  protected virtual void OnTurnDue(MachiningJob job) { }

  /// <summary>How far along the mounted job's clip the machine is drawn, for the pose of the element a piece's anchor
  /// names as its <see cref="MachineAnchor.Parent"/>. The base reads the synced progress; a machine that draws the clip
  /// at another frame answers that one.</summary>
  /// <returns>0 to 1, the clip's first frame to its last.</returns>
  protected virtual float PieceFraction => MountClip?.Fraction ?? 0f;

  /// <summary>The selection box of the mounted piece for the kind's <see cref="MachineKind.PieceControl"/>: the
  /// hull of the piece's shape under its mount's anchor, or the mount's <see cref="MachineMount.Box"/>, moved by the
  /// offset the mounted job's clip gives the anchor's <see cref="MachineAnchor.Parent"/> element at
  /// <see cref="PieceFraction"/>.</summary>
  /// <param name="controlId">The control's id.</param>
  /// <returns>Voxels of the block's north frame; empty for any other control, a kind with no piece control, an empty
  /// work slot, a piece with no mount entry or a shape that does not resolve.</returns>
  public IReadOnlyList<Cuboidf> ControlBoxesOf(string controlId) {
    if (
      Kind is not { PieceControl: { } control } kind
      || !string.Equals(control, controlId, StringComparison.Ordinal)
      || Inventory[WorkSlot].Itemstack is not { Collectible: { } } piece
      || Api is null
    )
      return [];
    string code = piece.Collectible.Code.ToString();
    MachineMount? mount = kind.Mounts.FirstOrDefault(m =>
      string.Equals(m.Item, code, StringComparison.OrdinalIgnoreCase)
    );
    MachineAnchor? anchor = mount is null
      ? null
      : kind.Anchors.FirstOrDefault(a =>
        string.Equals(a.Name, mount.Anchor, StringComparison.OrdinalIgnoreCase)
      );
    if (mount is null || anchor is null)
      return [];
    if (PieceBox(piece, anchor, mount.Rotation, mount.Box) is not { } box)
      return [];
    if (anchor.Parent is { } parent && MountClip is { } mounted) {
      Vector3 moved = MachineClipOffset.Of(
        Block?.Code?.ToString() ?? "",
        mounted.Clip,
        parent,
        PieceFraction,
        MachineShape
      );
      box = new Cuboidf(
        box.X1 + moved.X,
        box.Y1 + moved.Y,
        box.Z1 + moved.Z,
        box.X2 + moved.X,
        box.Y2 + moved.Y,
        box.Z2 + moved.Z
      );
    }
    return [box];
  }

  private Cuboidf? PieceBox(
    ItemStack piece,
    MachineAnchor anchor,
    Vector3 rotation,
    Cuboidf? own
  ) =>
    MachinePieceBox.Of(
      piece.Collectible.Code.ToString(),
      anchor,
      rotation,
      own,
      () => PieceShape(piece)
    );

  private Shape? MachineShape() =>
    Block?.Shape?.Base is { } location ? ShapeAt(location) : null;

  private Shape? PieceShape(ItemStack piece) =>
    (
      piece.Class == EnumItemClass.Item ? piece.Item?.Shape : piece.Block?.Shape
    )?.Base
      is { } location
      ? ShapeAt(location)
      : null;

  private Shape? ShapeAt(AssetLocation location) =>
    Shape.TryGet(
      Api,
      location
        .Clone()
        .WithPathPrefixOnce("shapes/")
        .WithPathAppendixOnce(".json")
    );

  private ItemStack? Stack(string code, int count) {
    var location = new AssetLocation(code);
    CollectibleObject? collectible =
      (CollectibleObject?)Api.World.GetItem(location)
      ?? Api.World.GetBlock(location);
    return collectible is null ? null : new ItemStack(collectible, count);
  }

  private bool ChipsAccept(IReadOnlyList<MachiningByproduct> byproducts) {
    if (byproducts.Count == 0)
      return true;
    string code = byproducts[0].Code;
    if (
      byproducts.Any(b =>
        !string.Equals(b.Code, code, StringComparison.OrdinalIgnoreCase)
      ) || Stack(code, 1) is not { } one
    )
      return false;
    return ChipsRoom(one, byproducts.Sum(b => b.Count));
  }

  private bool ChipsRoom(ItemStack stack, int count) {
    ItemStack? held = Inventory[ChipsSlot].Itemstack;
    if (held is null)
      return count <= stack.Collectible.MaxStackSize;
    return held.Collectible.Equals(stack.Collectible)
      && held.StackSize + count <= held.Collectible.MaxStackSize;
  }

  private void PutInChips(ItemStack stack) {
    ItemSlot chips = Inventory[ChipsSlot];
    if (!ChipsRoom(stack, stack.StackSize)) {
      Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 1.0, 0.5));
      return;
    }
    if (chips.Empty)
      chips.Itemstack = stack;
    else
      chips.Itemstack.StackSize += stack.StackSize;
    chips.MarkDirty();
  }

  #endregion

  #region Block info

  private static string NameOf(string key, string fallback) =>
    Lang.GetIfExists(key + fallback) ?? fallback;

  private bool MadeHere(MachineKind kind, ItemStack piece) {
    string code = piece.Collectible.Code.ToString();
    foreach (MachiningJob job in Jobs.All)
      if (
        string.Equals(job.Output, code, StringComparison.OrdinalIgnoreCase)
        && MachineCut.OffersTo(job, kind)
        && kind.StepOf(job.Step) is not null
      )
        return true;
    return false;
  }

  /// <summary>The lang key of the info line for a finished piece, which takes the piece's name as <c>{0}</c>.</summary>
  protected virtual string DoneInfoKey => "exlib:machine-tool-info-done";

  /// <summary>The lang key of the info line for a piece waiting to be turned over, which takes the piece's name as
  /// <c>{0}</c>.</summary>
  protected virtual string TurnInfoKey => "exlib:machine-tool-info-turn";

  /// <summary>The block-info line for the mounted piece: the step and its percent, or its stroke count on a stroke job, that it waits to be turned over, why the machine will not cut it, that it is a finished piece to take out, or that no job takes it here.
  /// A machine not cutting is judged against the drive of the last cut tick: a still or missing drive reads as no drive.
  /// With the work slot empty and the drive turning at the last cut tick, it names what the machine waits for: a piece, a tool
  /// when none is fitted, and the feed control held on a held kind.</summary>
  /// <returns>The line, or null when the block names no kind, the work slot is empty and the drive stands, the piece's
  /// item does not resolve, or the block's <c>infoLines</c> do not declare the line's key.</returns>
  public string? InfoLine() =>
    InfoEntry() is { } entry && InfoLines.Writes(this, entry.Key)
      ? Lang.Get(entry.Key, entry.Args)
      : null;

  private (string Key, object[] Args)? InfoEntry() {
    if (Kind is not { } kind)
      return null;
    ItemStack? held = Inventory[WorkSlot].Itemstack;
    if (held is null)
      return WaitsFor() is { } wants
        ? (
          "exlib:machine-tool-info-empty",
          [string.Join(", ", wants.Select(want => Lang.Get(want)))]
        )
        : null;
    // A piece whose item did not resolve has no name to print.
    if (held.Collectible is null)
      return null;

    (MachiningJob? job, MachineKindStep? step) = CurrentJob();
    if (job is null || step is null)
      return (
        MadeHere(kind, held) ? DoneInfoKey : "exlib:machine-tool-info-nojob",
        [held.GetName()]
      );

    MachineCutVerdict verdict = _running
      ? _verdict
      : Evaluate(job, kind, step, _driven ? 1f : 0f);
    return verdict switch {
      MachineCutVerdict.NoTool => ("exlib:machine-tool-info-notool", []),
      MachineCutVerdict.WrongTool => (
        "exlib:machine-tool-info-wrongtool",
        [NameOf("exlib:machine-tool-kind-", step.Tooling)]
      ),
      MachineCutVerdict.TierShort => (
        "exlib:machine-tool-info-tier",
        [job.MinTier]
      ),
      MachineCutVerdict.NoFixture => (
        "exlib:machine-tool-info-nofixture",
        [string.Join(" / ", DiagramsNeeded())]
      ),
      MachineCutVerdict.ChipsFull => ("exlib:machine-tool-info-chips", []),
      MachineCutVerdict.NoDrive => ("exlib:machine-tool-info-nodrive", []),
      MachineCutVerdict.TurnDue => (TurnInfoKey, [held.GetName()]),
      _ => (
        (
          _running ? "exlib:machine-tool-info-cutting"
          : kind.Feed == MachineFeed.Held ? "exlib:machine-tool-info-held"
          : "exlib:machine-tool-info-stopped"
        )
          + (
            job.Strokes is null ? ""
            : job.Teeth is null ? "-strokes"
            : "-teeth"
          ),
        job.Strokes is int strokes
          ?
          [
            NameOf("exlib:machine-step-", step.Step),
            job.Teeth is int teeth
              ? StrokesDone * teeth / strokes
              : StrokesDone,
            job.Teeth ?? strokes,
          ]
          : [NameOf("exlib:machine-step-", step.Step), (int)(Progress * 100d)]
      ),
    };
  }

  /// <summary>What the machine waits for while its work slot is empty and its drive turned at the last cut tick.</summary>
  /// <returns>The lang keys of a piece, of a tool when none is fitted and of the feed control held on a held kind, in
  /// that order; null when the work slot holds a piece, the drive stands or the block names no kind.</returns>
  internal IReadOnlyList<string>? WaitsFor() {
    if (!_driven || !Inventory[WorkSlot].Empty || Kind is not { } kind)
      return null;
    List<string> wants = ["exlib:machine-tool-wait-piece"];
    if (!HasTool)
      wants.Add("exlib:machine-tool-wait-tool");
    if (kind.Feed == MachineFeed.Held)
      wants.Add("exlib:machine-tool-wait-hold");
    return wants;
  }

  /// <summary>The block-info line of the drive at the last cut tick: its speed and the torque the rest of the run
  /// has to spare.</summary>
  /// <returns>The line, or null when the drive stood at the last cut tick, the block names no kind, or the block's
  /// <c>infoLines</c> do not declare the line's key.</returns>
  internal string? DriveLine() =>
    _driven
    && Kind is not null
    && InfoLines.Writes(this, ExlibLang.MachineToolInfoDrive)
      ? Lang.Get(
        ExlibLang.MachineToolInfoDrive,
        ExMeasure.Speed(_driveRadS),
        MathF.Round(_driveNm)
      )
      : null;

  private static float Rpm(float radPerSecond) => radPerSecond * 30f / MathF.PI;

  public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) {
    base.GetBlockInfo(forPlayer, dsc);
    string? line = InfoLine();
    if (line != null)
      dsc.AppendLine(line);
    string? drive = DriveLine();
    if (drive != null)
      dsc.AppendLine(drive);
  }

  #endregion
}
