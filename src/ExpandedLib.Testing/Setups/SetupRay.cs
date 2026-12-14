#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>Aims a setup click by ray (setups.md, the <c>aim</c> key): the selection sent is the first box a ray
/// from outside meets, so a box in front of a control blocks it.</summary>
internal static class SetupRay
{
  private const double Reach = 3;
  private const double Tolerance = 1e-6;

  private static readonly BlockFacing[] Order =
  [
    BlockFacing.UP,
    BlockFacing.NORTH,
    BlockFacing.EAST,
    BlockFacing.SOUTH,
    BlockFacing.WEST,
    BlockFacing.DOWN,
  ];

  private static readonly BlockFacing[] EnteredBy =
  [
    BlockFacing.WEST,
    BlockFacing.DOWN,
    BlockFacing.NORTH,
  ];

  private static readonly BlockFacing[] EnteredAgainst =
  [
    BlockFacing.EAST,
    BlockFacing.UP,
    BlockFacing.SOUTH,
  ];

  private sealed record EyeHit(Hit Hit, BlockFacing Face, Vec3d Point);

  private sealed record Hit(
    BlockPos Cell,
    Block Block,
    int Index,
    string? Id,
    double Entry
  );

  /// <summary>The selection of a click on control <paramref name="controlId"/> of the cell
  /// <paramref name="cell"/>, aimed by ray at the box's <paramref name="face"/> side or, with it null, at
  /// each side in turn (up, north, east, south, west, down) until a ray reaches the control.</summary>
  /// <param name="accessor">The accessor the blocks and their selection boxes are read through.</param>
  /// <param name="cell">The cell holding the control.</param>
  /// <param name="controlId">The id the control's box carries.</param>
  /// <param name="face">The only side tried; null tries all six.</param>
  /// <param name="hit">The target point in block units relative to <paramref name="cell"/>; null for the
  /// centre of the side tried.</param>
  /// <exception cref="ArgumentException">The cell has no such control, <paramref name="hit"/> is off its box,
  /// or no side tried reaches it; the message names what each ray hit first.</exception>
  public static BlockSelection Control(
    IBlockAccessor accessor,
    BlockPos cell,
    string controlId,
    BlockFacing? face,
    Vec3d? hit
  )
  {
    BlockSelection own = ControlAim.Selection(
      accessor,
      cell,
      controlId,
      face,
      hit
    );
    Block block = accessor.GetBlock(cell);
    Cuboidf box = block.GetSelectionBoxes(accessor, cell)[
      own.SelectionBoxIndex
    ];
    var seen = new List<string>();
    foreach (BlockFacing side in face != null ? [face] : Order)
    {
      Vec3d target = hit ?? Centre(box, side);
      Hit? first = First(accessor, cell, target, side, controlId);
      if (
        first != null
        && first.Id == controlId
        && (first.Cell.Equals(cell) || first.Block.Code.Equals(block.Code))
      )
        return Selection(first, side, target, cell);
      seen.Add($"{side.Code}: {Describe(first)}");
    }
    throw new ArgumentException(
      $"control \"{controlId}\" of {Name(cell)} is not reached by ray; the first hit from "
        + string.Join("; ", seen)
        + "."
    );
  }

  /// <summary>The selection of a click on the cell <paramref name="cell"/>, aimed by ray at the centre of the
  /// <paramref name="face"/> side of each of its selection boxes in turn until a ray's first hit is a box of
  /// the cell.</summary>
  /// <param name="accessor">The accessor the blocks and their selection boxes are read through.</param>
  /// <param name="cell">The cell clicked.</param>
  /// <param name="face">The side of each box aimed at; null for the top.</param>
  /// <exception cref="ArgumentException">No box's ray reaches the cell; the message names what each ray
  /// hit first.</exception>
  public static BlockSelection Body(
    IBlockAccessor accessor,
    BlockPos cell,
    BlockFacing? face
  )
  {
    BlockFacing side = face ?? BlockFacing.UP;
    Cuboidf[] boxes =
      accessor.GetBlock(cell).GetSelectionBoxes(accessor, cell) ?? [];
    var seen = new List<string>();
    for (int i = 0; i < boxes.Length; i++)
    {
      Vec3d target = Centre(boxes[i], side);
      Hit? first = First(accessor, cell, target, side, null);
      if (first != null && first.Cell.Equals(cell))
        return Selection(first, side, target, cell);
      seen.Add($"box {i}: {Describe(first)}");
    }
    throw new ArgumentException(
      $"{Name(cell)} is not reached by ray from {side.Code}; "
        + (
          boxes.Length == 0
            ? "it has no selection boxes."
            : "the first hit was " + string.Join("; ", seen) + "."
        )
    );
  }

