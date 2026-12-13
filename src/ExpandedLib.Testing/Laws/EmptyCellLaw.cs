#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A cell the plan leaves empty is empty: it selects nothing, collides with nothing, shuts no
/// face and gives its particles nothing to land on.</summary>
public static class EmptyCellLaw
{
  internal const string Name = "empty cell";

  private const float Match = 1e-4f;

  /// <summary>Stands each blocktype of <paramref name="domain"/> with controls or a footprint up
  /// built and reads every cell's boxes and faces.</summary>
  /// <remarks>Findings, one per cell and check: a cell whose row declares no selection box, no
  /// control and no door that returns a selection box; a cell whose row declares no collision box and
  /// no door that returns a collision box; a structure cell with no collision box that answers a face
  /// solid, through either <c>SideIsSolid</c> or <c>CanAttachBlockAt</c>, where
  /// <see cref="FillerFaces.Solid"/> does not, or any structure cell whose <c>SideIsSolid</c> differs
  /// from it; a cell whose particle collision boxes differ from its collision boxes, unless the block
  /// declares <c>particleCollisionBoxes</c>; a structure cell with no plan row and no collision box.
  /// A cell whose principal's entity answers its collision itself is not judged for collision.
  /// Variants are facings; one that fails to stand is skipped.</remarks>
  /// <param name="world">A world holding every variant judged and exlib's filler.</param>
  /// <param name="domain">The domain whose blocks are judged.</param>
  /// <returns>The law's blocktypes, cells read and findings.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain)
  {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    Block solid = BlockLaws.Solid(world);
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      Block[] judged =
      [
        .. MultiblockLaw.FirstFacing(
          type.Where(b =>
            (
              BlockLaws.Signals(world, b).Controls
              || BlockLaws.Signals(world, b).Footprint.Count > 0
            ) && !InteractionLaw.Unplaceable(b)
          )
        ),
      ];
      if (judged.Length == 0)
        continue;
      blocks++;
      foreach (Block block in judged)
        cases += Judge(world, solid, block, sites, findings);
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static int Judge(
    TestWorld world,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    List<string> findings
  )
  {
    BlockLaws.EntityCase? survey = BuiltStructure.Stand(
      world,
      block,
      sites.Next(),
      solid
    );
    if (survey == null)
      return 0;
    BlockPos principal = survey.At.Copy();
    try
    {
      int angle = block is IFillerHost host
        ? ((host.StructureAngle % 360) + 360) % 360
        : 0;
      Dictionary<(int, int, int), CellBoxes> rows = Rows(block);
      bool entityAnswers =
        world.Accessor.GetBlockEntity(principal) is ICellCollision;
      BlockPos[] cells = InteractionLaw.Cells(world, survey);
      foreach (BlockPos pos in cells)
      {
        Vec3i north = ExOrientation.RotateOffset(
          pos.X - principal.X,
          pos.Y - principal.Y,
          pos.Z - principal.Z,
          (360 - angle) % 360
        );
        rows.TryGetValue((north.X, north.Y, north.Z), out CellBoxes? row);
        Block there = world.GetBlock(pos);
        string where = BlockLaws.CellName(
          new Vec3i(
            pos.X - principal.X,
            pos.Y - principal.Y,
            pos.Z - principal.Z
          )
        );
        findings.AddRange(
          Cell(world, block, there, pos, row, entityAnswers, where)
        );
      }
      return cells.Length;
    }
    finally
    {
      world.Free(principal, InteractionLaw.SiteReach);
    }
  }

  private static Dictionary<(int, int, int), CellBoxes> Rows(Block block)
  {
    var rows = new Dictionary<(int, int, int), CellBoxes>();
    if (ControlBoxes.PrincipalRow(block) is { } own)
      rows[(0, 0, 0)] = own;
    if (block is IFillerHost host)
      foreach (
        FillerOffset off in StructureFillers.ReadOffsets(host.FillerOffsets)
      )
        if (off.Boxes != null)
          rows[(off.Offset.X, off.Offset.Y, off.Offset.Z)] = off.Boxes;
    return rows;
  }

  private static IEnumerable<string> Cell(
    TestWorld world,
    Block block,
    Block there,
    BlockPos pos,
    CellBoxes? row,
    bool entityAnswers,
    string where
  )
  {
    IBlockAccessor accessor = world.Accessor;
    Cuboidf[] selection = there.GetSelectionBoxes(accessor, pos) ?? [];
    Cuboidf[] collision = there.GetCollisionBoxes(accessor, pos) ?? [];
    string code = block.Code.ToString();

    if (
      row is { Selection.Length: 0 }
      && row.Controls is not { Count: > 0 }
      && row.Doors is not { Count: > 0 }
      && selection.Length > 0
    )
      yield return $"{code} gives a selection box in {where} whose row declares none";

    if (
      row is { Collision.Length: 0 }
      && row.Doors is not { Count: > 0 }
      && !entityAnswers
      && collision.Length > 0
    )
      yield return $"{code} gives a collision box in {where} whose row declares none";

    if (there is BlockStructureFiller)
    {
      if (row == null && collision.Length == 0)
        yield return $"{code} gives no collision box in {where}, which no plan row covers";

      foreach (BlockFacing face in BlockFacing.ALLFACES)
      {
        bool covered = FillerFaces.Solid(accessor, pos, face);
        if (
          there.SideIsSolid(pos, face.Index) != covered
          || there.SideIsSolid(accessor, pos, face.Index) != covered
        )
          yield return $"{code} answers {face.Code} of {where} solid where its collision boxes do not";
        else if (!covered && there.CanAttachBlockAt(accessor, there, pos, face))
          yield return $"{code} lets a block attach to {face.Code} of {where}, which its collision boxes do not cover";
      }
    }

    if (
      there.ParticleCollisionBoxes == null
      && !SameBoxes(there.GetParticleCollisionBoxes(accessor, pos), collision)
    )
      yield return $"{code} gives particles boxes in {where} that differ from its collision boxes";
  }

  private static bool SameBoxes(Cuboidf[]? a, Cuboidf[] b)
  {
    a ??= [];
    return a.Length == b.Length
      && a.Zip(b)
        .All(p =>
          Math.Abs(p.First.X1 - p.Second.X1) <= Match
          && Math.Abs(p.First.Y1 - p.Second.Y1) <= Match
          && Math.Abs(p.First.Z1 - p.Second.Z1) <= Match
          && Math.Abs(p.First.X2 - p.Second.X2) <= Match
          && Math.Abs(p.First.Y2 - p.Second.Y2) <= Match
          && Math.Abs(p.First.Z2 - p.Second.Z2) <= Match
        );
  }
}
#endif
