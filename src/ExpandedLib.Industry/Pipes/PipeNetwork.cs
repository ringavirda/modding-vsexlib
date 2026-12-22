using System;
using System.Collections.Generic;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Networks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Pipes;

/// <summary>
/// Concrete <see cref="BlockNetwork"/> for the pipe system: owns a single-medium
/// <see cref="PipeNetworkState"/> and implements production/consumption, pressure, merge/split
/// and tick logic.
/// </summary>
public class PipeNetwork : BlockNetwork {
  public override string NetworkType => "pipe";

  // Optional gas-vent strategy from the factory; the fallback for nodes whose block supplies none.
  private readonly IPipeVentStrategy? _vent;

  // Strategies node blocks created (IPipeVentSource), one per block for this network's lifetime; a
  // null entry falls back to _vent.
  private readonly Dictionary<Block, IPipeVentStrategy?> _nodeVents = new();

  // Every distinct strategy this network has used, _vent first; each vents once per tick.
  private readonly List<IPipeVentStrategy> _ventStrategies = new();

  // Medium policy (compatibility and priority), injected like the vent strategy.
  private readonly IMediumTaxonomy _taxonomy;

  public PipeNetwork(
    BlockNetworkModSystem system,
    IPipeVentStrategy? vent = null,
    IMediumTaxonomy? taxonomy = null
  )
    : base(system) {
    _vent = vent;
    if (vent != null)
      _ventStrategies.Add(vent);
    _taxonomy = taxonomy ?? ExLiquids.Taxonomy;
  }

  /// <summary>Live pipe state, or <c>null</c> when empty.</summary>
  public new PipeNetworkState? State {
    get => base.State as PipeNetworkState;
    private set => base.State = value;
  }

  public override void RestoreState(object? state) {
    State = state as PipeNetworkState;
    if (State != null)
      State.SettledPressure = State.Pressure;
  }

  /// <summary>Litres of gas producers offered this run since it was created: each
  /// <see cref="TryProduceGas"/> call adds its volume, bounded by the run's throughput, when its ceiling
  /// after the burst and leak clamps stands over 1 atm, whether or not the pool had headroom for it. Two
  /// reads differ by what the producers blew between them, whatever the order of the ticks; a new network
  /// starts at 0, and a leaking run gains nothing.</summary>
  /// <remarks>A blast main holds a few litres over the atmosphere against hundreds a second of blast, so
  /// its pool cannot carry the flow; a consumer takes its air from these offers and writes the run's
  /// operating point with <see cref="SettleThroughflow"/>.</remarks>
  public double OfferedTotalLitres { get; private set; }

  /// <summary>The lowest ceiling, absolute atm, of the gas offers made this network second and the one
  /// before; 0 when no producer offered in either.</summary>
  public float OfferCeiling =>
    _offerCeilingNow <= 0f ? _offerCeilingLast
    : _offerCeilingLast <= 0f ? _offerCeilingNow
    : Math.Min(_offerCeilingNow, _offerCeilingLast);

  // Lowest offer ceiling (atm) since the last network tick, and the one the tick before it rolled.
  private float _offerCeilingNow;
  private float _offerCeilingLast;

  // Per-second throughput accumulators (litres), folded into State.FlowRate each tick.
  private float _producedAccum;
  private float _consumedAccum;

  // Litres a producer offered beyond the 1 atm a leaking run holds, blown out of its open ends.
  private float _ventedThroughAccum;

  // Displayed flow rate is smoothed (EMA); a drained run clears to empty only once idle for
  // EmptyClearDelaySeconds.
  private float _smoothedFlow;
  private float _secondsSinceFlow;
  private const float FlowSmoothingAlpha = 0.3f;
  private const float EmptyClearDelaySeconds = 3f;

  // A leaking gas run no producer fed this tick under this pressure (atm abs) is at ambient and
  // empties, so its HUD and particles stop.
  private const float GasLeakFloorAtm = 1.005f;

  // In-game day stamp for evaporation; -1 until the first tick, unloaded time is uncharged.
  private double _lastEvapDays = -1;

  // Seconds the run has sat at/above its weakest pipe's burst pressure; at
  // PipeOverpressureSeconds a pipe bursts. Transient (a reload resets the grace).
  private float _overpressureSeconds;

  #region State inheritance

  public override void InheritStateFrom(BlockNetwork source) {
    if (source is not PipeNetwork other)
      return;
    State = other.State;
  }

  #endregion

  #region Gas pool

