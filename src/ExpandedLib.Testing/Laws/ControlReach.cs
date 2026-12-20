#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>Every control box and door leaf box of a block can be clicked by a player: in each control state, from some
/// standing place round the block, a look at a point of the box meets that control before any other control or the body.
/// The look walks the cells along its ray as the game's selection walk does: in each cell only the boxes that cell
/// carries are tried, a reach box in the cell it reaches into, and the walk stops at the first cell with a hit.</summary>
/// <remarks>A standing place is the middle of a cell column, its feet on a whole level from the block's lowest cell to
/// the top of its highest, where a standing player meets no box of the block. The eye is at the standing or the
/// sneaking height and reaches the game's picking range. A point counts only when the looks
/// <see cref="Spread"/> beside it, to both sides, above and below, meet the control too. A box a shut door covers is
/// reached when it is with that door open. A control of kind <c>part</c> is hit as the body: one of its boxes in one
/// state is enough.</remarks>
internal static class ControlReach
{
  private const double EyeHeight = 1.7;
  private const double SneakingShare = 0.8;
  private const double PlayerHalfWidth = 0.3;
  private const double PlayerHeight = 1.85;

  /// <summary>How far, in blocks, an aim may be off the point and still meet the control.</summary>
  private const double Spread = 0.02;

  /// <summary>Points cast at along each side of a face.</summary>
  private const int Points = 4;

  private const int BlockersNamed = 4;
  private const double Tolerance = 1e-5;

  private sealed record Placed(
    string Cell,
    string? Id,
    Cuboidf Box,
    Vec3i Walk
  );

  /// <summary>Composes every cell of <paramref name="block"/> in north orientation, at its offset from the
  /// principal, in the states <c>placed</c> (controls with a stage above 0 hidden, the structure unbuilt),
  /// <c>all open</c> and each door open alone (every control composed, staged ones included), and tests every id-carrying box that is not a tracked control's.</summary>
  /// <returns>One finding per unreachable box and state, and one per part no look meets in any state, naming the cell,
  /// the state, the control id and the boxes most looks at it meet first, at most <see cref="BlockersNamed"/>.</returns>
  internal static IEnumerable<string> Findings(Block block)
  {
    IReadOnlyList<BlockControl> table = BlockControls.Of(block);
    HashSet<string> hidden =
    [
      .. table.Where(c => c.Stage > 0).Select(c => c.Id),
    ];
    HashSet<string> tracked =
    [
      .. table.Where(c => c.Track != null).Select(c => c.Id),
    ];
    List<(string Label, Vec3i At, CellBoxes? Boxes, Cuboidf[]? Body)> cells =
      Cells(block);
    string[] doors =
    [
      .. cells
        .SelectMany(c => c.Boxes?.Doors ?? [])
        .Select(d => d.Control)
        .Distinct(),
    ];

    var states = new List<(string Name, System.Func<string, ControlState> Of)>
    {
      (
        "placed",
        id => hidden.Contains(id) ? ControlState.Hidden : ControlState.Shown
      ),
      ("all open", id => ControlState.Open),
    };
    foreach (string door in doors)
      states.Add(
        (
          $"{door} open",
          id => id == door ? ControlState.Open : ControlState.Shown
        )
      );

    HashSet<string> parts =
    [
      .. table.Where(c => c.Kind == BlockControls.PartKind).Select(c => c.Id),
    ];
    var met = new HashSet<string>();
    var unmet = new Dictionary<string, (Placed Box, List<Placed> Blockers)>();

    foreach ((string state, System.Func<string, ControlState> of) in states)
    {
      List<Placed> boxes = Compose(cells, of);
      List<Vec3d> eyes = Eyes(cells, boxes);
      foreach (Placed target in boxes)
      {
        if (
          target.Id == null
          || tracked.Contains(target.Id)
          || met.Contains(target.Id)
        )
          continue;
        bool reached = Reached(boxes, eyes, target, out List<Placed> blockers);
        if (parts.Contains(target.Id))
        {
          if (reached)
            met.Add(target.Id);
          else
            unmet.TryAdd(target.Id, (target, blockers));
        }
        else if (!reached && !BehindADoor(cells, doors, of, target))
          yield return Unreached(block, target, $"state {state}", blockers);
      }
    }
    foreach ((string id, (Placed box, List<Placed> blockers)) in unmet)
      if (!met.Contains(id))
        yield return Unreached(block, box, "any state", blockers);
  }

  private static string Unreached(
    Block block,
    Placed target,
    string state,
    List<Placed> blockers
  ) =>
    $"{block.Code} control {target.Id} in {target.Cell} {Describe(target.Box)} cannot be reached in {state}: a player's aim meets "
    + (
      blockers.Count == 0
        ? "nothing"
        : string.Join(
          ", ",
          blockers.Select(b =>
            $"{b.Id ?? "body"} in {b.Cell} {Describe(b.Box)}"
          )
        )
    );

