using System;
using System.Collections.Generic;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>
/// Two gears of parallel shafts in different cells, meshed: the wheels turn against each other at the inverse of their
/// tooth counts. The wheel fitted second holds the link with <see cref="Connect"/> and the partner's cell holds the far
/// end; each lists the other through <see cref="INetworkFarNeighbours"/>. The mesh carries up to its rating without
/// harm, strains in time above it, and slips at once at its ultimate torque, which wears it out.
/// </summary>
[BlockEntityBehaviorRegister]
public class BEBehaviorMpMesh(BlockEntity blockentity)
  : BlockEntityBehavior(blockentity),
    IMpEnergyLink,
    INetworkFarNeighbours {
  private const string FarKey = "mpMeshFar";
  private const string FromKeyName = "mpMeshFrom";
  private const string ToKeyName = "mpMeshTo";
  private const string BackKey = "mpMeshBack";
  private const string TeethKey = "mpMeshTeeth";
  private const string RatingKey = "mpMeshRating";
  private const string UltimateKey = "mpMeshUltimate";
  private const string EfficiencyKey = "mpMeshEfficiency";
  private const string StrainKey = "mpMeshStrain";
  private const string SlippedKey = "mpMeshSlipped";

  private BlockPos? _far;
  private bool _back;
  private bool _connected;
  private NodeKey _from;
  private NodeKey _to;
  private int _zFrom = 1;
  private int _zTo = 1;
  private float _ratingNm;
  private float _ultimateNm;
  private float _efficiency = 1f;
  private float _strain;
  private bool _slipped;
  private bool _fromDrives = true;

  /// <summary>Raised once when the mesh is worn out with shaft failure on, just before it unlinks itself, with the key of the end that was driven when it last carried. Only the end that holds the link raises it.</summary>
  public event Action<NodeKey>? Stripped;

  /// <summary>Accumulated strain, 0 to 1; saved with the block. At 1 the mesh is worn out. At the back end it reads the holder's.</summary>
  public float Strain {
    get => Holder._strain;
    set => Holder._strain = value;
  }

  public NodeKey From => _from;

  public NodeKey To => _to;

  /// <summary>Tooth count of the wheel at <see cref="To"/> over that at <see cref="From"/>.</summary>
  public float Ratio => (float)_zTo / _zFrom;

  public int Sign => -1;

  public float Efficiency => _efficiency;

  /// <summary>False at the back end, which holds only the pointer to the end that holds the link.</summary>
  public bool Engaged => _connected && !_back;

  /// <summary>The cell at the other end of a fitted mesh, or null for a mesh not fitted.</summary>
  public BlockPos? FarCell => _connected ? _far : null;

  /// <summary>The far cell, listed so the graph walk joins it when its own mesh lists this cell back.</summary>
  public IEnumerable<BlockPos> FarNeighbours => FarCell is { } far ? [far] : [];

  /// <summary>Torque (N*m), at the input shaft, the mesh carries before it slips: its ultimate.</summary>
  public float CapNm => _ultimateNm;

  /// <summary>True once <see cref="Strain"/> has reached 1 or the mesh has slipped.</summary>
  public bool WornOut => Holder._strain >= 1f || Holder._slipped;

  private BEBehaviorMpMesh Holder =>
    _back && _far != null && MeshAt(_far) is { } holder ? holder : this;

  /// <summary>Fits the mesh between two wheels in different cells, joining the two runs. The partner's cell, when it has a mesh behaviour, takes the back pointer.</summary>
  /// <param name="from">Port key of the holder's wheel, in this cell.</param>
  /// <param name="to">Port key of the partner's wheel, in another cell.</param>
  /// <param name="zFrom">Tooth count of the wheel at <paramref name="from"/>, 1 or more.</param>
  /// <param name="zTo">Tooth count of the wheel at <paramref name="to"/>, 1 or more.</param>
  /// <param name="ratingNm">N*m, above 0: the torque, at the output's speed, the mesh carries without strain.</param>
  /// <param name="ultimateNm">N*m, at least <paramref name="ratingNm"/>: the torque, at the input's speed, at which it slips.</param>
  /// <param name="efficiency">Fraction of the carried torque delivered, above 0 and at most 1.</param>
  /// <exception cref="ArgumentException">A tooth count, the rating or the efficiency is out of range, <paramref name="from"/> is not in this cell, or <paramref name="to"/> is.</exception>
  public void Connect(
    NodeKey from,
    NodeKey to,
    int zFrom,
    int zTo,
    float ratingNm,
    float ultimateNm,
    float efficiency
  ) {
    if (!from.Pos.Equals(Blockentity.Pos) || to.Pos.Equals(from.Pos))
      throw new ArgumentException(
        "A mesh holds its own wheel and meets one in another cell.",
        nameof(from)
      );
    if (zFrom < 1 || zTo < 1)
      throw new ArgumentException(
        "A wheel has at least one tooth.",
        nameof(zFrom)
      );
    if (ratingNm <= 0f || ultimateNm < ratingNm)
      throw new ArgumentException(
        "The rating is above 0 and the ultimate at least the rating.",
        nameof(ratingNm)
      );
    if (efficiency <= 0f || efficiency > 1f)
      throw new ArgumentException(
        "Efficiency is above 0 and at most 1.",
        nameof(efficiency)
      );
    BlockPos? before = _far;
    ReleaseFar();
    _from = from;
    _to = to;
    _zFrom = zFrom;
    _zTo = zTo;
    _ratingNm = ratingNm;
    _ultimateNm = ultimateNm;
    _efficiency = efficiency;
    _strain = 0f;
    _slipped = false;
    _fromDrives = true;
    _back = false;
    _far = to.Pos.Copy();
    _connected = true;
    Blockentity.MarkDirty();
    MeshAt(_far)?.TakeBack(this);
    Relink(_far, before);
  }

  /// <summary>Takes the mesh off: both ends are cleared and the graph is walked again, splitting the runs it joined. Does nothing for a mesh not fitted; called at the back end, it clears the holder too.</summary>
  public void Disconnect() {
    if (Holder is { } holder && !ReferenceEquals(holder, this)) {
      holder.Disconnect();
      return;
    }
    BlockPos? far = _far;
    if (far == null)
      return;
    ReleaseFar();
    _far = null;
    _back = false;
    _connected = false;
    Blockentity.MarkDirty();
    Relink(far, null);
  }

  private void TakeBack(BEBehaviorMpMesh holder) {
    if (!holder.Blockentity.Pos.Equals(_far))
      ReleaseFar();
    _from = holder._from;
    _to = holder._to;
    _zFrom = holder._zFrom;
    _zTo = holder._zTo;
    _ratingNm = holder._ratingNm;
    _ultimateNm = holder._ultimateNm;
    _efficiency = holder._efficiency;
    _far = holder.Blockentity.Pos.Copy();
    _back = true;
    _connected = true;
    Blockentity.MarkDirty();
  }

  private void ReleaseFar() {
    if (
      _far is { } far
      && MeshAt(far) is { } other
      && Blockentity.Pos.Equals(other._far)
    ) {
      other._far = null;
      other._back = false;
      other._connected = false;
      other.Blockentity.MarkDirty();
    }
  }

  private BEBehaviorMpMesh? MeshAt(BlockPos pos) =>
    Blockentity
      .Api?.World.BlockAccessor.GetBlockEntity(pos)
      ?.GetBehavior<BEBehaviorMpMesh>();

  private void Relink(params BlockPos?[] cells) {
    if (Blockentity.Api is not { Side: EnumAppSide.Server } api)
      return;
    var system = api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    IBlockAccessor world = api.World.BlockAccessor;
    system.Relink(world, Blockentity.Pos);
    foreach (BlockPos? cell in cells)
      if (cell != null)
        system.Relink(world, cell);
  }

  public float SlipTorque(float relativeSpeed) => _ultimateNm;

  public void Advance(float dt, float hours, float slipPowerW) {
    if (slipPowerW > 0f)
      _slipped = true;
  }

  /// <summary>Adds strain of <c>(torque / rating - 1)</c> per <c>MpStrainTauHours</c> while the carried torque is over the rating, and notes which end drives.</summary>
  public void Carried(float torqueNm, bool fromDrives, float hours) {
    _fromDrives = fromDrives;
    if (torqueNm <= _ratingNm || hours <= 0f)
      return;
    _strain = MathF.Min(
      1f,
      _strain
        + (torqueNm / _ratingNm - 1f) * hours / ExlibValues.MpStrainTauHours
    );
  }

  /// <summary>Raises <see cref="Stripped"/> with the driven end, then takes the mesh off.</summary>
  public void Break() {
    Stripped?.Invoke(_fromDrives ? _to : _from);
    Disconnect();
  }

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    if (_far == null || !_connected)
      return;
    SetPos(tree, FarKey, _far);
    SetKey(tree, FromKeyName, _from);
    SetKey(tree, ToKeyName, _to);
    tree.SetBool(BackKey, _back);
    tree.SetInt(TeethKey, _zFrom * 1000 + _zTo);
    tree.SetFloat(RatingKey, _ratingNm);
    tree.SetFloat(UltimateKey, _ultimateNm);
    tree.SetFloat(EfficiencyKey, _efficiency);
    tree.SetFloat(StrainKey, _strain);
    tree.SetBool(SlippedKey, _slipped);
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldAccessForResolve
  ) {
    base.FromTreeAttributes(tree, worldAccessForResolve);
    if (!tree.HasAttribute(FarKey + "X")) {
      _far = null;
      _back = false;
      _connected = false;
      return;
    }
    _far = GetPos(tree, FarKey);
    _from = GetKey(tree, FromKeyName);
    _to = GetKey(tree, ToKeyName);
    _back = tree.GetBool(BackKey);
    int teeth = tree.GetInt(TeethKey, 1001);
    _zFrom = teeth / 1000;
    _zTo = teeth % 1000;
    _ratingNm = tree.GetFloat(RatingKey);
    _ultimateNm = tree.GetFloat(UltimateKey);
    _efficiency = tree.GetFloat(EfficiencyKey, 1f);
    _strain = tree.GetFloat(StrainKey);
    _slipped = tree.GetBool(SlippedKey);
    _connected = true;
  }

  private static void SetPos(ITreeAttribute tree, string name, BlockPos pos) {
    tree.SetInt(name + "X", pos.X);
    tree.SetInt(name + "Y", pos.Y);
    tree.SetInt(name + "Z", pos.Z);
  }

  private static BlockPos GetPos(ITreeAttribute tree, string name) =>
    new(
      tree.GetInt(name + "X"),
      tree.GetInt(name + "Y"),
      tree.GetInt(name + "Z")
    );

  private static void SetKey(ITreeAttribute tree, string name, NodeKey key) {
    SetPos(tree, name, key.Pos);
    tree.SetInt(name + "Slot", key.Slot);
  }

  private static NodeKey GetKey(ITreeAttribute tree, string name) =>
    new(GetPos(tree, name), (byte)tree.GetInt(name + "Slot"));
}