  /// <summary>The selection of a click on control <paramref name="controlId"/> of the cell
  /// <paramref name="cell"/>, aimed by the segment from <paramref name="eye"/> to the target point: the first
  /// box the segment enters, on the side it enters through.</summary>
  /// <param name="accessor">The accessor the blocks and their selection boxes are read through.</param>
  /// <param name="cell">The cell holding the control.</param>
  /// <param name="controlId">The id the control's box carries.</param>
  /// <param name="eye">The player's eye point in block units, in the cell coordinates.</param>
  /// <param name="hit">The target point in block units relative to <paramref name="cell"/>; null for the
  /// centre of the control's box.</param>
  /// <exception cref="ArgumentException">The cell has no such control, <paramref name="hit"/> is off its box,
  /// the segment's first box is not the control, or the entry is farther from the eye than
  /// <see cref="GlobalConstants.DefaultPickingRange"/>; the message names the first hit or the distance.</exception>
  public static BlockSelection ControlFrom(
    IBlockAccessor accessor,
    BlockPos cell,
    string controlId,
    Vec3d eye,
    Vec3d? hit
  )
  {
    BlockSelection own = ControlAim.Selection(
      accessor,
      cell,
      controlId,
      null,
      hit
    );
    Block block = accessor.GetBlock(cell);
    Cuboidf box = block.GetSelectionBoxes(accessor, cell)[
      own.SelectionBoxIndex
    ];
    EyeHit? first = FirstFrom(
      accessor,
      cell,
      eye,
      hit ?? Middle(box),
      controlId
    );
    string? failure;
    if (
      first != null
      && first.Hit.Id == controlId
      && (
        first.Hit.Cell.Equals(cell) || first.Hit.Block.Code.Equals(block.Code)
      )
    )
    {
      failure = PastReach(first);
      if (failure == null)
        return Selection(first);
    }
    else
      failure = "the first hit was " + Describe(first?.Hit);
    throw new ArgumentException(
      $"control \"{controlId}\" of {Name(cell)} is not reached by ray from the eye at {Name(eye)}; {failure}."
    );
  }

  /// <summary>The selection of a click on the cell <paramref name="cell"/>, aimed by the segment from
  /// <paramref name="eye"/> to the centre of each of its selection boxes in turn until the first box a
  /// segment enters is a box of the cell.</summary>
  /// <param name="accessor">The accessor the blocks and their selection boxes are read through.</param>
  /// <param name="cell">The cell clicked.</param>
  /// <param name="eye">The player's eye point in block units, in the cell coordinates.</param>
  /// <exception cref="ArgumentException">No box's segment reaches the cell within
  /// <see cref="GlobalConstants.DefaultPickingRange"/>; the message names what each hit first or the
  /// distance.</exception>
  public static BlockSelection BodyFrom(
    IBlockAccessor accessor,
    BlockPos cell,
    Vec3d eye
  )
  {
    Cuboidf[] boxes =
      accessor.GetBlock(cell).GetSelectionBoxes(accessor, cell) ?? [];
    var seen = new List<string>();
    for (int i = 0; i < boxes.Length; i++)
    {
      EyeHit? first = FirstFrom(accessor, cell, eye, Middle(boxes[i]), null);
      if (first != null && first.Hit.Cell.Equals(cell))
      {
        string? far = PastReach(first);
        if (far == null)
          return Selection(first);
        seen.Add($"box {i}: {far}");
      }
      else
        seen.Add($"box {i}: {Describe(first?.Hit)}");
    }
    throw new ArgumentException(
      $"{Name(cell)} is not reached by ray from the eye at {Name(eye)}; "
        + (
          boxes.Length == 0
            ? "it has no selection boxes."
            : "the first hit was " + string.Join("; ", seen) + "."
        )
    );
  }

  private static Vec3d Middle(Cuboidf box) =>
    new(
      (box.X1 + box.X2) / 2.0,
      (box.Y1 + box.Y2) / 2.0,
      (box.Z1 + box.Z2) / 2.0
    );

