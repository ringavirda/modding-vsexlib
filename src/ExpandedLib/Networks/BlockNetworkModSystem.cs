using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ExpandedLib.FastForwarding;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Networks;

/// <summary>
/// Graph manager for all block networks: node add/remove, BFS fracture detection, and per-tick
/// dispatch. All type-specific state and logic live in the concrete <see cref="BlockNetwork"/>
/// subclasses.
/// </summary>
public class BlockNetworkModSystem : ModSystem {
  #region Graph storage
  private readonly Dictionary<Guid, BlockNetwork> _networks = [];
  private readonly Dictionary<BlockPos, Guid> _posToNetwork = [];
  private readonly Dictionary<NodeKey, Guid> _nodeToNetwork = [];

  /// <summary>The slots indexed for each claimed position, so a removal or move needs no world read.</summary>
  private readonly Dictionary<BlockPos, byte[]> _slotsAt = [];
  private readonly Dictionary<string, Func<BlockNetwork>> _factories = [];

  /// <summary>Networks whose connectivity could not be decided, mapped to their unreadable node positions.</summary>
  private readonly Dictionary<Guid, HashSet<BlockPos>> _unreadableNodes = [];

  private readonly Dictionary<string, string> _factoryOwners = [];

  /// <summary>Milliseconds between the server listener's fires; the finest cadence a network's <see cref="BlockNetwork.StepIntervalMs"/> resolves to.</summary>
  public const int ListenerIntervalMs = 200;

  private readonly Dictionary<string, int> _phaseMs = [];

  private readonly Dictionary<string, int> _sinceStepMs = [];

  /// <summary>Registers the factory for <paramref name="networkType"/>, replacing any earlier factory for the same type.
  /// A type already held by another assembly is replaced with a Warning naming both assemblies; use
  /// <see cref="ReplaceNetworkType"/> to replace on purpose.</summary>
  /// <param name="networkType">The network type key blocks name in their network behaviour.</param>
  /// <param name="factory">Builds a fresh network of that type.</param>
  /// <returns><c>true</c> when an earlier factory for the type was replaced.</returns>
  [MethodImpl(MethodImplOptions.NoInlining)]
  public bool RegisterNetworkType(
    string networkType,
    Func<BlockNetwork> factory
  ) =>
    RegisterNetworkType(
      networkType,
      factory,
      Assembly.GetCallingAssembly().GetName().Name ?? "unknown assembly"
    );

  internal bool RegisterNetworkType(
    string networkType,
    Func<BlockNetwork> factory,
    string owner
  ) {
    bool replaced = _factories.ContainsKey(networkType);
    if (
      replaced
      && _factoryOwners.TryGetValue(networkType, out string? previous)
      && previous != owner
    )
      RegistryLog.Replaced(
        "BlockNetworkModSystem",
        networkType,
        previous,
        owner
      );
    _factories[networkType] = factory;
    _factoryOwners[networkType] = owner;
    return replaced;
  }

  /// <summary>Replaces the factory for <paramref name="networkType"/> on purpose, logging nothing; the
  /// calling assembly becomes the type's owner. Adds the type when none is registered.</summary>
  /// <param name="networkType">The network type key blocks name in their network behaviour.</param>
  /// <param name="factory">Builds a fresh network of that type.</param>
  /// <returns><c>true</c> when an earlier factory for the type was replaced.</returns>
  [MethodImpl(MethodImplOptions.NoInlining)]
  public bool ReplaceNetworkType(string networkType, Func<BlockNetwork> factory) {
    bool replaced = _factories.ContainsKey(networkType);
    _factories[networkType] = factory;
    _factoryOwners[networkType] =
      Assembly.GetCallingAssembly().GetName().Name ?? "unknown assembly";
    return replaced;
  }

  /// <summary>Every network type a factory has been registered for.</summary>
  public IReadOnlyCollection<string> RegisteredNetworkTypes => _factories.Keys;

  /// <summary>The registry of fast-forward members and the groups they form with the networks; lookups made while a member's tick runs are recorded as its couplings.</summary>
  internal FastForwardDriver FastForward { get; }

  public BlockNetworkModSystem() {
    FastForward = new FastForwardDriver(this);
  }

  /// <summary>Server world accessor, available to network instances during their tick. Null on the client.</summary>
  public IServerWorldAccessor? ServerWorld { get; private set; }