  // Whether opening one more door that is shut in the state brings the box within reach.
  private static bool BehindADoor(
    List<(string Label, Vec3i At, CellBoxes? Boxes, Cuboidf[]? Body)> cells,
    string[] doors,
    System.Func<string, ControlState> of,
    Placed target
  )
  {
    foreach (string door in doors)
    {
      if (door == target.Id || of(door) != ControlState.Shown)
        continue;
      List<Placed> boxes = Compose(
        cells,
        id => id == door ? ControlState.Open : of(id)
      );
      if (
        boxes.Find(b =>
          b.Id == target.Id && b.Cell == target.Cell && b.Box.Equals(target.Box)
        )
          is { } bared
        && Reached(boxes, Eyes(cells, boxes), bared, out _)
      )
        return true;
    }
    return false;
  }

  private static List<(
    string Label,
    Vec3i At,
    CellBoxes? Boxes,
    Cuboidf[]? Body
  )> Cells(Block block)
  {
    var cells = new List<(string, Vec3i, CellBoxes?, Cuboidf[]?)>();
    CellBoxes? principal = ControlBoxes.PrincipalRow(block);
    cells.Add(
      (
        "principal",
        new Vec3i(0, 0, 0),
        principal,
        principal == null ? block.SelectionBoxes : null
      )
    );
    if (block is IFillerHost host)
      foreach (
        FillerOffset cell in StructureFillers.ReadOffsets(host.FillerOffsets)
      )
        cells.Add(
          (
            $"({cell.Offset.X}, {cell.Offset.Y}, {cell.Offset.Z})",
            cell.Offset,
            cell.Boxes,
            cell.CollisionBoxes
          )
        );
    return cells;
  }

