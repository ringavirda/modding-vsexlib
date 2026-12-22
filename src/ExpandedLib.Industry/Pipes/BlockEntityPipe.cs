using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Pipes;

/// <summary>
/// Block entity for all pipe blocks. Implements <see cref="IPipeNode"/> by delegating to the
/// owning <see cref="PipeNetwork"/> - the BE holds no network state and never broadcasts directly.
/// </summary>
[BlockEntityRegister]
public class BlockEntityPipe : BlockEntityNetworkNode, IPipeNode {
  /// <summary>The network type this cell joins. A subclass answering a type other than "pipe" leaves
  /// its cell out of every lumped run.</summary>
  public override string NetworkType {
    get => "pipe";
    set { }
  }

  /// <summary>Gas temperature ( deg C) of this pipe's network, cached from the last broadcast; every pipe
  /// in a run reports the same value.</summary>
  public float Temperature { get; protected set; }

  /// <summary>Current medium of this pipe's network ("Air"/"Steam"/"Exhaust"/"Water", or
  /// "" when empty), cached from the last network broadcast.</summary>
  public string Medium { get; protected set; } = "";

  /// <summary>Whether this pipe's network currently carries water and not a gas.</summary>
  public bool IsLiquid => ExLiquids.Taxonomy.IsLiquid(Medium);

  /// <summary>Absolute pressure (atm, 1 = ambient) of this pipe's network, cached from the last broadcast - the volume
  /// ratio for a gas, or the pump-set pressure for a water line.</summary>
  public float Pressure { get; protected set; }

  /// <summary>Client-synced gas volume (L) in this pipe's network.</summary>
  public float Volume => _clientVolume;

  /// <summary>Client-synced maximum volume (L) of this pipe's network at its current node count.</summary>
  public float MaxVolume => _clientMaxVolume;

  // Client-side display data populated from network broadcasts.
  protected float _clientVolume;
  protected float _clientMaxVolume;
  protected int _openingsCount;
  protected float _clientFlowRate;

  // Throttle-check fields - skip MarkDirty when nothing meaningful changed.
  private float _lastSyncVol = -1;
  private float _lastSyncTemp = -1;
  private string _lastSyncMedium = "";
  private float _lastSyncFlow = -1;
  private float _lastSyncPressure = -1;

  #region IPipeNode

  /// <inheritdoc/>
  public virtual bool TryProduce(
    float volume,
    float temperature,
    string gasType = "Air",
    float maxOutputPressure = 1.0f,
    bool bypassLeakCap = false
  ) {
    if (NetworkSystem?.GetNetworkAt(Pos) is not PipeNetwork gasNet)
      return false;
    return gasNet.TryProduceGas(
      volume,
      temperature,
      gasType,
      Api.World.BlockAccessor,
      maxOutputPressure: maxOutputPressure,
      bypassLeakCap: bypassLeakCap
    );
  }

  /// <inheritdoc/>
  public virtual float TryConsume(float requestedVolume) =>
    NetworkSystem?.GetNetworkAt(Pos) is not PipeNetwork pipeNet
      ? 0f
      : pipeNet.TryConsumeGas(requestedVolume, Api.World.BlockAccessor);

  #endregion

  #region Ambient sound

  private const double AmbientChance = 0.08;
  private long _ambientTickId;
  private long _ambientSoundMs;
  private ExSoundLoop? _drawLoop;
  private BlockPos? _chimneyPos;
  private long _drawLoopTickId;

  public override void Initialize(ICoreAPI api) {
    base.Initialize(api);
    // Client ambience for pressurised gas (lava-like bubble) or water (creek-like trickle).
    if (api.Side != EnumAppSide.Client)
      return;
    _ambientTickId = RegisterGameTickListener(OnAmbientTick, 1000);
    if (Block is IChimneyVentable) {
      _drawLoop = new ExSoundLoop(ExSounds.Fire, 0.3f, 20f);
      _chimneyPos = Pos.UpCopy();
      _drawLoopTickId = RegisterGameTickListener(OnDrawLoopTick, 250);
    }
  }