  public override void StartServerSide(ICoreServerAPI api) {
    ServerWorld = api.World;
    api.Event.RegisterGameTickListener(
      dt => ListenerTick(api.World.BlockAccessor, dt),
      ListenerIntervalMs
    );
  }

  internal BlockNetwork? NetworkById(Guid id) =>
    _networks.TryGetValue(id, out BlockNetwork? net) ? net : null;

  /// <summary>Every live network instance. Server-side only; the client graph is empty.</summary>
  public IEnumerable<BlockNetwork> AllNetworks => _networks.Values;

  /// <summary>Returns the network that owns <paramref name="pos"/>, or <c>null</c>.</summary>
  public BlockNetwork? GetNetworkAt(BlockPos pos) {
    FastForward.Record(pos);
    return
      _posToNetwork.TryGetValue(pos, out Guid id)
      && _networks.TryGetValue(id, out var net)
      ? net
      : null;
  }

  /// <summary>Returns the network that owns the node <paramref name="key"/>, or <c>null</c>.</summary>
  public BlockNetwork? GetNetworkAt(NodeKey key) {
    FastForward.Record(key.Pos);
    return
      _nodeToNetwork.TryGetValue(key, out Guid id)
      && _networks.TryGetValue(id, out var net)
      ? net
      : null;
  }

  /// <summary>Asks each live network of <paramref name="networkType"/> that borders <paramref name="pos"/> whether it would take <paramref name="block"/> there. A network type that does not implement <see cref="INetworkPlacementCheck"/> takes any member.</summary>
  /// <param name="world">The accessor the placement reads.</param>
  /// <param name="pos">The cell the block would fill; nothing is placed there yet.</param>
  /// <param name="block">The variant about to be placed.</param>
  /// <param name="networkType">The type of the networks to ask.</param>
  /// <param name="failureCode">Set to the refusing network's code on a refusal; untouched otherwise.</param>
  /// <returns>False when any asked network refuses the member.</returns>
  public bool CanPlaceMember(
    IBlockAccessor world,
    BlockPos pos,
    Block block,
    string networkType,
    ref string failureCode
  ) {
    var asked = new HashSet<Guid>();
    foreach (BlockFacing face in BlockFacing.ALLFACES) {
      BlockNetwork? net = GetNetworkAt(pos.AddCopy(face));
      if (
        net is not INetworkPlacementCheck check
        || net.NetworkType != networkType
        || !asked.Add(net.Id)
      )
        continue;
      if (!check.AcceptsMember(world, pos, block, out string code)) {
        failureCode = code;
        return false;
      }
    }
    return true;
  }

  /// <summary>Returns the network across <paramref name="connectorFace"/> from <paramref name="connectorPos"/>, or null when the cell there has no reciprocating connector.</summary>
  public BlockNetwork? GetConnectedNetworkAcross(
    IBlockAccessor world,
    BlockPos connectorPos,
    BlockFacing connectorFace
  ) {
    BlockPos neighbourPos = connectorPos.AddCopy(connectorFace);
    return NetworkMembership.CouplesAt(
      world,
      neighbourPos,
      connectorFace.Opposite
    )
      ? GetNetworkAt(neighbourPos)
      : null;
  }

  /// <summary>Creates a network for <paramref name="networkType"/>, or null when no factory is registered.</summary>
  private BlockNetwork? TryCreateNetwork(string networkType) =>
    _factories.TryGetValue(networkType, out var factory) ? factory() : null;

  /// <summary>Registered network types, for diagnostics.</summary>
  private string RegisteredTypes() =>
    _factories.Count == 0
      ? "(none)"
      : string.Join(", ", _factories.Keys.Order());

  /// <summary>Creates a network of a type already known registered; throws if none is registered.</summary>
  private BlockNetwork CreateNetwork(string networkType) =>
    TryCreateNetwork(networkType)
    ?? throw new InvalidOperationException(
      $"No factory registered for network type '{networkType}', reached from an existing network of "
        + $"that type. Registered: {RegisteredTypes()}."
    );
  #endregion

