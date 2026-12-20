using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>A megablock's placing preview rings exactly the ports the block opens once placed: each ring the
/// shape preview draws is a face of a cell of the standing block that exposes a network or mechanical-power
/// connector out of its footprint, and each such face has a ring.</summary>
public static class PortRingLaw {
  internal const string Name = "port ring";

  /// <summary>Reads the rings the preview draws for every variant of each megablock of
  /// <paramref name="domain"/> at a fresh cell of <paramref name="world"/>, then sets the variant there
  /// through the accessor's <c>SetBlock</c>, runs its <see cref="Block.OnBlockPlaced"/> and reads the faces
  /// of its principal and fillers that couple out of the footprint.</summary>
  /// <remarks>A megablock is an <see cref="IMegablockFootprint"/> without a hand-assembly spec, which
  /// previews through hand assembly. A block that tints its footprint instead of drawing its shape
  /// (<see cref="IMegablockFootprint.PreviewsPlacedShape"/> false) draws no ring. A face couples when a
  /// network member of the cell has a connector on it (<see cref="NetworkMembership.CouplesAt"/>) or the
  /// block of the cell couples a mechanical-power axle on it. A finding is a port with no ring, a ring
  /// with no port, and a placement that throws.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged and exlib's structure
  /// filler (<see cref="BlockLaws.Run"/> stands one).</param>
  /// <param name="domain">The domain whose blocks are judged.</param>
  /// <returns>The law's blocktypes, variants placed and findings, each keyed by the variant's
  /// code.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain) {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    ) {
      Block[] previewed =
      [
        .. type.Where(b =>
          b is IMegablockFootprint && HandAssemblySpec.Of(b) == null
        ),
      ];
      if (previewed.Length == 0)
        continue;
      blocks++;
      foreach (Block block in previewed) {
        cases++;
        BlockPos at = sites.Next();
        HashSet<(int X, int Y, int Z, BlockFacing Face)> rings =
          block is IMegablockFootprint { PreviewsPlacedShape: true }
            ?
            [
              .. CollectibleBehaviorMegablockPreview
                .Ports(world.World, block, at)
                .Select(p => Ring(at, p.Cell, p.Face)),
            ]
            : [];
        try {
          world.Accessor.SetBlock(block.BlockId, at);
          block.OnBlockPlaced(world.World, at, new ItemStack(block));
        } catch (System.Exception e) {
          findings.Add($"{block.Code} placed threw {BlockLaws.Describe(e)}");
          continue;
        }
        HashSet<(int X, int Y, int Z, BlockFacing Face)> opened = Opened(
          world,
          at
        );
        foreach (var port in opened.Except(rings).OrderBy(Key))
          findings.Add(
            $"{block.Code} opens a port on the {port.Face.Code} face of its cell "
              + $"({port.X}, {port.Y}, {port.Z}) that its preview draws no ring on"
          );
        foreach (var ring in rings.Except(opened).OrderBy(Key))
          findings.Add(
            $"{block.Code} preview draws a ring on the {ring.Face.Code} face of its cell "
              + $"({ring.X}, {ring.Y}, {ring.Z}) where it opens no port"
          );
      }
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  /// <summary>The faces of the cells of the block standing at <paramref name="at"/> that couple out of its
  /// footprint, as offsets from <paramref name="at"/>.</summary>
  private static HashSet<(int X, int Y, int Z, BlockFacing Face)> Opened(
    TestWorld world,
    BlockPos at
  ) {
    BlockPos[] cells = [at, .. BlockLaws.FillersOf(world, at)];
    var opened = new HashSet<(int, int, int, BlockFacing)>();
    foreach (BlockPos cell in cells)
      foreach (BlockFacing face in BlockFacing.ALLFACES) {
        BlockPos across = cell.AddCopy(face);
        if (cells.Any(across.Equals))
          continue;
        if (
          NetworkMembership.CouplesAt(world.Accessor, cell, face)
          || (
            world.GetBlock(cell) is IMechanicalPowerBlock power
            && power.HasMechPowerConnectorAt(
              world.World,
              cell,
              face
#if GAME_GE_1_22
              ,
              null!
#endif
            )
          )
        )
          opened.Add(Ring(at, cell, face));
      }
    return opened;
  }

  private static (int X, int Y, int Z, BlockFacing Face) Ring(
    BlockPos at,
    BlockPos cell,
    BlockFacing face
  ) => (cell.X - at.X, cell.Y - at.Y, cell.Z - at.Z, face);

  private static string Key((int X, int Y, int Z, BlockFacing Face) port) =>
    $"{port.X},{port.Y},{port.Z},{port.Face.Index}";
}