  /// <summary>
  /// Injects up to <paramref name="volume"/> L of gas, allowing overflow up to
  /// <paramref name="maxOutputPressure"/> x MaxVolume.
  /// </summary>
  /// <returns><c>true</c> if gas was accepted or the type or temperature changed.</returns>
  public bool TryProduceGas(
    float volume,
    float temperature,
    string gasType,
    IBlockAccessor blockAccessor,
    float maxOutputPressure = 1f,
    bool bypassLeakCap = false
  ) {
    State ??= new PipeNetworkState();
    // One medium per network; Volume > 0 guard lets a new medium claim pipes during the
    // empty-clear delay.
    if (State.Volume > 0f && !_taxonomy.Compatible(State.MediumType, gasType))
      return false;
    State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;

    // Choke is clamped by burst rating and, unless bypassLeakCap, the 1-atm leak cap.
    float ceilingPressure = Math.Min(
      maxOutputPressure,
      MinBurstPressure(blockAccessor)
    );
    if (State.IsLeaking && !bypassLeakCap)
      ceilingPressure = Math.Min(ceilingPressure, 1f);

    float ceiling = ceilingPressure * State.MaxVolume;
    float callLimit = PerCallLimit(blockAccessor, gasType);
    if (volume > 0f && ceilingPressure > 1f) {
      OfferedTotalLitres += Math.Min(volume, callLimit);
      _offerCeilingNow =
        _offerCeilingNow <= 0f
          ? ceilingPressure
          : Math.Min(_offerCeilingNow, ceilingPressure);
    }
    // Bounded by headroom (pressure ceiling) and throughput (weakest segment, PerCallLimit).
    float actualVolume = Math.Min(
      Math.Min(volume, ceiling - State.Volume),
      callLimit
    );

    if (
      State.IsLeaking
      && !bypassLeakCap
      && maxOutputPressure > 1f
      && volume > 0f
    )
      _ventedThroughAccum += Math.Max(
        0f,
        Math.Min(volume, callLimit) - Math.Max(0f, actualVolume)
      );

    if (actualVolume > 0 || State.Volume <= 0) {
      float totalVol = State.Volume + actualVolume;
      if (totalVol > 0) {
        State.Temperature =
          (State.Volume * State.Temperature + actualVolume * temperature)
          / totalVol;
      }

      if (State.Volume <= 0)
        State.MediumType = gasType;
      else if (actualVolume > 0)
        State.MediumType = _taxonomy.HigherPriority(State.MediumType, gasType);

      if (actualVolume > 0) {
        State.Volume += actualVolume;
        _producedAccum += actualVolume;
      }
      State.Pressure = PipeNetworkState.ComputeGasPressure(
        State.Volume,
        State.MaxVolume
      );
      BroadcastUpdate(blockAccessor);
      return true;
    }

    // Network is at its choke - only upgrade the gas type if needed.
    if (State.MediumType != gasType) {
      string upgraded = _taxonomy.HigherPriority(State.MediumType, gasType);
      if (upgraded != State.MediumType) {
        State.MediumType = upgraded;
        BroadcastUpdate(blockAccessor);
      }
    }

    return false;
  }

  /// <summary>Like <see cref="TryProduceGas"/> but returns the litres actually accepted.</summary>
  public float ProduceGasMeasured(
    float volume,
    float temperature,
    string gasType,
    IBlockAccessor blockAccessor,
    float maxOutputPressure = 1f,
    bool bypassLeakCap = false
  ) {
    float before = State?.Volume ?? 0f;
    TryProduceGas(
      volume,
      temperature,
      gasType,
      blockAccessor,
      maxOutputPressure,
      bypassLeakCap
    );
    return Math.Max(0f, (State?.Volume ?? 0f) - before);
  }

  /// <summary>Withdraws up to <paramref name="requestedVolume"/> litres of gas from the network.</summary>
  /// <returns>Litres actually consumed; 0 on a water run.</returns>
  public float TryConsumeGas(
    float requestedVolume,
    IBlockAccessor blockAccessor
  ) {
    if (State == null || State.IsLiquid)
      return 0f;

    // Bounded by pool volume and PerCallLimit.
    float available = Math.Min(
      Math.Min(requestedVolume, State.Volume),
      PerCallLimit(blockAccessor, State.MediumType)
    );
    if (available > 0) {
      State.Volume -= available;
      _consumedAccum += available;
      State.Pressure = PipeNetworkState.ComputeGasPressure(
        State.Volume,
        State.MaxVolume
      );
      BroadcastUpdate(blockAccessor);
    }
    return available;
  }