  #region Graph node manipulation
  /// <summary>
  /// Adds <paramref name="pos"/> to the network graph, merging adjacent networks
  /// of the same type as needed.
  /// </summary>
  /// <param name="broadcast">When <c>true</c> (default), immediately broadcasts state to clients.</param>
  public virtual void AddNode(
    IBlockAccessor world,
    BlockPos pos,
    string networkType,
    bool broadcast = true
  ) {
    FastForward.RaiseEpoch();
    var connectedNeighbors = GetConnectedNeighbors(world, pos, networkType)
      .ToList();

    var adjacentNetworks = connectedNeighbors
      .Where(_posToNetwork.ContainsKey)
      .Select(p => _networks[_posToNetwork[p]])
      .Distinct()
      .ToList();

    if (adjacentNetworks.Count == 0) {
      BlockNetwork? net = TryCreateNetwork(networkType);
      if (net == null) {
        // Reached only for an isolated node; a placement joining an existing run never invokes the factory.
        ServerWorld?.Logger.Error(
          "[exlib] Block network: '{0}' at {1} declares network type '{2}', which no mod registered. "
            + "The block is placed but joins no network. Registered types: {3}. "
            + "Call BlockNetworkModSystem.RegisterNetworkType from ModSystem.Start.",
          world.GetBlock(pos)?.Code?.ToString() ?? "unknown block",
          pos,
          networkType,
          RegisteredTypes()
        );
        return;
      }

      Claim(net, pos, SlotsOf(world, pos, networkType));
      _networks[net.Id] = net;
      net.OnTopologyChanged();
    } else {
      var primaryNet = adjacentNetworks[0];
      Claim(primaryNet, pos, SlotsOf(world, pos, networkType));

      for (int i = 1; i < adjacentNetworks.Count; i++) {
        var netToMerge = adjacentNetworks[i];
        if (!primaryNet.CanMerge(netToMerge, world))
          continue;

        Absorb(world, primaryNet, netToMerge);
      }

      primaryNet.OnTopologyChanged();
      if (broadcast)
        primaryNet.BroadcastUpdate(world);
    }
  }

  private void Absorb(
    IBlockAccessor world,
    BlockNetwork primaryNet,
    BlockNetwork netToMerge
  ) {
    foreach (var nPos in netToMerge.Nodes) {
      Claim(primaryNet, nPos, SlotsHeldAt(nPos));
    }

    // A suspended review carries over to the merged network.
    if (_unreadableNodes.TryGetValue(netToMerge.Id, out var pending)) {
      if (_unreadableNodes.TryGetValue(primaryNet.Id, out var carried))
        carried.UnionWith(pending);
      else
        _unreadableNodes[primaryNet.Id] = pending;
    }

    primaryNet.OnMerge(netToMerge, world);
    DissolveNetwork(netToMerge.Id);
  }

  /// <summary>
  /// Re-walks the graph from the cell at <paramref name="pos"/> after the far cells it lists changed: merges the networks
  /// of the far cells it now shares a listing with, and splits the network when a listing is gone. Does nothing for a
  /// cell on no network.
  /// </summary>
  /// <param name="world">The accessor the walk reads.</param>
  /// <param name="pos">The cell whose <see cref="INetworkFarNeighbours"/> changed.</param>
  public void Relink(IBlockAccessor world, BlockPos pos) {
    if (
      !_posToNetwork.TryGetValue(pos, out Guid netId)
      || !_networks.TryGetValue(netId, out BlockNetwork? network)
    )
      return;
    FastForward.RaiseEpoch();
    var others = GetConnectedNeighbors(world, pos, network.NetworkType)
      .Where(_posToNetwork.ContainsKey)
      .Select(p => _networks[_posToNetwork[p]])
      .Where(n => n != network)
      .Distinct()
      .ToList();
    foreach (var other in others) {
      if (!network.CanMerge(other, world))
        continue;
      Absorb(world, network, other);
    }
    ReviewConnectivity(world, netId, network, broadcast: true);
  }

  /// <summary>
  /// Removes <paramref name="pos"/> from the network graph, running BFS fracture
  /// detection and splitting the network if it disconnects.
  /// </summary>
  /// <param name="broadcast">When <c>true</c> (default), broadcasts the updated state to surviving fragments.</param>
  public virtual void RemoveNode(
    IBlockAccessor world,
    BlockPos pos,
    bool broadcast = true
  ) {
    if (!_posToNetwork.TryGetValue(pos, out Guid netId))
      return;
    if (!_networks.TryGetValue(netId, out BlockNetwork? network))
      return;

    network.Nodes.Remove(pos);
    _posToNetwork.Remove(pos);
    Unindex(network, pos);

    if (network.Nodes.Count == 0) {
      FastForward.RaiseEpoch();
      DissolveNetwork(netId);
      return;
    }

    ReviewConnectivity(world, netId, network, broadcast);
  }
  #endregion

