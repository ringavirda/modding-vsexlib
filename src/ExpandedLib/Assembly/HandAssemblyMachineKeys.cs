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
    bool creative = HandAssemblyGate.IsCreative(player);
    foreach (End end in OpenEnds(world, principal)) {
      if (!PortLive(world, end.Cell, end.Face, end.Shaft, end.ShaftPos))
        continue;
      if (creative)
        end.Record.SetFree(end.Face.Opposite, true);
      else if (
        ExCarried.Take(player, end.Spec.Fastener, end.Spec.PerJoint) is { } key
      )
        end.Record.SetFastener(end.Face.Opposite, key);
      else
        continue;
      end.Record.Blockentity.MarkDirty();
    }
  }

  /// <summary>A fixed shaft end facing a port of a machine that holds no record, and the spec of the fastener that keys it.</summary>
  /// <param name="ShaftPos">The shaft's cell.</param>
  /// <param name="End">The shaft's face that meets the port.</param>
  /// <param name="Spec">The shaft's hand-assembly spec.</param>
  internal readonly record struct OwedJoint(
    BlockPos ShaftPos,
    BlockFacing End,
    HandAssemblySpec Spec
  );

  /// <summary>The fixed shaft ends that meet a latched port of the machine whose principal stands at <paramref name="principal"/>: the member draws the port but does not couple yet, and the end holds no record on either side. Opening those ports makes each end a joint that needs a key.</summary>
  /// <param name="world">The world; read on either side.</param>
  /// <param name="principal">The machine's principal cell.</param>
  /// <returns>The ends in cell, face order; empty when no port is latched against a shaft.</returns>
  internal static List<OwedJoint> OwedAt(
    IWorldAccessor world,
    BlockPos principal
  ) {
    var owed = new List<OwedJoint>();
    foreach (End end in OpenEnds(world, principal))
      if (Dormant(world, end))
        owed.Add(new OwedJoint(end.ShaftPos, end.Face.Opposite, end.Spec));
    return owed;
  }

  private readonly record struct End(
    BlockPos Cell,
    BlockFacing Face,
    BlockNetworkNode Shaft,
    BlockPos ShaftPos,
    HandAssemblySpec Spec,
    BEBehaviorAssembled Record
  );

  private static IEnumerable<End> OpenEnds(
    IWorldAccessor world,
    BlockPos principal
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    List<BlockPos> cells = CellsOf(world, principal);
    foreach (BlockPos cell in cells)
      foreach (BlockFacing face in BlockFacing.ALLFACES) {
        BlockPos shaftPos = cell.AddCopy(face);
        if (
          cells.Exists(c => c.Equals(shaftPos))
          || accessor.GetBlock(shaftPos) is not BlockNetworkNode shaft
          || HandAssemblySpec.Of(shaft) is not { } spec
          || BEBehaviorAssembled.At(accessor, shaftPos)
            is not { Fixed: true } record
          || !OpenEnd(accessor, shaftPos, record, shaft, face.Opposite)
        )
          continue;
        yield return new End(cell, face, shaft, shaftPos, spec, record);
      }
  }

  private static bool Dormant(IWorldAccessor world, End end) {
    IBlockAccessor accessor = world.BlockAccessor;
    INetworkMember? member = NetworkMembership.Resolve(
      accessor,
      end.Cell,
      ((INetworkMember)end.Shaft).NetworkTypeAt(accessor, end.ShaftPos)
    );
    return member != null
      && !member.IsNetworkEndPoint
      && member.DrawnConnectorAt(accessor, end.Cell, end.Face)
      && !PortLive(world, end.Cell, end.Face, end.Shaft, end.ShaftPos)
      && member.AcceptsNeighbour(end.Shaft)
      && end.Shaft.AcceptsNeighbour(accessor.GetBlock(end.Cell));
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