  /// <summary>Writes a gas run to a throughflow operating point: <paramref name="litres"/> passed through
  /// it to a consumer this tick, and its pool now reads <paramref name="pressure"/>. The litres count in
  /// the run's flow readout as consumed; the pool becomes <paramref name="pressure"/> x MaxVolume at its
  /// temperature and medium.</summary>
  /// <param name="litres">Litres the consumer took this tick from the offers (<see cref="OfferedTotalLitres"/>); negative counts as 0.</param>
  /// <param name="pressure">The run's pressure at the operating point, absolute atm; negative counts as 0.</param>
  /// <param name="blockAccessor">The world the run's pipes are in, for the broadcast.</param>
  /// <remarks>Does nothing on a water run or a run with no state.</remarks>
  public void SettleThroughflow(
    float litres,
    float pressure,
    IBlockAccessor blockAccessor
  ) {
    if (State == null || State.IsLiquid)
      return;
    State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
    _consumedAccum += Math.Max(0f, litres);
    State.Volume = Math.Max(0f, pressure) * State.MaxVolume;
    State.Pressure = PipeNetworkState.ComputeGasPressure(
      State.Volume,
      State.MaxVolume
    );
    BroadcastUpdate(blockAccessor);
  }

  #endregion

  #region Liquid pool

  /// <summary>Injects up to <paramref name="volume"/> litres of water and sets the liquid pressure.</summary>
  /// <returns><c>true</c> if any water was accepted.</returns>
  public bool TryProduceLiquid(
    float volume,
    float temperature,
    float setPressure,
    IBlockAccessor blockAccessor
  ) {
    State ??= new PipeNetworkState();
    // One medium per network; mirrors the TryProduceGas guard.
    if (State.Volume > 0f && !_taxonomy.Compatible(State.MediumType, "Water"))
      return false;
    State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
    // Pump's commanded pressure; applies once the line is brim-full, else pressure tracks the
    // fill ratio.
    State.FeedPressure = setPressure;

    // Headroom and throughput, the same pair the gas side takes.
    float actual = Math.Min(
      Math.Min(volume, State.MaxVolume - State.Volume),
      PerCallLimit(blockAccessor, "Water")
    );
    if (actual <= 0f) {
      // Brim-full: pressure still follows the feed pressure.
      State.Pressure = PipeNetworkState.ComputeLiquidPressure(
        State.Volume,
        State.MaxVolume,
        setPressure
      );
      return false;
    }

    float total = State.Volume + actual;
    if (total > 0)
      State.Temperature =
        (State.Volume * State.Temperature + actual * temperature) / total;

    State.MediumType = "Water";
    State.Volume = total;
    State.Pressure = PipeNetworkState.ComputeLiquidPressure(
      total,
      State.MaxVolume,
      setPressure
    );
    _producedAccum += actual;
    BroadcastUpdate(blockAccessor);
    return true;
  }

  /// <summary>Like <see cref="TryProduceLiquid"/> but returns the litres actually accepted.</summary>
  public float ProduceLiquidMeasured(
    float volume,
    float temperature,
    float setPressure,
    IBlockAccessor blockAccessor
  ) {
    float before = State?.Volume ?? 0f;
    TryProduceLiquid(volume, temperature, setPressure, blockAccessor);
    return Math.Max(0f, (State?.Volume ?? 0f) - before);
  }

  /// <summary>Withdraws up to <paramref name="requestedVolume"/> litres of water from the network.</summary>
  /// <returns>Litres actually consumed; 0 on a gas run.</returns>
  public float TryConsumeLiquid(
    float requestedVolume,
    IBlockAccessor blockAccessor
  ) {
    if (State == null || !State.IsLiquid)
      return 0f;

    float available = Math.Min(
      Math.Min(requestedVolume, State.Volume),
      PerCallLimit(blockAccessor, State.MediumType)
    );
    if (available > 0) {
      State.Volume -= available;
      _consumedAccum += available;
      // Below brim-full, pressure tracks the fill ratio.
      State.Pressure =
        State.Volume <= 0f
          ? 0f
          : PipeNetworkState.ComputeLiquidPressure(
            State.Volume,
            State.MaxVolume,
            State.FeedPressure
          );
      BroadcastUpdate(blockAccessor);
    }
    return available;
  }

  #endregion

  #region Merge / Split

  /// <summary>
  /// Volume ceiling for a merged or split pool: <see cref="PipeNetworkState.MaxVolume"/> for
  /// liquid, or burst pressure x MaxVolume for gas.
  /// </summary>
  private float PoolVolumeCeiling(
    bool liquid,
    float maxVolume,
    IBlockAccessor world
  ) => liquid ? maxVolume : ComputeMinBurstPressure(world) * maxVolume;