  #region Connectivity review
  /// <summary>Decides whether <paramref name="network"/> is still one run; splits it, or defers the decision when part of it is behind an unloaded chunk.</summary>
  private void ReviewConnectivity(
    IBlockAccessor world,
    Guid netId,
    BlockNetwork network,
    bool broadcast
  ) {
    HashSet<BlockPos> visited = WalkFromAnyNode(world, network);

    if (visited.Count < network.Nodes.Count) {
      var unreadable = network
        .Nodes.Where(p => world.GetChunkAtBlockPos(p) == null)
        .ToHashSet();

      if (unreadable.Count > 0) {
        // Suspended, not answered: every node position comes from a placed block.
        _unreadableNodes[netId] = unreadable;
        Settle(world, network, broadcast);
        return;
      }

      _unreadableNodes.Remove(netId);
      Fracture(world, netId, network, broadcast);
      return;
    }

    _unreadableNodes.Remove(netId);
    Settle(world, network, broadcast);
  }

  /// <summary>Walks the graph from one node of <paramref name="network"/> and returns everything reached, restricted to nodes already in the set.</summary>
  private HashSet<BlockPos> WalkFromAnyNode(
    IBlockAccessor world,
    BlockNetwork network
  ) {
    BlockPos startNode = network.Nodes.First();
    var visited = new HashSet<BlockPos> { startNode };
    var queue = new Queue<BlockPos>();
    queue.Enqueue(startNode);

    while (queue.Count > 0) {
      BlockPos curr = queue.Dequeue();
      foreach (
        var adj in GetConnectedNeighbors(world, curr, network.NetworkType)
      ) {
        if (network.Nodes.Contains(adj) && visited.Add(adj))
          queue.Enqueue(adj);
      }
    }

    return visited;
  }

  /// <summary>Rebuilds each connected component of <paramref name="network"/> as a network of its own,
  /// each inheriting its proportional share of the original state.</summary>
  private void Fracture(
    IBlockAccessor world,
    Guid netId,
    BlockNetwork network,
    bool broadcast
  ) {
    FastForward.RaiseEpoch();
    var unassigned = new HashSet<BlockPos>(network.Nodes);
    DissolveNetwork(netId);

    while (unassigned.Count > 0) {
      BlockPos newStart = unassigned.First();
      BlockNetwork newNet = CreateNetwork(network.NetworkType);
      _networks[newNet.Id] = newNet;

      var bfsQueue = new Queue<BlockPos>();
      bfsQueue.Enqueue(newStart);
      unassigned.Remove(newStart);
      Claim(newNet, newStart, SlotsHeldAt(newStart));

      while (bfsQueue.Count > 0) {
        BlockPos curr = bfsQueue.Dequeue();
        foreach (
          var adj in GetConnectedNeighbors(world, curr, network.NetworkType)
        ) {
          if (unassigned.Contains(adj)) {
            unassigned.Remove(adj);
            Claim(newNet, adj, SlotsHeldAt(adj));
            bfsQueue.Enqueue(adj);
          }
        }
      }

      if (newNet.SupportsPartialSplit)
        newNet.OnSplitFragment(network, newNet.NodeKeys);
      else
        newNet.OnSplitFragment(network, world);
      newNet.OnTopologyChanged();

      if (broadcast)
        newNet.BroadcastUpdate(world);
    }
  }

  /// <summary>Leaves <paramref name="network"/> as one run and notifies it that its node set may have moved.</summary>
  private static void Settle(
    IBlockAccessor world,
    BlockNetwork network,
    bool broadcast
  ) {
    network.OnTopologyChanged();
    if (broadcast)
      network.BroadcastUpdate(world);
  }

  /// <summary>Adds <paramref name="pos"/> to <paramref name="net"/> with a node at each of <paramref name="slots"/>, replacing the position's earlier index entries.</summary>
  private void Claim(BlockNetwork net, BlockPos pos, byte[] slots) {
    net.Nodes.Add(pos);
    _posToNetwork[pos] = net.Id;
    _slotsAt[pos] = slots;
    foreach (byte slot in slots) {
      var key = new NodeKey(pos, slot);
      net.NodeKeys.Add(key);
      _nodeToNetwork[key] = net.Id;
    }
  }

