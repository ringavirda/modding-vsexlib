#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A block stood up with every construction stage built, and the selection boxes of its
/// cells aimed one by one, as the help and readings laws read them.</summary>
internal static class BuiltStructure
{
  /// <summary>One selection box of one cell of a built structure.</summary>
  /// <param name="Cell">The cell the box belongs to.</param>
  /// <param name="Index">The box's index among the cell's selection boxes.</param>
  /// <param name="Extent">The box, in block units relative to its cell.</param>
  /// <param name="Id">The control id the box carries; null for a box with none.</param>
  internal sealed record BoxAt(
    BlockPos Cell,
    int Index,
    Cuboidf Extent,
    string? Id
  )
  {
    /// <summary>What a finding calls the box: its control, or its index.</summary>
    internal string Name(BlockPos principal) =>
      (Id == null ? $"box {Index}" : $"control {Id}")
      + $" in {BlockLaws.CellName(new Vec3i(Cell.X - principal.X, Cell.Y - principal.Y, Cell.Z - principal.Z))}";
  }

  /// <summary>Stands <paramref name="block"/> up at <paramref name="site"/> as
  /// <see cref="InteractionLaw.StandUp"/> does, then marks every stage of its construction built and
  /// reloads it.</summary>
  /// <returns>The case; null when the placement threw or logged, or the reload did.</returns>
  internal static BlockLaws.EntityCase? Stand(
    TestWorld world,
    Block block,
    BlockPos site,
    Block solid
  )
  {
    BlockLaws.EntityCase? step = InteractionLaw.StandUp(
      world,
      block,
      site,
      solid,
      null,
      null
    );
    if (step?.Entity?.GetBehavior<ExRightClickConstructable>() is not { } built)
      return step;
    if (
      ReflectionHelpers.GetField(built, "rcc") is ExRightClickConstruction rcc
    )
    {
      rcc.CurrentCompletedStage = rcc.Stages.Length - 1;
      return step.Reload(judged: false) ? step : null;
    }
    return step;
  }

  /// <summary>Every selection box of every cell of <paramref name="step"/>, the principal's cell
  /// first; a cell that declares none is a box with no id over its whole cube.</summary>
  internal static List<BoxAt> Boxes(TestWorld world, BlockLaws.EntityCase step)
  {
    var boxes = new List<BoxAt>();
    foreach (BlockPos cell in InteractionLaw.Cells(world, step))
    {
      Cuboidf[] selection =
        world.GetBlock(cell).GetSelectionBoxes(world.Accessor, cell) ?? [];
      if (selection.Length == 0)
        boxes.Add(
          new BoxAt(cell, 0, new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f), null)
        );
      for (int i = 0; i < selection.Length; i++)
        boxes.Add(
          new BoxAt(cell, i, selection[i], (selection[i] as CuboidfWithId)?.Id)
        );
    }
    return boxes;
  }

  /// <summary>The selection that aims at <paramref name="box"/> on its <paramref name="face"/>
  /// side, at that side's centre.</summary>
  internal static BlockSelection Aim(BoxAt box, BlockFacing face)
  {
    Cuboidf b = box.Extent;
    return new BlockSelection
    {
      Position = box.Cell.Copy(),
      Face = face,
      HitPosition = new Vec3d(
        Side(face.Normali.X, b.X1, b.X2),
        Side(face.Normali.Y, b.Y1, b.Y2),
        Side(face.Normali.Z, b.Z1, b.Z2)
      ),
      SelectionBoxIndex = box.Index,
      SelectionBoxId = box.Id,
    };
  }

  private static double Side(int normal, float low, float high) =>
    normal > 0 ? high
    : normal < 0 ? low
    : (low + high) / 2.0;
}
#endif