  public override void OnMerge(BlockNetwork other, IBlockAccessor world) {
    if (other is not PipeNetwork otherPipe)
      return;

    if (otherPipe.State == null) {
      if (State != null)
        State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
      return;
    }

    if (State == null) {
      State = otherPipe.State;
      State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
      State.Volume = Math.Min(
        State.Volume,
        PoolVolumeCeiling(State.IsLiquid, State.MaxVolume, world)
      );
      return;
    }

    State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;

    // Incompatible media cannot blend: the larger run wins and the smaller run's content is
    // discarded.
    if (!_taxonomy.Compatible(State.MediumType, otherPipe.State.MediumType)) {
      if (otherPipe.State.Volume > State.Volume)
        State = otherPipe.State;
      State.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
      State.Volume = Math.Min(
        State.Volume,
        PoolVolumeCeiling(State.IsLiquid, State.MaxVolume, world)
      );
      State.Pressure = State.IsLiquid
        ? PipeNetworkState.ComputeLiquidPressure(
          State.Volume,
          State.MaxVolume,
          State.FeedPressure
        )
        : PipeNetworkState.ComputeGasPressure(State.Volume, State.MaxVolume);
      State.SettledPressure = State.Pressure;
      return;
    }

    // Same medium: blend temperature volume-weighted and combine the volumes.
    float total = State.Volume + otherPipe.State.Volume;
    if (total > 0) {
      State.Temperature =
        (
          State.Volume * State.Temperature
          + otherPipe.State.Volume * otherPipe.State.Temperature
        ) / total;
    }

    // Gas runs resolve the dominant type by priority; water keeps its medium.
    if (!State.IsLiquid) {
      if (State.Volume <= 0)
        State.MediumType = otherPipe.State.MediumType;
      else if (otherPipe.State.Volume > 0)
        State.MediumType = _taxonomy.HigherPriority(
          State.MediumType,
          otherPipe.State.MediumType
        );
    }

    State.Volume = Math.Min(
      total,
      PoolVolumeCeiling(State.IsLiquid, State.MaxVolume, world)
    );
    if (State.IsLiquid) {
      // Feed pressure takes the stronger pump; run pressure follows the combined fill.
      State.FeedPressure = Math.Max(
        State.FeedPressure,
        otherPipe.State.FeedPressure
      );
      State.Pressure = PipeNetworkState.ComputeLiquidPressure(
        State.Volume,
        State.MaxVolume,
        State.FeedPressure
      );
    } else
      State.Pressure = PipeNetworkState.ComputeGasPressure(
        State.Volume,
        State.MaxVolume
      );
    State.SettledPressure = State.Pressure;
  }

  public override void OnSplitFragment(
    BlockNetwork original,
    IBlockAccessor world
  ) {
    if (original is not PipeNetwork origPipe || origPipe.State == null) {
      State = null;
      return;
    }

    int origCount = Math.Max(
      1,
      origPipe.State.MaxVolume > 0f
        ? (int)
          MathF.Round(origPipe.State.MaxVolume / IndustryValues.LitresPerPipe)
        : original.Nodes.Count
    );
    float maxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
    bool liquid = origPipe.State.IsLiquid;
    // Fragment volume is proportional to node share, capped at the burst ceiling for gas.
    float frag = Math.Min(
      origPipe.State.Volume / origCount * Nodes.Count,
      PoolVolumeCeiling(liquid, maxVolume, world)
    );

    if (frag <= 0f) {
      State = null;
      return;
    }
    State = new PipeNetworkState {
      MaxVolume = maxVolume,
      Volume = frag,
      Temperature = origPipe.State.Temperature,
      MediumType = origPipe.State.MediumType,
      FeedPressure = origPipe.State.FeedPressure,
      Pressure = liquid
        ? PipeNetworkState.ComputeLiquidPressure(
          frag,
          maxVolume,
          origPipe.State.FeedPressure
        )
        : PipeNetworkState.ComputeGasPressure(frag, maxVolume),
    };
    State.SettledPressure = State.Pressure;
  }

  #endregion

  #region Tick

