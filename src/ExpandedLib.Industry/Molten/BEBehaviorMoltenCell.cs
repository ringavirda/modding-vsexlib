using System;
using System.Collections.Generic;
using ExpandedLib.Registries;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Molten;

/// <summary>
/// One molten-metal cell as a composable block-entity behaviour, holding a single cell's metal (amount,
/// type, temperature) and the per-cell operations the molten system drives. A hosted cell is not
/// registered in the shared molten network graph.
/// </summary>
[BlockEntityBehaviorRegister]
public class BEBehaviorMoltenCell(BlockEntity blockentity)
  : BlockEntityBehavior(blockentity),
    IMoltenCell,
    IFillerHostedBehavior {
  /// <summary>Fallback capacity (units) when the declaration sets no <c>capacity</c>.</summary>
  public const int DefaultCapacity = 100;

  /// <summary>The tree-key prefix a cell uses when it declares no <c>key</c>; changing it makes
  /// <see cref="FromTreeAttributes"/> read zeros over existing contents.</summary>
  public const string DefaultKeyPrefix = "mc_";

  #region Config
  private int _capacity = DefaultCapacity;
  private bool _isFlowSource;
  private bool _drainFitting;
  private bool _solidifiesWhenCold = true;
  private float _cooldownSpeed = IndustryValues.MoltenCooldownDefault;
  private float _exposure;
  private CoolingContact _contact = CoolingContact.Lined;

  // Distinct prefixes let one block entity host two cells without their tree writes colliding.
  private string _keyPrefix = DefaultKeyPrefix;

  // Runtime override that wins over the declared capacity while set; tree key `patcap` is a save contract.
  private int? _runtimeCapacity;

  /// <summary>The principal (controller) block this cell belongs to, or null when hosted standalone.</summary>
  public BlockPos? Principal { get; private set; }

  // drainFitting: a levelling edge into this cell moves the whole difference, not half (a mold).
  private void ApplyConfig(JsonObject? props) {
    if (props == null)
      return;
    _capacity = props["capacity"].AsInt(_capacity);
    _isFlowSource = props["flowSource"].AsBool(_isFlowSource);
    _drainFitting = props["drainFitting"].AsBool(_drainFitting);
    _solidifiesWhenCold = props["solidifies"].AsBool(_solidifiesWhenCold);
    _cooldownSpeed = props["cooldownSpeed"].AsFloat(_cooldownSpeed);
    _exposure = props["exposure"].AsFloat(_exposure);
    _contact = props["contact"].AsString("lined") switch {
      "sand" => CoolingContact.Sand,
      _ => CoolingContact.Lined,
    };
    _keyPrefix = props["key"].AsString(_keyPrefix);
  }

  /// <inheritdoc/>
  public void ConfigureFromFiller(
    BlockPos? principal,
    BlockFacing? connectorFace,
    JsonObject? properties
  ) {
    Principal = principal;
    ApplyConfig(properties);
  }

  public override void Initialize(ICoreAPI api, JsonObject properties) {
    base.Initialize(api, properties);
    // ConfigureFromFiller runs first for hosted cells; direct declarations are configured here.
    ApplyConfig(properties);
  }
  #endregion

  #region State (IMoltenCell)
  /// <inheritdoc/>
  public int CellAmount { get; private set; }

  /// <inheritdoc/>
  public string CellMetalType { get; private set; } = "";

  /// <summary>Units of slag floating over the metal; 0 when none, and for a cell of slag alone, whose
  /// units are <see cref="CellAmount"/>.</summary>
  public int SlagAmount { get; private set; }

  // Metal standing when slag first came; later metal goes under it and is not counted.
  private int _sound;

  /// <summary>Units of metal that stood when slag first came: <see cref="CellAmount"/> while no slag
  /// stands over it, 0 for slag alone or metal that went in under slag.</summary>
  public int SoundAmount =>
    CellMetalType == MoltenMetal.SlagCode ? 0
    : SlagAmount > 0 ? Math.Min(_sound, CellAmount)
    : CellAmount;

  /// <summary>Units held in all, metal and slag.</summary>
  public int HeldAmount => CellAmount + SlagAmount;

  /// <summary>The code of the top layer: slag's when any floats on the metal, else
  /// <see cref="CellMetalType"/>; empty when empty.</summary>
  public string SurfaceMetal =>
    SlagAmount > 0 ? MoltenMetal.SlagCode : CellMetalType;

  /// <inheritdoc/>
  public float CellTemperature => _cellTemperature;

  /// <inheritdoc/>
  public int MaxUnitCapacity => _runtimeCapacity ?? _capacity;

  /// <summary>Overrides this cell's capacity (units) until <see cref="ClearCapacity"/>; a non-positive
  /// value clears the override.</summary>
  public void SetCapacity(int capacity) {
    _runtimeCapacity = capacity > 0 ? capacity : null;
    Blockentity.MarkDirty();
  }

  /// <summary>The rate ( deg C per game hour) this cell stamps on its metal: from its exposure when one is set, else
  /// the declared <c>cooldownSpeed</c>.</summary>
  public float CooldownSpeed =>
    _exposure > 0f ? MoltenCooling.Rate(_exposure, _contact) : _cooldownSpeed;

  /// <summary>Sets the surface over volume of the metal this cell holds, replacing the declared <c>exposure</c>,
  /// and how it contacts its surroundings. The rate follows on the next thermal update.</summary>
  /// <param name="surfaceOverVolume">Surface over volume in 1 per voxel; at most 0 falls back to the declared
  /// <c>cooldownSpeed</c>.</param>
  /// <param name="contact">What the metal lies against.</param>
  public void SetExposure(float surfaceOverVolume, CoolingContact contact) {
    _exposure = surfaceOverVolume;
    _contact = contact;
  }

  /// <summary>Drops the runtime capacity override, reverting to the declared/config capacity.</summary>
  public void ClearCapacity() {
    if (_runtimeCapacity == null)
      return;
    _runtimeCapacity = null;
    Blockentity.MarkDirty();
  }

  /// <summary>Hosted cells are never clay-sealed (the seal is a canal-only interaction).</summary>
  public bool Sealed => false;

  /// <inheritdoc/>
  public bool Solidified { get; private set; }

  /// <inheritdoc/>
  public bool IsFlowSource => _isFlowSource;

  /// <inheritdoc/>
  public bool AcceptsSubMinimumFlow => _drainFitting;

  // Server-side temperature carrier; null on the client and when empty, rebuilt lazily via EnsureMetalStack.
  private ItemStack? _cellMetalStack;
  private float _cellTemperature;

  /// <summary>Whether this cell holds no metal at all (neither liquid nor solidified).</summary>
  public bool IsCellEmpty => CellAmount <= 0;

  /// <summary>Whether this cell currently holds liquid (not solidified) metal.</summary>
  public bool HasMoltenMetal => !Solidified && CellAmount > 0;

  /// <summary>Block-light value (0-24) this cell emits from its hot metal; 0 when empty.</summary>
  public byte GlowLightLevel =>
    CellAmount > 0 ? MoltenMetal.GlowLevel(_cellTemperature) : (byte)0;

  /// <summary>Thermal state (liquid / cooling / hardened) classified against the metal's melting point
  /// and its registered thresholds; empty cells read liquid.</summary>
  public MoltenState CellState {
    get {
      IWorldAccessor? world = Blockentity.Api?.World;
      if (world == null || CellAmount <= 0 || CellMetalType.Length == 0)
        return MoltenState.Liquid;
      Item? item = world.GetItem(new AssetLocation(CellMetalType));
      if (item == null)
        return MoltenState.Liquid;
      float meltPoint = MoltenMetal.MeltingPointOf(world, new ItemStack(item));
      return MoltenMetal.Classify(_cellTemperature, meltPoint, item.Code);
    }
  }

  /// <summary>Whether this cell's metal has cooled past the hardened threshold (chiselable / collectable).</summary>
  public bool IsHardened => CellState == MoltenState.Hardened;
  #endregion

  #region Per-cell metal API
  /// <summary>Pushes up to <paramref name="amount"/> units of <paramref name="metal"/> into this cell,
  /// temperature-averaging with any same-type metal already present.</summary>
  public int PushMetal(int amount, ItemStack metal, IWorldAccessor world) =>
    PushMetalRaw(
      amount,
      metal.Collectible.Code.ToString(),
      MoltenMetal.GetTemperature(world, metal),
      world
    );

  /// <inheritdoc/>
  public int PushMetalRaw(
    int amount,
    string metalType,
    float temperature,
    IWorldAccessor world
  ) {
    if (Solidified || metalType.Length == 0)
      return 0;
    if (SlagAmount > 0 || (CellAmount > 0 && CellMetalType != metalType))
      return 0;

    int accepted = Math.Min(amount, MaxUnitCapacity - CellAmount);
    if (accepted <= 0)
      return 0;

    Item? item = world.GetItem(new AssetLocation(metalType));
    if (item == null)
      return 0;

    float existingTemp = CellAmount > 0 ? _cellTemperature : temperature;
    float total = CellAmount + accepted;
    float newTemp =
      total > 0
        ? (CellAmount * existingTemp + accepted * temperature) / total
        : temperature;

    if (_cellMetalStack == null || CellMetalType != metalType)
      _cellMetalStack = new ItemStack(item, 1);

    SetStackTemperature(world, newTemp);
    CellAmount += accepted;
    CellMetalType = metalType;
    _cellTemperature = newTemp;
    Blockentity.MarkDirty();
    return accepted;
  }

  /// <summary>Runs up to <paramref name="amount"/> units of <paramref name="metalType"/> in beside
  /// what the cell holds through <see cref="MoltenBath.Add"/>: slag lies over one metal, metal goes
  /// under slag, a second metal is refused. <see cref="PushMetalRaw"/> takes one material only.</summary>
  /// <param name="amount">Units offered.</param>
  /// <param name="metalType">Molten-item code arriving.</param>
  /// <param name="temperature">Temperature ( deg C) of the arriving units.</param>
  /// <param name="world">The world that resolves the item.</param>
  /// <returns>Units accepted; 0 when solidified, refused or unresolved.</returns>
  public int RunIn(
    int amount,
    string metalType,
    float temperature,
    IWorldAccessor world
  ) {
    if (Solidified || metalType.Length == 0)
      return 0;
    var before = new MoltenBath(
      CellMetalType,
      CellAmount,
      SlagAmount,
      _cellTemperature
    );
    MoltenBath after = before.Add(
      metalType,
      amount,
      temperature,
      MaxUnitCapacity,
      out int accepted
    );
    if (accepted <= 0)
      return 0;
    Item? item = world.GetItem(new AssetLocation(after.Metal));
    if (item == null)
      return 0;

    if (_cellMetalStack == null || CellMetalType != after.Metal)
      _cellMetalStack = new ItemStack(item, 1);
    if (SlagAmount == 0 && after.Slag > 0)
      _sound = CellMetalType == MoltenMetal.SlagCode ? 0 : CellAmount;
    Apply(after);
    SetStackTemperature(world, after.Temperature);
    Blockentity.MarkDirty();
    return accepted;
  }

  private void Apply(MoltenBath bath) {
    CellMetalType = bath.Metal;
    CellAmount = bath.Units;
    SlagAmount = bath.Slag;
    _cellTemperature = bath.Temperature;
  }

  /// <inheritdoc/>
  public int DrainMetal(int amount) {
    if (Solidified || CellAmount <= 0)
      return 0;

    var bath = new MoltenBath(
      CellMetalType,
      CellAmount,
      SlagAmount,
      _cellTemperature
    );
    MoltenBath after = bath.Draw(amount, out _, out int actual);
    if (after.IsEmpty)
      EmptyCell();
    else {
      if (after.Metal != CellMetalType) {
        _cellMetalStack = null;
        _sound = 0;
      }
      Apply(after);
    }

    Blockentity.MarkDirty();
    return actual;
  }

  private void EmptyCell() {
    CellAmount = 0;
    SlagAmount = 0;
    _sound = 0;
    CellMetalType = "";
    _cellMetalStack = null;
    _cellTemperature = 0f;
  }

  private void SetStackTemperature(IWorldAccessor world, float temp) {
    if (_cellMetalStack == null)
      return;
    MoltenMetal.SetTemperature(world, _cellMetalStack, temp);
    MoltenMetal.SetCooldownSpeed(_cellMetalStack, CooldownSpeed);
  }

  /// <summary>Raises this cell's temperature toward <paramref name="incomingTemp"/> without adding
  /// volume; returns true if raised.</summary>
  public bool SoakHeat(IWorldAccessor world, float incomingTemp) {
    if (
      CellAmount <= 0
      || _cellMetalStack == null
      || incomingTemp <= _cellTemperature + 1f
    )
      return false;

    _cellTemperature = incomingTemp;
    SetStackTemperature(world, _cellTemperature);
    Blockentity.MarkDirty();
    return true;
  }

  /// <inheritdoc/>
  public void EnsureMetalStack(IWorldAccessor world) {
    if (_cellMetalStack != null || CellMetalType.Length == 0 || CellAmount <= 0)
      return;

    Item? item = world.GetItem(new AssetLocation(CellMetalType));
    if (item == null)
      return;
    _cellMetalStack = new ItemStack(item, 1);
    SetStackTemperature(world, _cellTemperature);
  }

  /// <inheritdoc/>
  public void UpdateThermal(IWorldAccessor world) {
    if (CellAmount <= 0 || _cellMetalStack == null)
      return;

    float temp = MoltenMetal.GetTemperature(world, _cellMetalStack);
    // A config change applies to metal already in the cell.
    MoltenMetal.SyncCooldownSpeed(world, _cellMetalStack, CooldownSpeed);

    float meltPoint = MoltenMetal.MeltingPointOf(world, _cellMetalStack);

    bool changed = false;
    if (Math.Abs(_cellTemperature - temp) >= 1f) {
      _cellTemperature = temp;
      changed = true;
    }
    if (_solidifiesWhenCold && !Solidified && temp < meltPoint) {
      Solidified = true;
      changed = true;
    }

    if (changed)
      Blockentity.MarkDirty();
  }
  #endregion

  #region Solidified recovery
  /// <summary>Whether breaking this cell would let still-liquid metal spill out.</summary>
  public bool WouldSpillOnRemoval() => !Solidified && CellAmount > 0;

  /// <summary>Returns the solid metal-bit recovery for this cell's contents, or null when empty.</summary>
  public ItemStack? GetRecoveryDrop(IWorldAccessor world) {
    if (CellAmount <= 0 || CellMetalType.Length == 0)
      return null;
    return MoltenChisel.BuildRecovery(
      world,
      new AssetLocation(CellMetalType),
      _cellTemperature,
      CellAmount
    );
  }

  /// <summary>Returns the recovery drops for everything the cell holds: the metal's bits and, when
  /// slag floats on it, the slag's lumps; empty when the cell is empty.</summary>
  public IReadOnlyList<ItemStack> GetRecoveryDrops(IWorldAccessor world) =>
    SpillDrops(world, 1f, 1);

  /// <summary>Returns the recovery drops for <paramref name="share"/> of everything the cell holds,
  /// metal and slag each dropping only when its share is at least one bit.</summary>
  /// <param name="world">The world that resolves the items.</param>
  /// <param name="share">Fraction of the contents recovered, 0 to 1.</param>
  public IReadOnlyList<ItemStack> GetSpillRecoveryDrops(
    IWorldAccessor world,
    float share
  ) => SpillDrops(world, share, 5);

  private List<ItemStack> SpillDrops(
    IWorldAccessor world,
    float share,
    int minUnits
  ) {
    var drops = new List<ItemStack>();
    if (CellAmount <= 0 || CellMetalType.Length == 0)
      return drops;
    int metal = (int)(CellAmount * share);
    if (
      metal >= minUnits
      && MoltenChisel.BuildRecovery(
        world,
        new AssetLocation(CellMetalType),
        _cellTemperature,
        metal
      )
        is { } bits
    )
      drops.Add(bits);
    int slag = (int)(SlagAmount * share);
    if (
      SlagAmount > 0
      && slag >= minUnits
      && MoltenChisel.BuildRecovery(
        world,
        new AssetLocation(MoltenMetal.SlagCode),
        _cellTemperature,
        slag
      )
        is { } lumps
    )
      drops.Add(lumps);
    return drops;
  }

  /// <summary>Returns the metal-bit recovery for <paramref name="share"/> of this cell's contents, or null
  /// when the cell is empty or the share is under one bit.</summary>
  /// <param name="world">The world that resolves the bit item.</param>
  /// <param name="share">Fraction of the contents recovered, 0 to 1.</param>
  public ItemStack? GetSpillRecoveryDrop(IWorldAccessor world, float share) {
    if (CellAmount <= 0 || CellMetalType.Length == 0)
      return null;
    int units = (int)(CellAmount * share);
    if (units < 5)
      return null;
    return MoltenChisel.BuildRecovery(
      world,
      new AssetLocation(CellMetalType),
      _cellTemperature,
      units
    );
  }

  /// <summary>Empties this cell and clears its solidified latch; a no-op off the server.</summary>
  public void ClearContents() {
    if (Blockentity.Api?.Side != EnumAppSide.Server)
      return;
    EmptyCell();
    Solidified = false;
    Blockentity.MarkDirty(true);
  }
  #endregion

  #region Serialization (behaviour keys are prefixed to share the BE tree)

  /// <summary>This cell's tree-key prefix: <see cref="DefaultKeyPrefix"/> unless the declaration sets
  /// <c>key</c>.</summary>
  public string Key => _keyPrefix;

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    tree.SetInt(_keyPrefix + "amount", CellAmount);
    tree.SetString(_keyPrefix + "type", CellMetalType);
    tree.SetFloat(_keyPrefix + "temp", _cellTemperature);
    tree.SetBool(_keyPrefix + "solid", Solidified);
    if (SlagAmount > 0) {
      tree.SetInt(_keyPrefix + "slag", SlagAmount);
      tree.SetInt(_keyPrefix + "sound", _sound);
    } else {
      tree.RemoveAttribute(_keyPrefix + "slag");
      tree.RemoveAttribute(_keyPrefix + "sound");
    }
    if (_runtimeCapacity is { } cap)
      tree.SetInt(_keyPrefix + "patcap", cap);
    else
      tree.RemoveAttribute(_keyPrefix + "patcap");
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldForResolving
  ) {
    base.FromTreeAttributes(tree, worldForResolving);
    CellAmount = tree.GetInt(_keyPrefix + "amount");
    CellMetalType = tree.GetString(_keyPrefix + "type", "");
    _cellTemperature = tree.GetFloat(_keyPrefix + "temp");
    Solidified = tree.GetBool(_keyPrefix + "solid");
    SlagAmount = tree.GetInt(_keyPrefix + "slag");
    _sound = tree.GetInt(_keyPrefix + "sound");
    _runtimeCapacity = tree.HasAttribute(_keyPrefix + "patcap")
      ? tree.GetInt(_keyPrefix + "patcap")
      : null;
    // _cellMetalStack rebuilt lazily server-side in EnsureMetalStack.

    // Invariant: an empty cell is never solidified; also scrubs stale flags from older saves.
    if (CellAmount <= 0) {
      Solidified = false;
      CellMetalType = "";
      SlagAmount = 0;
      _sound = 0;
    }
  }
  #endregion
}