  private static string? PastReach(EyeHit hit) =>
    hit.Hit.Entry > GlobalConstants.DefaultPickingRange + Tolerance
      ? $"the entry is {hit.Hit.Entry.ToString("0.00", CultureInfo.InvariantCulture)} blocks from the eye, past the reach of {GlobalConstants.DefaultPickingRange.ToString("0.0#", CultureInfo.InvariantCulture)}"
      : null;

  private static BlockSelection Selection(EyeHit hit) =>
    new()
    {
      Position = hit.Hit.Cell.Copy(),
      Face = hit.Face,
      HitPosition = new Vec3d(
        hit.Point.X - hit.Hit.Cell.X,
        hit.Point.Y - hit.Hit.Cell.Y,
        hit.Point.Z - hit.Hit.Cell.Z
      ),
      SelectionBoxIndex = hit.Hit.Index,
      SelectionBoxId = hit.Hit.Id,
    };

  private static string Name(Vec3d point) =>
    string.Create(
      CultureInfo.InvariantCulture,
      $"({point.X}, {point.Y}, {point.Z})"
    );

  private static EyeHit? FirstFrom(
    IBlockAccessor accessor,
    BlockPos cell,
    Vec3d eye,
    Vec3d target,
    string? preferId
  )
  {
    double[] from = [eye.X, eye.Y, eye.Z];
    double[] to = [cell.X + target.X, cell.Y + target.Y, cell.Z + target.Z];
    double[] d = [to[0] - from[0], to[1] - from[1], to[2] - from[2]];
    double length = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
    int[] low = new int[3];
    int[] high = new int[3];
    for (int k = 0; k < 3; k++)
    {
      low[k] = (int)Math.Floor(Math.Min(from[k], to[k])) - 1;
      high[k] = (int)Math.Floor(Math.Max(from[k], to[k])) + 1;
    }
    EyeHit? best = null;
    var pos = new BlockPos();
    for (int x = low[0]; x <= high[0]; x++)
    for (int y = low[1]; y <= high[1]; y++)
    for (int z = low[2]; z <= high[2]; z++)
    {
      pos.Set(x, y, z);
      Block block = accessor.GetBlock(pos);
      if (block.BlockId == 0)
        continue;
      Cuboidf[] boxes = block.GetSelectionBoxes(accessor, pos) ?? [];
      for (int i = 0; i < boxes.Length; i++)
      {
        double[] min = [boxes[i].X1 + x, boxes[i].Y1 + y, boxes[i].Z1 + z];
        double[] max = [boxes[i].X2 + x, boxes[i].Y2 + y, boxes[i].Z2 + z];
        double near = double.NegativeInfinity;
        double far = double.PositiveInfinity;
        int axis = 0;
        bool missed = false;
        for (int k = 0; k < 3 && !missed; k++)
        {
          if (Math.Abs(d[k]) < 1e-12)
          {
            missed =
              from[k] < min[k] - Tolerance || from[k] > max[k] + Tolerance;
            continue;
          }
          double t1 = (min[k] - from[k]) / d[k];
          double t2 = (max[k] - from[k]) / d[k];
          if (Math.Min(t1, t2) > near)
          {
            near = Math.Min(t1, t2);
            axis = k;
          }
          far = Math.Min(far, Math.Max(t1, t2));
        }
        if (missed || near > far + Tolerance || far < 0 || near > 1 + Tolerance)
          continue;
        double t = Math.Max(near, 0);
        double entry = t * length;
        string? id = (boxes[i] as CuboidfWithId)?.Id;
        bool wins =
          best == null
          || entry < best.Hit.Entry - Tolerance
          || (
            Math.Abs(entry - best.Hit.Entry) <= Tolerance
            && (
              preferId != null
                ? id == preferId && best.Hit.Id != preferId
                : pos.Equals(cell) && !best.Hit.Cell.Equals(cell)
            )
          );
        if (!wins)
          continue;
        BlockFacing face = d[axis] > 0 ? EnteredBy[axis] : EnteredAgainst[axis];
        best = new EyeHit(
          new Hit(pos.Copy(), block, i, id, entry),
          face,
          new Vec3d(from[0] + d[0] * t, from[1] + d[1] * t, from[2] + d[2] * t)
        );
      }
    }
    return best;
  }