  public override void OnTick(
    IBlockAccessor blockAccessor,
    float dt,
    BlockNetworkModSystem manager
  ) {
    // Folds produce/consume peaks into instant flow and drops the per-tick topology caches; runs
    // ahead of the empty-State bail.
    float ventedThrough = _ventedThroughAccum;
    _consumedAccum += ventedThrough;
    float instantFlow = Math.Max(_producedAccum, _consumedAccum);
    bool fed = _producedAccum > 0f || ventedThrough > 0f;
    _producedAccum = 0f;
    _consumedAccum = 0f;
    _ventedThroughAccum = 0f;
    _minBurstCache = null;
    _minThroughputCache.Clear();
    _offerCeilingLast = _offerCeilingNow;
    _offerCeilingNow = 0f;

    if (State == null)
      return;

    SmoothFlow(instantFlow, dt);

    // ClearIfEmptyAndIdle is the only pass that clears State; every other pass mutates this
    // instance.
    PipeNetworkState state = State;
    var pass = new TickPass {
      Liquid = state.IsLiquid,
      VentedThrough = ventedThrough,
      Fed = fed,
    };

    RecomputePressureAndFlow(state, pass);
    ComputeLeakFractions(state, pass);
    ClassifyOpenings(blockAccessor, manager, state, pass);
    ApplyVentDraw(manager, state, pass);
    ApplyLeakLoss(dt, state, pass);
    ApplyEvaporation(manager, state, pass);
    RepressureAfterVentLeak(state, pass);
    ApplyPassiveCooling(state, pass, dt);
    ClearIfEmptyAndIdle(state, pass);
    if (State != null)
      State.SettledPressure = state.IsLiquid
        ? PipeNetworkState.ComputeLiquidPressure(
          state.Volume,
          state.MaxVolume,
          state.FeedPressure
        )
        : PipeNetworkState.ComputeGasPressure(state.Volume, state.MaxVolume);

    if (pass.Changed)
      BroadcastUpdate(blockAccessor);

    TickOverpressureAndBurst(blockAccessor, manager, dt);
  }

  /// <summary>Smooths the displayed throughput (EMA) and tracks how long the run has been idle.</summary>
  private void SmoothFlow(float instantFlow, float dt) {
    _smoothedFlow += (instantFlow - _smoothedFlow) * FlowSmoothingAlpha;
    if (_smoothedFlow < 0.01f)
      _smoothedFlow = 0f;
    if (instantFlow > 0.01f)
      _secondsSinceFlow = 0f;
    else
      _secondsSinceFlow += dt;
  }

  /// <summary>Refreshes the broadcast max-volume, pressure and (smoothed) flow rate from the node set.</summary>
  private void RecomputePressureAndFlow(PipeNetworkState state, TickPass pass) {
    state.MaxVolume = Nodes.Count * IndustryValues.LitresPerPipe;
    // Gas pressure is the volume ratio; liquid pressure is the fill ratio until brim-full, then
    // the feed pressure.
    float newPressure = pass.Liquid
      ? PipeNetworkState.ComputeLiquidPressure(
        state.Volume,
        state.MaxVolume,
        state.FeedPressure
      )
      : PipeNetworkState.ComputeGasPressure(state.Volume, state.MaxVolume);
    if (Math.Abs(state.Pressure - newPressure) > 0.02f) {
      state.Pressure = newPressure;
      pass.Changed = true;
    }

    if (Math.Abs(state.FlowRate - _smoothedFlow) > 0.01f) {
      state.FlowRate = _smoothedFlow;
      pass.Changed = true;
    }
  }

  /// <summary>Particle density for leaks this tick, scaled by total leak rate: gas 1-8 L/s, water
  /// 1-5 L/s.</summary>
  private void ComputeLeakFractions(PipeNetworkState state, TickPass pass) {
    float gasLeakRate = Math.Min(
      Math.Max(0f, state.Volume - state.MaxVolume),
      IndustryValues.GasLeakRate
    );
    pass.GasLeakFrac = Math.Clamp(
      (gasLeakRate - 1f) / (IndustryValues.GasLeakRate - 1f),
      0f,
      4f
    );
    pass.WaterLeakFrac = Math.Clamp((state.Volume - 1f) / 4f, 0f, 1f);
  }

  /// <summary>
  /// Single pass over the nodes: classifies each open connector as vent or leak, counts
  /// consumers, and fires each leaking node's hooks.
  /// </summary>
  private void ClassifyOpenings(
    IBlockAccessor blockAccessor,
    BlockNetworkModSystem manager,
    PipeNetworkState state,
    TickPass pass
  ) {
    foreach (var pos in Nodes) {
      var be = blockAccessor.GetBlockEntity(pos);
      if (be is IPipeNode)
        pass.Consumers++;

      if (blockAccessor.GetBlock(pos) is not BlockNetworkNode node)
        continue;

      BlockFacing[] openFaces = manager.GetOpenConnectorFaces(
        blockAccessor,
        pos,
        node
      );
      if (openFaces.Length == 0)
        continue;

      IPipeVentStrategy? vent = VentFor(node);
      int airOpen = 0;
      for (int i = 0; i < openFaces.Length; i++) {
        BlockFacing face = openFaces[i];
        BlockPos nPos = pos.AddCopy(face);
        Block neighbour = blockAccessor.GetBlock(nPos);
        // Vent classification comes from the node's strategy; a vent face does not count as a
        // leak.
        if (
          vent != null
          && vent.TryClassifyVent(
            blockAccessor,
            node,
            pos,
            face,
            neighbour,
            out BlockPos ventPos
          )
        ) {
          pass.AddVent(vent, ventPos);
          continue;
        }
        if (neighbour.FirstCodePart() == "air")
          openFaces[airOpen++] = face;
      }
      if (airOpen == 0)
        continue;

      pass.TotalLeaks += airOpen;

      BlockFacing[] leakFaces =
        airOpen == openFaces.Length ? openFaces : openFaces[..airOpen];
      if (be is INetworkNode nodeEntity && state.Volume > 0) {
        // OnLeak sprays particles on a pipe (default no-op elsewhere); nodes also get the
        // open-connectors hook.
        nodeEntity.OnLeak(
          leakFaces,
          pass.Liquid,
          pass.Liquid ? pass.WaterLeakFrac : pass.GasLeakFrac
        );
        nodeEntity.OnOpenConnectorsChanged(leakFaces);
      }
    }

    if (state.OpeningsCount != pass.TotalLeaks) {
      state.OpeningsCount = pass.TotalLeaks;
      pass.Changed = true;
    }
  }

