using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>
/// The meshes of one cell's gears with gears of parallel shafts in other cells, one per partner cell, so a wheel
/// between two partners is an idler. The wheel fitted second holds the mesh through <see cref="Connect"/>.
/// </summary>
[BlockEntityBehaviorRegister]
public class BEBehaviorMpMesh(BlockEntity blockentity)
  : BlockEntityBehavior(blockentity),
    IMpEnergyLinkHolder,
    INetworkFarNeighbours {
  private const string CountKey = "mpMeshCount";
  private const string MeshKey = "mpMesh";
  private const string FromKeyName = "from";
  private const string ToKeyName = "to";
  private const string BackKey = "back";
  private const string TeethKey = "teeth";
  private const string RatingKey = "rating";
  private const string UltimateKey = "ultimate";
  private const string EfficiencyKey = "efficiency";
  private const string StrainKey = "strain";
  private const string SlippedKey = "slipped";

  private readonly List<MpMesh> _meshes = [];

  /// <summary>Raised once when a mesh this cell holds is worn out with shaft failure on, just before it unlinks itself, with the mesh and the key of the end that was driven when it last carried. Only the end that holds the mesh raises it.</summary>
  public event Action<MpMesh, NodeKey>? Stripped;

  /// <summary>The meshes of this cell, those it holds and the records of those a far cell holds; empty when none is fitted.</summary>
  public IReadOnlyList<MpMesh> Meshes => _meshes;

  /// <summary>The meshes this cell holds, each a link of the run; the records of the far cells' are not listed.</summary>
  public IEnumerable<IMpEnergyLink> Links => [.. _meshes.Where(m => m.Held)];

  /// <summary>Every far cell, listed so the graph walk joins it when its own mesh lists this cell back.</summary>
  public IEnumerable<BlockPos> FarNeighbours =>
    [.. _meshes.Select(m => m.FarCell)];

  /// <summary>Fits a mesh between two wheels in different cells, joining the two runs. A mesh already to the partner's cell is replaced, meshes to other cells are left. The partner's cell, when it has a mesh behaviour, takes the back record.</summary>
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
    BlockPos far = to.Pos.Copy();
    Detach(far);
    _meshes.Add(
      new MpMesh(
        this,
        from,
        to,
        zFrom,
        zTo,
        ratingNm,
        ultimateNm,
        efficiency,
        held: true
      )
    );
    Blockentity.MarkDirty();
    MeshAt(far)?.TakeBack(_meshes[^1]);
    Relink(far);
  }

  /// <summary>Takes off the mesh to <paramref name="far"/>, held or recorded, from both ends, and walks the graph again, splitting the runs it joined. Does nothing when there is none.</summary>
  /// <param name="far">The partner's cell.</param>
  public void Disconnect(BlockPos far) {
    if (Detach(far))
      Relink(far);
  }

  /// <summary>Takes off every mesh of this cell, held or recorded, from both ends, and walks the graph again.</summary>
  public void Disconnect() {
    BlockPos[] cells = [.. _meshes.Select(m => m.FarCell)];
    foreach (BlockPos far in cells)
      Detach(far);
    if (cells.Length > 0)
      Relink(cells);
  }

  internal void Strip(MpMesh mesh, NodeKey driven) {
    BlockPos far = mesh.FarCell;
    Stripped?.Invoke(mesh, driven);
    Disconnect(far);
  }

  internal MpMesh? HeldMeshAt(BlockPos far) =>
    MeshAt(far)?._meshes.Find(m => m.Held && m.FarCell.Equals(Blockentity.Pos));

  private bool Detach(BlockPos far) {
    int index = _meshes.FindIndex(m => m.FarCell.Equals(far));
    if (index < 0)
      return false;
    _meshes.RemoveAt(index);
    Blockentity.MarkDirty();
    if (MeshAt(far) is { } other) {
      other._meshes.RemoveAll(m => m.FarCell.Equals(Blockentity.Pos));
      other.Blockentity.MarkDirty();
    }
    return true;
  }

  private void TakeBack(MpMesh held) {
    _meshes.Add(
      new MpMesh(
        this,
        held.From,
        held.To,
        held.ZFrom,
        held.ZTo,
        held.RatingNm,
        held.UltimateNm,
        held.Efficiency,
        held: false
      )
    );
    Blockentity.MarkDirty();
  }

  private BEBehaviorMpMesh? MeshAt(BlockPos pos) =>
    Blockentity
      .Api?.World.BlockAccessor.GetBlockEntity(pos)
      ?.GetBehavior<BEBehaviorMpMesh>();

  private void Relink(params BlockPos[] cells) {
    if (Blockentity.Api is not { Side: EnumAppSide.Server } api)
      return;
    var system = api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    IBlockAccessor world = api.World.BlockAccessor;
    system.Relink(world, Blockentity.Pos);
    foreach (BlockPos cell in cells)
      system.Relink(world, cell);
  }

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    tree.SetInt(CountKey, _meshes.Count);
    for (int i = 0; i < _meshes.Count; i++) {
      MpMesh mesh = _meshes[i];
      var sub = new TreeAttribute();
      SetKey(sub, FromKeyName, mesh.From);
      SetKey(sub, ToKeyName, mesh.To);
      sub.SetBool(BackKey, !mesh.Held);
      sub.SetInt(TeethKey, mesh.ZFrom * 1000 + mesh.ZTo);
      sub.SetFloat(RatingKey, mesh.RatingNm);
      sub.SetFloat(UltimateKey, mesh.UltimateNm);
      sub.SetFloat(EfficiencyKey, mesh.Efficiency);
      sub.SetFloat(StrainKey, mesh.OwnStrain);
      sub.SetBool(SlippedKey, mesh.OwnSlipped);
      tree[MeshKey + i] = sub;
    }
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldAccessForResolve
  ) {
    base.FromTreeAttributes(tree, worldAccessForResolve);
    _meshes.Clear();
    int count = tree.GetInt(CountKey);
    for (int i = 0; i < count; i++) {
      if (tree.GetTreeAttribute(MeshKey + i) is not { } sub)
        continue;
      int teeth = sub.GetInt(TeethKey, 1001);
      _meshes.Add(
        new MpMesh(
          this,
          GetKey(sub, FromKeyName),
          GetKey(sub, ToKeyName),
          teeth / 1000,
          teeth % 1000,
          sub.GetFloat(RatingKey),
          sub.GetFloat(UltimateKey),
          sub.GetFloat(EfficiencyKey, 1f),
          held: !sub.GetBool(BackKey)
        ) {
          OwnStrain = sub.GetFloat(StrainKey),
          OwnSlipped = sub.GetBool(SlippedKey),
        }
      );
    }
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