  /// <summary>Drops the index entries of <paramref name="pos"/> held for <paramref name="net"/>.</summary>
  private void Unindex(BlockNetwork net, BlockPos pos) {
    if (!_slotsAt.Remove(pos, out byte[]? slots))
      return;
    foreach (byte slot in slots) {
      var key = new NodeKey(pos, slot);
      net.NodeKeys.Remove(key);
      _nodeToNetwork.Remove(key);
    }
  }

  private byte[] SlotsHeldAt(BlockPos pos) =>
    _slotsAt.TryGetValue(pos, out byte[]? slots) ? slots : [0];

  /// <summary>The slots the member at <paramref name="pos"/> holds nodes at, slot 0 alone when it has none or declares none.</summary>
  private static byte[] SlotsOf(
    IBlockAccessor world,
    BlockPos pos,
    string networkType
  ) {
    var slots = NetworkMembership
      .Resolve(world, pos, networkType)
      ?.Slots(world, pos);
    return slots == null || slots.Count == 0 ? [0] : [.. slots.Distinct()];
  }

  /// <summary>Drops <paramref name="netId"/> and anything the graph remembers about it.</summary>
  private void DissolveNetwork(Guid netId) {
    _networks.Remove(netId);
    _unreadableNodes.Remove(netId);
  }
  #endregion

  /// <summary>Rebuilds the network rooted at <paramref name="rootPos"/> via BFS, replacing every network the walk reaches. The rebuilt
  /// network takes the old root network's state through <see cref="BlockNetwork.InheritStateFrom"/>, each other network's through
  /// <see cref="BlockNetwork.OnMerge"/>, and of a network reached in part the share <c>OnSplitFragment</c> gives the cells reached;
  /// each connected part of that network's loaded remainder becomes a network of its own, and its unloaded cells leave the graph
  /// (exdocs exlib/design/mechanics/pipe-network.md). Raises the fast-forward epoch, so groups take the new networks.</summary>
  /// <returns>The rebuilt network; null when <paramref name="rootPos"/> holds no member of <paramref name="networkType"/>.</returns>
  public BlockNetwork? RebuildFromRoot(
    IBlockAccessor world,
    BlockPos rootPos,
    string networkType,
    bool broadcast = true
  ) {
    if (NetworkMembership.Resolve(world, rootPos, networkType) == null)
      return null;

    FastForward.RaiseEpoch();
    var reachable = new HashSet<BlockPos>();
    var bfsQueue = new Queue<BlockPos>();
    reachable.Add(rootPos);
    bfsQueue.Enqueue(rootPos);

    while (bfsQueue.Count > 0) {
      var curr = bfsQueue.Dequeue();
      foreach (var neighbor in GetConnectedNeighbors(world, curr, networkType)) {
        if (reachable.Add(neighbor))
          bfsQueue.Enqueue(neighbor);
      }
    }

    var oldNetIds = new HashSet<Guid>();
    foreach (var pos in reachable) {
      if (_posToNetwork.TryGetValue(pos, out Guid id))
        oldNetIds.Add(id);
    }

    _posToNetwork.TryGetValue(rootPos, out Guid rootOldId);
    // The root's network leads: InheritStateFrom may replace what an earlier merge put in.
    var taken = oldNetIds
      .Where(_networks.ContainsKey)
      .OrderBy(id => id != rootOldId)
      .Select(id =>
        (Net: _networks[id], Keys: _networks[id].NodeKeys.ToHashSet())
      )
      .ToList();

    foreach (var (oldNet, _) in taken) {
      foreach (var p in oldNet.Nodes) {
        _posToNetwork.Remove(p);
        Unindex(oldNet, p);
      }
      DissolveNetwork(oldNet.Id);
    }

    var newNet = CreateNetwork(networkType);
    newNet.RootPos = rootPos.Copy();

    foreach (var pos in reachable) {
      Claim(newNet, pos, SlotsOf(world, pos, networkType));
    }

    _networks[newNet.Id] = newNet;

    foreach (var (oldNet, keys) in taken) {
      if (oldNet.Nodes.All(reachable.Contains)) {
        if (oldNet.Id == rootOldId)
          newNet.InheritStateFrom(oldNet);
        else
          newNet.OnMerge(oldNet, world);
        continue;
      }
      newNet.OnMerge(PartOf(world, oldNet, keys, reachable), world);
      Reform(world, oldNet, reachable, broadcast);
    }

    newNet.OnTopologyChanged();

    if (broadcast)
      newNet.BroadcastUpdate(world);

    return newNet;
  }