  /// <summary>
  /// Whether the run has draught: a vent its strategy classifies on an open face (a chimney), or a
  /// node whose block entity draws it up a stack (<see cref="IPipeDraught"/>). Open ends to air
  /// give none. Walks every node; <c>false</c> without the network system.
  /// </summary>
  public bool HasDraught(IBlockAccessor blockAccessor) {
    if (NetworkSystem is not BlockNetworkModSystem manager)
      return false;
    foreach (BlockPos pos in Nodes) {
      if (
        blockAccessor.GetBlockEntity(pos) is IPipeDraught { GivesDraught: true }
      )
        return true;
      if (
        blockAccessor.GetBlock(pos) is not BlockNetworkNode node
        || VentFor(node) is not IPipeVentStrategy vent
      )
        continue;
      foreach (
        BlockFacing face in manager.GetOpenConnectorFaces(
          blockAccessor,
          pos,
          node
        )
      ) {
        Block neighbour = blockAccessor.GetBlock(pos.AddCopy(face));
        if (
          vent.TryClassifyVent(blockAccessor, node, pos, face, neighbour, out _)
        )
          return true;
      }
    }
    return false;
  }

  /// <summary>The strategy that classifies <paramref name="node"/>'s faces: the one its block
  /// supplies, else the factory's; <c>null</c> when neither exists.</summary>
  /// <remarks>The first call for an <see cref="IPipeVentSource"/> block creates that block's
  /// strategy and adds it to the network's per-block strategies and to the strategies it vents with
  /// each tick, as the tick's own classification does; later calls return the same one.</remarks>
  /// <param name="node">The node block whose strategy is wanted.</param>
  public IPipeVentStrategy? VentFor(BlockNetworkNode node) {
    if (node is not IPipeVentSource source)
      return _vent;
    if (!_nodeVents.TryGetValue(node, out IPipeVentStrategy? vent)) {
      vent = source.CreateVentStrategy();
      _nodeVents[node] = vent;
      if (vent != null && !_ventStrategies.Contains(vent))
        _ventStrategies.Add(vent);
    }
    return vent ?? _vent;
  }

  /// <summary>Vent draw (gas only): every strategy this network has used vents the faces it
  /// classified this tick, an empty set included; a network with none vents nothing.</summary>
  private void ApplyVentDraw(
    BlockNetworkModSystem manager,
    PipeNetworkState state,
    TickPass pass
  ) {
    float vented = 0f;
    foreach (IPipeVentStrategy strategy in _ventStrategies)
      vented += strategy.Vent(
        pass.VentsOf(strategy),
        state,
        pass.Liquid,
        manager
      );
    if (vented > 0f) {
      _consumedAccum += vented;
      pass.Changed = true;
    }
  }

  /// <summary>Leak loss through every open end: a gas run loses
  /// <see cref="IndustryValues.GasLeakRate"/> per end at 1 atm, in proportion to its pressure; a water
  /// run drains <see cref="IndustryValues.LiquidLeakRate"/> per end. Both are per second of
  /// <paramref name="dt"/>.</summary>
  private void ApplyLeakLoss(float dt, PipeNetworkState state, TickPass pass) {
    if (pass.TotalLeaks > 0 && state.Volume > 0f) {
      if (pass.Liquid) {
        float lost = Math.Min(
          state.Volume,
          IndustryValues.LiquidLeakRate * pass.TotalLeaks * dt
        );
        state.Volume -= lost;
        if (state.Volume <= 0f)
          state.Pressure = 0f;
      } else {
        float pressure = PipeNetworkState.ComputeGasPressure(
          state.Volume,
          state.MaxVolume
        );
        float lost = Math.Min(
          state.Volume,
          Math.Max(
            0f,
            IndustryValues.GasLeakRate * pass.TotalLeaks * pressure * dt
              - pass.VentedThrough
          )
        );
        state.Volume -= lost;
        if (
          !pass.Fed
          && PipeNetworkState.ComputeGasPressure(state.Volume, state.MaxVolume)
            < GasLeakFloorAtm
        ) {
          state.Volume = 0f;
          state.Pressure = 0f;
        }
        float ambient = IndustryValues.PipeAmbientTemperature;
        if (state.Temperature > ambient)
          state.Temperature = Math.Max(ambient, state.Temperature - 5.0f);
      }
      pass.Changed = true;
    }
  }