  /// <summary>Whether a vented piece is drawing its run up a chimney: it is
  /// <see cref="IChimneyVentable"/>, open on top under a chimney, carries a gas, and the run's
  /// synced flow is above zero.</summary>
  internal static bool DrawsUpChimney(
    bool ventable,
    bool topConnector,
    Block? above,
    bool liquid,
    float flowRate
  ) =>
    ventable
    && topConnector
    && ChimneyVent.IsChimney(above)
    && !liquid
    && flowRate > 0f;

  private void OnDrawLoopTick(float dt) =>
    _drawLoop?.Update(
      Api,
      _chimneyPos!,
      DrawsUpChimney(
        true,
        HasConnectorAt(BlockFacing.UP),
        Api.World.BlockAccessor.GetBlock(_chimneyPos!),
        IsLiquid,
        _clientFlowRate
      )
    );

  private void DisposeDrawLoop() {
    if (_drawLoopTickId != 0) {
      UnregisterGameTickListener(_drawLoopTickId);
      _drawLoopTickId = 0;
    }
    _drawLoop?.Dispose();
  }

  /// <summary>Whether a run plays the lava-like bubble: a gas other than air above 1 atm.</summary>
  internal static bool BubblesUnderPressure(
    bool liquid,
    float pressure,
    string medium
  ) =>
    !liquid
    && pressure > 1f
    && !string.Equals(medium, "Air", StringComparison.OrdinalIgnoreCase);

  /// <summary>Sparse per-pipe ambience: each pipe has a small chance to play each second at short
  /// range, and never while its previous clip is still playing.</summary>
  private void OnAmbientTick(float dt) {
    var world = Api.World;
    if (world.Rand.NextDouble() >= AmbientChance)
      return;
    if (BubblesUnderPressure(IsLiquid, Pressure, Medium))
      ExSounds.PlayLoop(
        world,
        Pos,
        ExSounds.Lava,
        ref _ambientSoundMs,
        ExSounds.ClipLengthMs(ExSounds.Lava),
        0.25f,
        7f
      );
    if (IsLiquid && (_clientVolume > 0.01f || _clientFlowRate > 0.01f))
      ExSounds.PlayLoop(
        world,
        Pos,
        ExSounds.Creek,
        ref _ambientSoundMs,
        ExSounds.ClipLengthMs(ExSounds.Creek),
        0.25f,
        7f
      );
  }

  public override void OnBlockRemoved() {
    if (_ambientTickId != 0)
      UnregisterGameTickListener(_ambientTickId);
    DisposeDrawLoop();
    base.OnBlockRemoved();
  }

  public override void OnBlockUnloaded() {
    if (_ambientTickId != 0)
      UnregisterGameTickListener(_ambientTickId);
    DisposeDrawLoop();
    base.OnBlockUnloaded();
  }

  #endregion

  #region Leak particles

  /// <summary>Emits a gas wisp from each open-ended connector while the pool bleeds;
  /// <paramref name="intensity"/> (0..1) scales density with the leak rate.</summary>
  public void SpawnGasLeak(BlockFacing[] openFaces, float intensity) {
    if (openFaces.Length == 0)
      return;

    foreach (var face in openFaces)
      ExParticles.GasLeak(Api.World, Pos, face, intensity);

    // Sound for pressurised gas escaping an open pipe end.
    ExSounds.PlayAt(Api.World, Pos, ExSounds.Swoosh, range: 24f, volume: 0.6f);
  }

  /// <summary>Sprays water out of each open-ended connector while the pool leaks (density scaled by
  /// <paramref name="intensity"/> 0..1).</summary>
  public void SpawnLiquidLeak(BlockFacing[] openFaces, float intensity = 1f) {
    if (openFaces.Length == 0)
      return;

    foreach (var face in openFaces)
      ExParticles.WaterJet(Api.World, Pos, face, intensity);

    ExSounds.SplashSound(Api.World, Pos);
  }