  /// <summary>A network outside the graph holding the cells of <paramref name="original"/> in <paramref name="cells"/>
  /// under the keys they held there, seeded with the share its type's split hands them.</summary>
  private BlockNetwork PartOf(
    IBlockAccessor world,
    BlockNetwork original,
    IReadOnlySet<NodeKey> keys,
    IReadOnlySet<BlockPos> cells
  ) {
    var part = CreateNetwork(original.NetworkType);
    foreach (var pos in original.Nodes.Where(cells.Contains))
      part.Nodes.Add(pos);
    foreach (var key in keys.Where(k => part.Nodes.Contains(k.Pos)))
      part.NodeKeys.Add(key);
    SeedFragment(world, part, original);
    return part;
  }

  /// <summary>Puts each connected part of the loaded cells of <paramref name="original"/> outside <paramref name="taken"/>
  /// on a network of its own, seeded with its share; the cells in unloaded chunks join none.</summary>
  private void Reform(
    IBlockAccessor world,
    BlockNetwork original,
    IReadOnlySet<BlockPos> taken,
    bool broadcast
  ) {
    var unassigned = original
      .Nodes.Where(p =>
        !taken.Contains(p) && world.GetChunkAtBlockPos(p) != null
      )
      .ToHashSet();

    while (unassigned.Count > 0) {
      BlockPos start = unassigned.First();
      unassigned.Remove(start);
      var fragment = CreateNetwork(original.NetworkType);
      _networks[fragment.Id] = fragment;

      var queue = new Queue<BlockPos>();
      queue.Enqueue(start);
      while (queue.Count > 0) {
        BlockPos curr = queue.Dequeue();
        Claim(fragment, curr, SlotsOf(world, curr, original.NetworkType));
        foreach (
          var adj in GetConnectedNeighbors(world, curr, original.NetworkType)
        ) {
          if (unassigned.Remove(adj))
            queue.Enqueue(adj);
        }
      }

      SeedFragment(world, fragment, original);
      fragment.OnTopologyChanged();

      if (broadcast)
        fragment.BroadcastUpdate(world);
    }
  }

  private static void SeedFragment(
    IBlockAccessor world,
    BlockNetwork fragment,
    BlockNetwork original
  ) {
    if (fragment.SupportsPartialSplit)
      fragment.OnSplitFragment(original, fragment.NodeKeys);
    else
      fragment.OnSplitFragment(original, world);
  }

  #region Tick
  /// <summary>Advances server time by <paramref name="dt"/> and steps every live network of each type whose
  /// <see cref="BlockNetwork.StepIntervalMs"/> (read from the type's first live network) has accrued, as the server
  /// listener does every <see cref="ListenerIntervalMs"/>. Time accrues per type and keeps its overshoot. A stepped
  /// network gets <see cref="BlockNetwork.OnTick"/> with the seconds since its type last stepped (at most twice the
  /// interval), then <see cref="BlockNetwork.OnTickPublished"/> once every due network has stepped. A network in a group that is replaying or frozen is not stepped; after the step the groups' missed game time is replayed.</summary>
  /// <param name="blockAccessor">The accessor the networks read and write through.</param>
  /// <param name="dt">Seconds since the previous call, normally <see cref="ListenerIntervalMs"/> / 1000.</param>
  public void ListenerTick(IBlockAccessor blockAccessor, float dt) {
    int elapsedMs = (int)Math.Round(dt * 1000f);
    ResumeSuspendedReviews(blockAccessor);
    var live = _networks.Values.ToList();
    var types = live.GroupBy(n => n.NetworkType).ToList();
    foreach (string stale in _phaseMs.Keys.ToList())
      if (!types.Any(g => g.Key == stale)) {
        _phaseMs.Remove(stale);
        _sinceStepMs.Remove(stale);
      }

    var due = new List<(BlockNetwork Network, int AccruedMs)>();
    foreach (var group in types) {
      string type = group.Key;
      int interval = Math.Max(1, group.First().StepIntervalMs);
      int phase = _phaseMs.GetValueOrDefault(type) + elapsedMs;
      int since = _sinceStepMs.GetValueOrDefault(type) + elapsedMs;
      if (phase >= interval) {
        foreach (var network in group)
          due.Add((network, Math.Min(since, 2 * interval)));
        phase = Math.Min(phase - interval, interval - 1);
        since = 0;
      }
      _phaseMs[type] = phase;
      _sinceStepMs[type] = since;
    }

    FastForward.EnsureBuilt();
    Step(
      blockAccessor,
      due.Where(d => !FastForward.IsNetworkHeld(d.Network.Id)).ToList()
    );
    FastForward.Advance(blockAccessor, dt);
  }