  private static Vec3d Centre(Cuboidf box, BlockFacing side)
  {
    Vec3i n = side.Normali;
    return new Vec3d(
      n.X > 0 ? box.X2
        : n.X < 0 ? box.X1
        : (box.X1 + box.X2) / 2.0,
      n.Y > 0 ? box.Y2
        : n.Y < 0 ? box.Y1
        : (box.Y1 + box.Y2) / 2.0,
      n.Z > 0 ? box.Z2
        : n.Z < 0 ? box.Z1
        : (box.Z1 + box.Z2) / 2.0
    );
  }

  private static BlockSelection Selection(
    Hit hit,
    BlockFacing side,
    Vec3d target,
    BlockPos cell
  )
  {
    return new BlockSelection
    {
      Position = hit.Cell.Copy(),
      Face = side,
      HitPosition = Point(hit, side, target, cell),
      SelectionBoxIndex = hit.Index,
      SelectionBoxId = hit.Id,
    };
  }

  private static Vec3d Point(
    Hit hit,
    BlockFacing side,
    Vec3d target,
    BlockPos cell
  )
  {
    Vec3i n = side.Normali;
    double back = Reach - hit.Entry;
    return new Vec3d(
      target.X + cell.X - hit.Cell.X + n.X * back,
      target.Y + cell.Y - hit.Cell.Y + n.Y * back,
      target.Z + cell.Z - hit.Cell.Z + n.Z * back
    );
  }

  private static string Describe(Hit? hit) =>
    hit == null
      ? "nothing"
      : $"{hit.Id ?? "body"} of {Name(hit.Cell)} ({hit.Block.Code})";

  private static string Name(BlockPos cell) =>
    $"({cell.X}, {cell.Y}, {cell.Z})";

  private static Hit? First(
    IBlockAccessor accessor,
    BlockPos cell,
    Vec3d target,
    BlockFacing side,
    string? preferId
  )
  {
    Vec3i n = side.Normali;
    double[] start =
    [
      cell.X + target.X + n.X * Reach,
      cell.Y + target.Y + n.Y * Reach,
      cell.Z + target.Z + n.Z * Reach,
    ];
    int[] normal = [n.X, n.Y, n.Z];
    int axis =
      n.X != 0 ? 0
      : n.Y != 0 ? 1
      : 2;
    int sign = normal[axis];
    double[] end = [start[0], start[1], start[2]];
    end[axis] -= sign * Reach;
    int[] low = new int[3];
    int[] high = new int[3];
    for (int k = 0; k < 3; k++)
    {
      low[k] = (int)Math.Floor(Math.Min(start[k], end[k])) - 1;
      high[k] = (int)Math.Floor(Math.Max(start[k], end[k])) + 1;
    }
    Hit? best = null;
    var pos = new BlockPos();
    for (int x = low[0]; x <= high[0]; x++)
    for (int y = low[1]; y <= high[1]; y++)
    for (int z = low[2]; z <= high[2]; z++)
    {
      pos.Set(x, y, z);
      Block block = accessor.GetBlock(pos);
      if (block.BlockId == 0)
        continue;
      Cuboidf[] boxes = block.GetSelectionBoxes(accessor, pos) ?? [];
      for (int i = 0; i < boxes.Length; i++)
      {
        double[] min = [boxes[i].X1 + x, boxes[i].Y1 + y, boxes[i].Z1 + z];
        double[] max = [boxes[i].X2 + x, boxes[i].Y2 + y, boxes[i].Z2 + z];
        bool aligned = true;
        for (int k = 0; k < 3 && aligned; k++)
          if (k != axis)
            aligned =
              start[k] >= min[k] - Tolerance && start[k] <= max[k] + Tolerance;
        if (!aligned)
          continue;
        double near =
          sign > 0 ? start[axis] - max[axis] : min[axis] - start[axis];
        double far =
          sign > 0 ? start[axis] - min[axis] : max[axis] - start[axis];
        if (far <= 0)
          continue;
        double entry = Math.Max(near, 0);
        if (entry > Reach + Tolerance)
          continue;
        string? id = (boxes[i] as CuboidfWithId)?.Id;
        bool wins =
          best == null
          || entry < best.Entry - Tolerance
          || (
            Math.Abs(entry - best.Entry) <= Tolerance
            && (
              preferId != null
                ? id == preferId && best.Id != preferId
                : pos.Equals(cell) && !best.Cell.Equals(cell)
            )
          );
        if (wins)
          best = new Hit(pos.Copy(), block, i, id, entry);
      }
    }
    return best;
  }
}
#endif