  /// <summary>Routes leak feedback to the liquid or gas effect for the medium in the network.</summary>
  public override void OnLeak(
    BlockFacing[] leakingFaces,
    bool isLiquid,
    float intensity
  ) {
    if (isLiquid)
      SpawnLiquidLeak(leakingFaces, intensity);
    else
      SpawnGasLeak(leakingFaces, intensity);
  }

  #endregion

  #region Network updates

  public override void OnNetworkUpdate(object? state) {
    base.OnNetworkUpdate(state);

    float newTemp = IndustryValues.PipeAmbientTemperature;
    float newVol = 0;
    string newMedium = "";
    int newOpenings = 0;
    float newFlow = 0;
    float newPressure = 0;
    float newMaxVol = 0;

    if (state is PipeNetworkState netState) {
      newTemp = netState.Temperature;
      newVol = netState.Volume;
      newMedium = netState.MediumType;
      newOpenings = netState.OpeningsCount;
      newFlow = netState.FlowRate;
      newPressure = netState.Pressure;
      newMaxVol = netState.MaxVolume;
    }

    Temperature = newTemp;
    Medium = newMedium;
    Pressure = newPressure;

    if (
      Math.Abs(_lastSyncVol - newVol) > 0.1f
      || (_lastSyncVol > 0f) != (newVol > 0f)
      || Math.Abs(_lastSyncTemp - newTemp) > 1f
      || _lastSyncMedium != newMedium
      || _openingsCount != newOpenings
      || Math.Abs(_lastSyncFlow - newFlow) > 0.05f
      || Math.Abs(_lastSyncPressure - newPressure) > 0.02f
    ) {
      _clientVolume = newVol;
      _clientMaxVolume = newMaxVol;
      _openingsCount = newOpenings;
      _clientFlowRate = newFlow;
      _lastSyncVol = newVol;
      _lastSyncTemp = newTemp;
      _lastSyncMedium = newMedium;
      _lastSyncFlow = newFlow;
      _lastSyncPressure = newPressure;
      MarkDirty();
    }
  }

  #endregion

  #region Persistence hooks

  protected override bool IsNetworkStateMeaningful(object? state) =>
    state is PipeNetworkState s && (s.Volume > 0f || s.FlowRate > 0f);

  protected override object? DeserializeNetworkState(ITreeAttribute tree) {
    float vol = tree.GetFloat("vol");
    if (vol <= 0f)
      return null;
    return new PipeNetworkState {
      Volume = vol,
      MaxVolume = tree.GetFloat("max"),
      Temperature = tree.GetFloat("temp", 20f),
      MediumType = tree.GetString("medium", ""),
      OpeningsCount = tree.GetInt("openings"),
      FlowRate = tree.GetFloat("flow"),
      Pressure = tree.GetFloat("pressure"),
      FeedPressure = tree.GetFloat("feedPressure"),
    };
  }

  protected override void SerializeNetworkState(
    ITreeAttribute tree,
    object? state
  ) {
    if (state is PipeNetworkState s) {
      tree.SetFloat("vol", s.Volume);
      tree.SetFloat("max", s.MaxVolume);
      tree.SetFloat("temp", s.Temperature);
      tree.SetString("medium", s.MediumType);
      tree.SetInt("openings", s.OpeningsCount);
      tree.SetFloat("flow", s.FlowRate);
      tree.SetFloat("pressure", s.Pressure);
      tree.SetFloat("feedPressure", s.FeedPressure);
    }
  }

  #endregion

  #region Caps

  private int _capKey;

  private IReadOnlyList<BlockFacing> CappedFaces() =>
    GetBehavior<BEBehaviorAssembled>() is { } assembled
      ? [.. BlockFacing.ALLFACES.Where(face => assembled.CapAt(face) != null)]
      : [];

  /// <summary>The mesh key of the faces this piece is capped on, 0 when none (<see cref="PipeCapOverlays.Key"/>).</summary>
  internal int CapKey => PipeCapOverlays.Key(CappedFaces());