  /// <summary>Steps every live network once with <paramref name="dt"/> seconds, whatever its
  /// <see cref="BlockNetwork.StepIntervalMs"/> and the time accrued, capped at twice the interval; resumes any
  /// suspended connectivity review first and calls <see cref="BlockNetwork.OnTickPublished"/> afterwards. For callers
  /// that drive the graph themselves; the server listener goes through <see cref="ListenerTick"/>. Networks held or frozen by a fast-forward group are skipped, and the groups' missed game time is replayed after the step.</summary>
  /// <param name="blockAccessor">The accessor the networks read and write through.</param>
  /// <param name="dt">Seconds the step covers.</param>
  public void ServerTick(IBlockAccessor blockAccessor, float dt) {
    ResumeSuspendedReviews(blockAccessor);
    int ms = (int)Math.Round(dt * 1000f);
    FastForward.EnsureBuilt();
    Step(
      blockAccessor,
      [
        .. _networks
          .Values.Where(n => !FastForward.IsNetworkHeld(n.Id))
          .Select(n => (n, Math.Min(ms, 2 * Math.Max(1, n.StepIntervalMs)))),
      ]
    );
    FastForward.Advance(blockAccessor, dt);
  }

  private void Step(
    IBlockAccessor blockAccessor,
    List<(BlockNetwork Network, int AccruedMs)> due
  ) {
    foreach (var (network, accruedMs) in due)
      network.OnTick(blockAccessor, accruedMs / 1000f, this);
    foreach (var (network, _) in due)
      if (_networks.ContainsKey(network.Id))
        network.OnTickPublished(blockAccessor, this);
  }

  /// <summary>Re-decides connectivity for every network a missing chunk left suspended, once one of its unreadable cells is readable again.</summary>
  private void ResumeSuspendedReviews(IBlockAccessor world) {
    if (_unreadableNodes.Count == 0)
      return;

    // Snapshot: a review rewrites both dictionaries mid-loop.
    var ready = _unreadableNodes
      .Where(e => e.Value.Any(p => world.GetChunkAtBlockPos(p) != null))
      .Select(e => e.Key)
      .ToList();

    foreach (Guid netId in ready) {
      if (_networks.TryGetValue(netId, out BlockNetwork? network))
        ReviewConnectivity(world, netId, network, broadcast: true);
      else
        _unreadableNodes.Remove(netId);
    }
  }
  #endregion

  #region Public utilities
  /// <summary>Returns the connector faces on <paramref name="pos"/> that have no valid network neighbour, as seen by <paramref name="member"/>. A face toward an unloaded chunk is not listed: the cell beyond is unseen, not open.</summary>
  public BlockFacing[] GetOpenConnectorFaces(
    IBlockAccessor world,
    BlockPos pos,
    INetworkMember member
  ) {
    var open = new List<BlockFacing>();
    foreach (var face in BlockFacing.ALLFACES) {
      if (!member.HasConnectorAt(world, pos, face))
        continue;

      BlockPos nPos = pos.AddCopy(face);
      if (world.GetChunkAtBlockPos(nPos) == null)
        continue;
      Block nBlock = world.GetBlock(nPos);

      bool connected =
        JoinsAcross(world, pos, member, world.GetBlock(pos), nBlock, nPos, face)
        || SealsAgainst(world, pos, nBlock, face);
      if (!connected)
        open.Add(face);
    }
    return open.Count == 0 ? [] : open.ToArray();
  }