  private static List<Placed> Compose(
    List<(string Label, Vec3i At, CellBoxes? Boxes, Cuboidf[]? Body)> cells,
    System.Func<string, ControlState> state
  )
  {
    var all = new List<Placed>();
    foreach (
      (string label, Vec3i at, CellBoxes? boxes, Cuboidf[]? body) in cells
    )
    {
      Cuboidf[] selection =
        boxes != null
          ? ControlBoxes.Compose(boxes.Turned(0), state).Selection
          : ControlBoxes.BodyBox(body ?? [new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)]);
      foreach (Cuboidf box in selection)
      {
        var reach = (box as ReachBox)?.Reach;
        all.Add(
          new Placed(
            label,
            (box as CuboidfWithId)?.Id,
            box.Clone().Translate(at.X, at.Y, at.Z),
            reach == null
              ? at
              : new Vec3i(at.X + reach.X, at.Y + reach.Y, at.Z + reach.Z)
          )
        );
      }
    }
    return all;
  }

  private static List<Vec3d> Eyes(
    List<(string Label, Vec3i At, CellBoxes? Boxes, Cuboidf[]? Body)> cells,
    List<Placed> boxes
  )
  {
    int range = (int)Math.Ceiling(GlobalConstants.DefaultPickingRange);
    var eyes = new List<Vec3d>();
    int top = cells.Max(c => c.At.Y) + 1;
    for (int y = cells.Min(c => c.At.Y); y <= top; y++)
    for (
      int x = cells.Min(c => c.At.X) - range;
      x <= cells.Max(c => c.At.X) + range;
      x++
    )
    for (
      int z = cells.Min(c => c.At.Z) - range;
      z <= cells.Max(c => c.At.Z) + range;
      z++
    )
      foreach (double share in new[] { 1.0, SneakingShare })
        if (!Standing(boxes, x + 0.5, y, z + 0.5, PlayerHeight * share))
          eyes.Add(new Vec3d(x + 0.5, y + EyeHeight * share, z + 0.5));
    return eyes;
  }

  // Whether a player with the feet at the point would stand in a box.
  private static bool Standing(
    List<Placed> boxes,
    double x,
    double y,
    double z,
    double height
  ) =>
    boxes.Any(b =>
      b.Box.X1 < x + PlayerHalfWidth
      && b.Box.X2 > x - PlayerHalfWidth
      && b.Box.Z1 < z + PlayerHalfWidth
      && b.Box.Z2 > z - PlayerHalfWidth
      && b.Box.Y1 < y + height
      && b.Box.Y2 > y
    );

  private static bool Reached(
    List<Placed> boxes,
    List<Vec3d> eyes,
    Placed target,
    out List<Placed> blockers
  )
  {
    var met = new Dictionary<Placed, int>(ReferenceEqualityComparer.Instance);
    List<(Vec3d At, int Axis, int Sign)> points = Surface(target.Box);
    var middle = new Vec3d(
      (target.Box.X1 + target.Box.X2) / 2,
      (target.Box.Y1 + target.Box.Y2) / 2,
      (target.Box.Z1 + target.Box.Z2) / 2
    );
    foreach (Vec3d eye in eyes.OrderBy(e => e.SquareDistanceTo(middle)))
    foreach ((Vec3d at, int axis, int sign) in points)
    {
      if ((eye[axis] - at[axis]) * sign <= 0)
        continue;
      Vec3d look = at.SubCopy(eye);
      if (look.Length() > GlobalConstants.DefaultPickingRange)
        continue;
      look.Normalize();
      Placed? first = FirstHit(boxes, eye, look);
      if (first != null && first.Id != target.Id)
        met[first] = met.GetValueOrDefault(first) + 1;
      else if (
        first != null
        && Beside(look)
          .All(side =>
            FirstHit(boxes, eye, at.AddCopy(side).Sub(eye).Normalize())?.Id
            == target.Id
          )
      )
      {
        blockers = [];
        return true;
      }
    }
    blockers =
    [
      .. met.OrderByDescending(m => m.Value)
        .Take(BlockersNamed)
        .Select(m => m.Key),
    ];
    return false;
  }

  private static List<(Vec3d At, int Axis, int Sign)> Surface(Cuboidf box)
  {
    double[] low = [box.X1, box.Y1, box.Z1];
    double[] high = [box.X2, box.Y2, box.Z2];
    var points = new List<(Vec3d, int, int)>();
    for (int axis = 0; axis < 3; axis++)
      foreach (int sign in new[] { 1, -1 })
        for (int i = 0; i < Points; i++)
        for (int j = 0; j < Points; j++)
        {
          int u = (axis + 1) % 3,
            v = (axis + 2) % 3;
          double[] at = new double[3];
          at[axis] = sign > 0 ? high[axis] : low[axis];
          at[u] = low[u] + (high[u] - low[u]) * (i + 0.5) / Points;
          at[v] = low[v] + (high[v] - low[v]) * (j + 0.5) / Points;
          points.Add((new Vec3d(at[0], at[1], at[2]), axis, sign));
        }
    return points;
  }

  private static Vec3d[] Beside(Vec3d look)
  {
    Vec3d side =
      Math.Abs(look.Y) > 0.99
        ? new Vec3d(1, 0, 0)
        : new Vec3d(look.Z, 0, -look.X).Normalize();
    Vec3d up = side.Cross(look).Normalize();
    return
    [
      side.Clone().Mul(Spread),
      side.Clone().Mul(-Spread),
      up.Clone().Mul(Spread),
      up.Clone().Mul(-Spread),
    ];
  }

  private static Placed? FirstHit(List<Placed> boxes, Vec3d eye, Vec3d look)
  {
    Placed? best = null;
    double bestCell = 0,
      bestAt = 0;
    foreach (Placed other in boxes)
    {
      Cuboidf b = other.Box;
      double? at = Entry(eye, look, b.X1, b.Y1, b.Z1, b.X2, b.Y2, b.Z2);
      if (
        at is not { } hit
        || hit < 0
        || hit > GlobalConstants.DefaultPickingRange
      )
        continue;
      Vec3i w = other.Walk;
      double? cell = Entry(eye, look, w.X, w.Y, w.Z, w.X + 1, w.Y + 1, w.Z + 1);
      if (
        cell is not { } entered
        || entered > GlobalConstants.DefaultPickingRange
      )
        continue;
      if (
        best == null
        || entered < bestCell - Tolerance
        || (entered < bestCell + Tolerance && hit < bestAt)
      )
      {
        best = other;
        bestCell = entered;
        bestAt = hit;
      }
    }
    return best;
  }

  // The distance at which the ray enters the box, below 0 when the eye is inside it, null when the ray misses it
  // or it lies behind.
  private static double? Entry(
    Vec3d eye,
    Vec3d look,
    double x1,
    double y1,
    double z1,
    double x2,
    double y2,
    double z2
  )
  {
    double near = double.NegativeInfinity,
      far = double.PositiveInfinity;
    if (
      !Slab(eye.X, look.X, x1, x2, ref near, ref far)
      || !Slab(eye.Y, look.Y, y1, y2, ref near, ref far)
      || !Slab(eye.Z, look.Z, z1, z2, ref near, ref far)
      || far < 0
    )
      return null;
    return near;
  }

  private static bool Slab(
    double eye,
    double look,
    double low,
    double high,
    ref double near,
    ref double far
  )
  {
    if (Math.Abs(look) < Tolerance)
      return eye > low && eye < high;
    double a = (low - eye) / look,
      b = (high - eye) / look;
    near = Math.Max(near, Math.Min(a, b));
    far = Math.Min(far, Math.Max(a, b));
    return near <= far;
  }

  private static string Describe(Cuboidf b) =>
    FormattableString.Invariant(
      $"[{b.X1:0.###}, {b.Y1:0.###}, {b.Z1:0.###} - {b.X2:0.###}, {b.Y2:0.###}, {b.Z2:0.###}]"
    );
}
#endif