  /// <summary>The cap overlays this piece draws, one per capped face.</summary>
  internal IReadOnlyList<PipeCapOverlay> CapOverlays() =>
    PipeCapOverlays.For(CappedFaces());

  /// <inheritdoc/>
  public override bool OnTesselation(
    ITerrainMeshPool mesher,
    ITesselatorAPI tesselator
  ) {
    if (Block is BlockPipe pipe && Api is ICoreClientAPI capi)
      foreach (MeshData mesh in pipe.CapMeshes(capi, tesselator, CappedFaces()))
        mesher.AddMeshData(mesh);
    return base.OnTesselation(mesher, tesselator);
  }

  #endregion

  #region Serialization

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    // Keeps the synced display fields present even when _savedNetworkState is null (empty network).
    tree.SetFloat("temp", Temperature);
    tree.SetString("medium", Medium);
    tree.SetFloat("pressure", Pressure);
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldForResolving
  ) {
    base.FromTreeAttributes(tree, worldForResolving); // calls DeserializeNetworkState -> _savedNetworkState

    // Populate client display fields from the same tree keys for rendering.
    _clientVolume = tree.GetFloat("vol");
    _clientMaxVolume = tree.GetFloat("max");
    Temperature = tree.GetFloat("temp", 20f);
    Medium = tree.GetString("medium", "");
    _openingsCount = tree.GetInt("openings");
    _clientFlowRate = tree.GetFloat("flow");
    Pressure = tree.GetFloat("pressure");

    if (Api?.Side == EnumAppSide.Client && CapKey != _capKey) {
      _capKey = CapKey;
      MarkDirty(true);
    }
  }

  #endregion

  #region HUD

  private static (string Key, object[] Args) FlowLine(
    string medium,
    string temperature
  ) => ("exlib:pipe-info-medium", [medium, temperature]);

  private void Info(StringBuilder dsc, string key, params object[] args) {
    if (InfoLines.Writes(this, key))
      dsc.AppendLine(Lang.Get(key, args));
  }

  private void Info(StringBuilder dsc, (string Key, object[] Args) line) =>
    Info(dsc, line.Key, line.Args);

  /// <summary>Appends the run's readout, each line only where the block's <c>infoLines</c> allow it.
  /// The leaking line shows only while the run has open ends
  /// and holds air to lose, the condition under which <see cref="PipeNetwork"/> sprays leak particles; an empty open
  /// run shows none.</summary>
  public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) {
    foreach (var behavior in Behaviors) {
      try {
        behavior.GetBlockInfo(forPlayer, dsc);
      } catch { }
    }

    if (_openingsCount > 0 && _clientVolume > 0f)
      Info(dsc, "exlib:pipe-info-leaking");

    if (IsLiquid) {
      Info(
        dsc,
        FlowLine(
          Lang.Get("exlib:pipe-medium-water"),
          ExMeasure.Temperature(Temperature, "F1")
        )
      );
      if (_clientVolume > 0f)
        Info(
          dsc,
          "exlib:pipe-info-pressure",
          ExMeasure.Pressure(ExMeasure.GaugeAtm(Pressure))
        );
    } else if (_clientMaxVolume > 0 && (Medium.Length > 0 || _clientFlowRate > 0)) {
      // Gated on flow rate as well as the medium label.
      Info(
        dsc,
        FlowLine(
          Lang.Get(
            Medium.Length > 0
              ? "exlib:pipe-medium-" + Medium.ToLowerInvariant()
              : "exlib:pipe-medium-unknown"
          ),
          ExMeasure.Temperature(Temperature, "F1")
        )
      );
      if (_clientVolume > 0f)
        Info(
          dsc,
          "exlib:pipe-info-pressure",
          ExMeasure.Pressure(ExMeasure.GaugeAtm(Pressure))
        );

      if (
        Block is BlockPipe bp
        && bp.CanBurst
        && Pressure >= bp.BurstPressure - 0.001f
      )
        Info(dsc, "exlib:pipe-info-overpressure");
    } else
      Info(dsc, "exlib:pipe-info-empty");
  }

  #endregion
}