  /// <summary>Returns positions graph-connected to <paramref name="pos"/> on <paramref name="networkType"/>: matching connector, same network type, not broken; then the far cells it and they list each other through <see cref="INetworkFarNeighbours"/>.</summary>
  public IEnumerable<BlockPos> GetConnectedNeighbors(
    IBlockAccessor world,
    BlockPos pos,
    string networkType
  ) {
    INetworkMember? source = NetworkMembership.Resolve(world, pos, networkType);
    if (source == null || !CouplesFrom(world, pos, source))
      yield break;

    foreach (var face in BlockFacing.ALLFACES) {
      if (source.HasConnectorAt(world, pos, face)) {
        BlockPos neighborPos = pos.AddCopy(face);
        if (
          JoinsAcross(
            world,
            pos,
            source,
            world.GetBlock(pos),
            world.GetBlock(neighborPos),
            neighborPos,
            face
          )
        )
          yield return neighborPos;
      }
    }

    foreach (BlockPos far in NetworkMembership.FarOf(world, pos)) {
      INetworkMember? partner = NetworkMembership.Resolve(
        world,
        far,
        networkType
      );
      if (
        partner != null
        && CouplesFrom(world, far, partner)
        && NetworkMembership.FarOf(world, far).Contains(pos)
      )
        yield return far;
    }
  }

  /// <summary>Whether the cell at <paramref name="pos"/> continues the run: not a fixed endpoint and not severed.</summary>
  internal static bool CouplesFrom(
    IBlockAccessor world,
    BlockPos pos,
    INetworkMember member
  ) => !member.IsNetworkEndPoint && !member.IsConnectionBroken(world, pos);

  /// <summary>Whether the block at <paramref name="pos"/> treats a non-network neighbour on <paramref name="face"/> as sealed.</summary>
  private static bool SealsAgainst(
    IBlockAccessor world,
    BlockPos pos,
    Block neighbour,
    BlockFacing face
  ) =>
    world.GetBlock(pos) is BlockNetworkNode node
    && node.IsValidNonNetworkConnection(world, pos, neighbour, face);

  /// <summary>Whether the cell across <paramref name="facing"/> joins <paramref name="source"/>. Both cells are
  /// asked whether they accept the other; the source cell is asked about <paramref name="sourceBlock"/>, so a
  /// block not yet placed at <paramref name="sourcePos"/> can be tested.</summary>
  internal static bool JoinsAcross(
    IBlockAccessor world,
    BlockPos sourcePos,
    INetworkMember source,
    Block sourceBlock,
    Block neighbourBlock,
    BlockPos neighbourPos,
    BlockFacing facing
  ) {
    INetworkMember? neighbour = NetworkMembership.Resolve(
      world,
      neighbourPos,
      source.NetworkTypeAt(world, sourcePos)
    );
    if (
      neighbour == null
      || !neighbour.HasConnectorAt(world, neighbourPos, facing.Opposite)
    )
      return false;

    // Matching connectors and type do not imply the two physically couple; see INetworkMember.AcceptsNeighbour.
    if (
      !source.AcceptsNeighbour(neighbourBlock)
      || !neighbour.AcceptsNeighbour(sourceBlock)
    )
      return false;

    return CouplesFrom(world, neighbourPos, neighbour);
  }

  /// <summary>Maps an orientation string of single-letter side codes ("ns", "we", "nsewud") to the faces it names, dropping unknown or repeated letters.</summary>
  public static BlockFacing[] SidesToFaces(string? orientation) =>
    [
      .. (orientation ?? "")
        .Select(c => SideToFace(c.ToString()))
        .OfType<BlockFacing>()
        .Distinct(),
    ];

  /// <summary>Maps a single-char side code ("n","s","e","w","u","d") to its <see cref="BlockFacing"/>.</summary>
  public static BlockFacing? SideToFace(string? side) =>
    side switch {
      "n" => BlockFacing.NORTH,
      "s" => BlockFacing.SOUTH,
      "e" => BlockFacing.EAST,
      "w" => BlockFacing.WEST,
      "u" => BlockFacing.UP,
      "d" => BlockFacing.DOWN,
      _ => null,
    };

  /// <summary>Returns <c>true</c> when <paramref name="neighbour"/> is a network block of type <paramref name="id"/>.</summary>
  public static bool IsCompatibleNetworkBlock(Block neighbour, string id) =>
    neighbour is INetworkConnector connector && connector.NetworkType == id;

  /// <summary>Position-aware compatibility: consults the connector's per-cell network type.</summary>
  public static bool IsCompatibleNetworkBlockAt(
    IBlockAccessor world,
    BlockPos pos,
    Block neighbour,
    string id
  ) =>
    neighbour is INetworkConnector connector
    && connector.NetworkTypeAt(world, pos) == id;

  public override void Dispose() {
    _networks.Clear();
    _posToNetwork.Clear();
    _nodeToNetwork.Clear();
    _slotsAt.Clear();
    _unreadableNodes.Clear();
    base.Dispose();
  }
  #endregion
}
