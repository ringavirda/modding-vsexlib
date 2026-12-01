using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Assembling;

/// <summary>Keys the joints a machine's live ports meet: the shafts hand assembly fixed beside a port with no record at that end, as a shaft fixed against the port would have keyed them.</summary>
internal static class HandAssemblyMachineKeys {
  /// <summary>Keys every fixed shaft end that faces a live port of the machine whose principal stands at <paramref name="principal"/> and holds no record. In survival each end spends <see cref="HandAssemblySpec.PerJoint"/> fasteners from <paramref name="player"/> and an end the player cannot pay stays unkeyed; in creative each end is recorded free. Server side only; does nothing on a client or for a null player.</summary>
  /// <param name="world">The server world.</param>
  /// <param name="player">The player who placed the machine or paid the stage that opened its ports.</param>
  /// <param name="principal">The machine's principal cell; its cells are its footprint's fillers that still name it as their principal.</param>
  public static void KeyAgainst(
    IWorldAccessor world,
    IPlayer? player,
    BlockPos principal
  ) {
    if (player == null || world.Api.Side != EnumAppSide.Server)
      return;
    IBlockAccessor accessor = world.BlockAccessor;
    List<BlockPos> cells = CellsOf(world, principal);
    bool creative = HandAssemblyGate.IsCreative(player);
    foreach (BlockPos cell in cells)
      foreach (BlockFacing face in BlockFacing.ALLFACES) {
        BlockPos shaftPos = cell.AddCopy(face);
        if (cells.Exists(c => c.Equals(shaftPos)))
          continue;
        if (
          accessor.GetBlock(shaftPos) is not BlockNetworkNode shaft
          || HandAssemblySpec.Of(shaft) is not { } spec
          || BEBehaviorAssembled.At(accessor, shaftPos)
            is not { Fixed: true } record
          || !OpenEnd(accessor, shaftPos, record, shaft, face.Opposite)
          || !PortLive(world, cell, face, shaft, shaftPos)
        )
          continue;
        if (creative)
          record.SetFree(face.Opposite, true);
        else if (ExCarried.Take(player, spec.Fastener, spec.PerJoint) is { } key)
          record.SetFastener(face.Opposite, key);
        else
          continue;
        record.Blockentity.MarkDirty();
      }
  }

  private static bool OpenEnd(
    IBlockAccessor accessor,
    BlockPos shaftPos,
    BEBehaviorAssembled record,
    BlockNetworkNode shaft,
    BlockFacing end
  ) =>
    !HandAssemblyServer.JointFaces(accessor, shaftPos).Contains(end)
    && System.Array.IndexOf(shaft.GetConnectorFaces() ?? [], end) >= 0
    && record.CapAt(end) == null;

  private static bool PortLive(
    IWorldAccessor world,
    BlockPos cell,
    BlockFacing face,
    BlockNetworkNode shaft,
    BlockPos shaftPos
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    INetworkMember? member = NetworkMembership.Resolve(
      accessor,
      cell,
      ((INetworkMember)shaft).NetworkTypeAt(accessor, shaftPos)
    );
    return member != null
      && !member.IsNetworkEndPoint
      && member.HasConnectorAt(accessor, cell, face)
      && BlockNetworkModSystem.CouplesFrom(accessor, cell, member)
      && member.AcceptsNeighbour(shaft)
      && shaft.AcceptsNeighbour(accessor.GetBlock(cell));
  }

  /// <summary>The cells of the machine whose principal stands at <paramref name="principal"/>: the principal and each footprint cell holding a filler that names it.</summary>
  internal static List<BlockPos> CellsOf(
    IWorldAccessor world,
    BlockPos principal
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    List<BlockPos> cells = [principal];
    IEnumerable<FillerCell> footprint = accessor.GetBlock(principal) switch {
      BlockFilledMegastructure m => m.ReservedCellsAt(world, principal),
      IFillerHost h => StructureFillers.FootprintCells(
        h,
        principal,
        h.StructureAngle
      ),
      _ => [],
    };
    foreach (FillerCell cell in footprint)
      if (
        !cells.Exists(c => c.Equals(cell.Pos))
        && accessor.GetBlockEntity(cell.Pos)
          is BlockEntityStructureFiller { Principal: { } owner }
        && owner.Equals(principal)
      )
        cells.Add(cell.Pos);
    return cells;
  }
}