  /// <summary>Natural evaporation of a water run, measured off the calendar; unloaded time is
  /// uncharged.</summary>
  private void ApplyEvaporation(
    BlockNetworkModSystem manager,
    PipeNetworkState state,
    TickPass pass
  ) {
    double nowDays = manager.ServerWorld is { Calendar: not null } world
      ? GameTime.NowHours(world) / 24.0
      : -1;
    if (nowDays >= 0) {
      if (pass.Liquid && _lastEvapDays >= 0 && state.Volume > 0f) {
        float evap = (float)(
          IndustryValues.EvaporationLitresPerDay * (nowDays - _lastEvapDays)
        );
        if (evap > 0f) {
          state.Volume = Math.Max(0f, state.Volume - evap);
          if (state.Volume <= 0f)
            state.Pressure = 0f;
          pass.Changed = true;
        }
      }
      _lastEvapDays = nowDays;
    }
  }

  /// <summary>Recomputes gas pressure once venting and leaking are applied.</summary>
  private void RepressureAfterVentLeak(PipeNetworkState state, TickPass pass) {
    if (!pass.Liquid && (pass.VentCount > 0 || pass.TotalLeaks > 0))
      state.Pressure = PipeNetworkState.ComputeGasPressure(
        state.Volume,
        state.MaxVolume
      );
  }

  /// <summary>Passive cooling: a gas run always sheds heat toward ambient, regardless of
  /// <c>pass.Consumers</c>.</summary>
  private void ApplyPassiveCooling(
    PipeNetworkState state,
    TickPass pass,
    float dt
  ) {
    float ambient = IndustryValues.PipeAmbientTemperature;
    if (pass.Liquid || state.Volume <= 0 || state.Temperature <= ambient)
      return;

    state.Temperature = Math.Max(
      ambient,
      state.Temperature - IndustryValues.PipeGasCoolPerSecond * dt
    );
    pass.Changed = true;
  }

  /// <summary>Clears the state once the run has been drained and idle for
  /// <see cref="EmptyClearDelaySeconds"/>.</summary>
  private void ClearIfEmptyAndIdle(PipeNetworkState state, TickPass pass) {
    if (state.Volume <= 0 && _secondsSinceFlow >= EmptyClearDelaySeconds) {
      State = null;
      _smoothedFlow = 0f;
      pass.Changed = true;
    }
  }

  /// <summary>
  /// Over-pressure timer and burst: holding at burst pressure for PipeOverpressureSeconds bursts
  /// a pipe; relief resets the grace. Runs last in the tick.
  /// </summary>
  private void TickOverpressureAndBurst(
    IBlockAccessor blockAccessor,
    BlockNetworkModSystem manager,
    float dt
  ) {
    bool pressureFailure = false;
    if (State != null) {
      float minBurst = MinBurstPressure(blockAccessor);
      bool overPressure =
        !State.IsLiquid
        && State.Volume > 0f
        && minBurst < float.MaxValue
        && State.Pressure >= minBurst - 0.001f;

      if (overPressure) {
        _overpressureSeconds += dt;
        if (_overpressureSeconds >= IndustryValues.PipeOverpressureSeconds) {
          pressureFailure = true;
          _overpressureSeconds = 0f;
        }
      } else if (_overpressureSeconds > 0f)
        _overpressureSeconds = 0f;
    }

    // Each burst removes a node (fracturing the run) and drops the pipe's materials.
    if (State != null && pressureFailure) {
      foreach (var pos in CollectBursts(blockAccessor))
        ExecuteBurst(pos, blockAccessor, manager);
    }
  }

  /// <summary>Per-tick working set threaded through the <see cref="OnTick"/> passes.</summary>
  private sealed class TickPass {
    public bool Changed;
    public bool Liquid;
    public int Consumers;
    public int TotalLeaks;
    public int VentCount;
    public float VentedThrough;
    public bool Fed;
    public float GasLeakFrac;
    public float WaterLeakFrac;

    // Vent positions per classifying strategy.
    private readonly Dictionary<IPipeVentStrategy, List<BlockPos>> _vents =
      new();

    public void AddVent(IPipeVentStrategy strategy, BlockPos ventPos) {
      if (!_vents.TryGetValue(strategy, out List<BlockPos>? vents))
        _vents[strategy] = vents = new();
      vents.Add(ventPos);
      VentCount++;
    }

    public IReadOnlyList<BlockPos> VentsOf(IPipeVentStrategy strategy) =>
      _vents.TryGetValue(strategy, out List<BlockPos>? vents)
        ? vents
        : Array.Empty<BlockPos>();
  }

  // Cached; changes only with the node set, invalidated by OnTopologyChanged and once per tick
  // in OnTick.
  private float? _minBurstCache;

  // Same lifetime and invalidation as the burst cache above; keyed by medium, "" for none.
  private readonly Dictionary<string, float> _minThroughputCache = new();

  /// <summary>Drops topology-derived caches when the manager changes the node set.</summary>
  public override void OnTopologyChanged() {
    _minBurstCache = null;
    _minThroughputCache.Clear();
  }

  /// <summary>The smallest throughput (L/s) across the run for <paramref name="medium"/>, the
  /// weakest-link rule. <see cref="float.MaxValue"/> when the run holds no throughput-limited blocks.</summary>
  private float MinThroughput(IBlockAccessor world, string? medium) {
    string key = medium ?? "";
    if (!_minThroughputCache.TryGetValue(key, out float min))
      _minThroughputCache[key] = min = ComputeMinThroughput(world, medium);
    return min;
  }

  private float ComputeMinThroughput(IBlockAccessor world, string? medium) {
    float min = float.MaxValue;
    foreach (var pos in Nodes)
      if (world.GetBlock(pos) is IThroughputLimitedPipe p)
        min = Math.Min(min, p.ThroughputFor(medium));
    return min;
  }

  /// <summary>The most one call may move of <paramref name="medium"/>, bounded by the run's weakest
  /// segment; stateless, litres per second at the fixed 1000 ms tick.</summary>
  private float PerCallLimit(IBlockAccessor world, string? medium) =>
    MinThroughput(world, medium);

  /// <summary>The weakest pipe's burst pressure (atm) across the run, capping how far the gas
  /// pool can be pressurised. <see cref="float.MaxValue"/> when the run holds no pipes.</summary>
  private float MinBurstPressure(IBlockAccessor world) =>
    _minBurstCache ??= ComputeMinBurstPressure(world);

  private float ComputeMinBurstPressure(IBlockAccessor world) {
    float minBurst = float.MaxValue;
    foreach (var pos in Nodes)
      if (world.GetBlock(pos) is IBurstablePipe p && p.CanBurst)
        minBurst = Math.Min(minBurst, p.BurstPressure);
    return minBurst;
  }

  // Fallback RNG, used only when no server world is available.
  private readonly Random _rand = new();

  /// <summary>Picks one random pipe past its over-pressure grace to fail this tick.</summary>
  private List<BlockPos> CollectBursts(IBlockAccessor world) {
    var result = new List<BlockPos>();
    if (State == null)
      return result;

    var pressureCandidates = new List<BlockPos>();

    foreach (var pos in Nodes) {
      if (world.GetBlock(pos) is not IBurstablePipe pipe || !pipe.CanBurst)
        continue;

      if (State.Pressure >= pipe.BurstPressure - 0.001f)
        pressureCandidates.Add(pos);
    }

    if (pressureCandidates.Count > 0) {
      Random rand = NetworkSystem?.ServerWorld?.Rand ?? _rand;
      result.Add(pressureCandidates[rand.Next(pressureCandidates.Count)]);
    }

    return result;
  }

  /// <summary>Breaks a failed pipe: drops its materials, removes it from the graph, and sets the
  /// cell to air.</summary>
  private static void ExecuteBurst(
    BlockPos pos,
    IBlockAccessor world,
    BlockNetworkModSystem manager
  ) {
    Block block = world.GetBlock(pos);
    if (block.BlockId == 0)
      return;

    var sworld = manager.ServerWorld;
    if (sworld != null) {
      ItemStack[]? drops = block.GetDrops(sworld, pos, null);
      if (drops != null) {
        foreach (var ds in drops)
          sworld.SpawnItemEntity(ds, pos.ToVec3d().Add(0.5, 0.5, 0.5));
      }

      // Server-spawned; effects broadcast to nearby clients.
      ExParticles.SteamPlume(sworld, pos, 18);
      ExSounds.PlayLocal(sworld, pos, ExSounds.SmallExplosion, 0.4f, 24f);
    }

    manager.RemoveNode(world, pos);
    world.SetBlock(0, pos);
  }

  #endregion
}
