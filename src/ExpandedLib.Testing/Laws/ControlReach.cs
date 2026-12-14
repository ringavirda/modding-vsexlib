#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>Every control box and door leaf box of a block can be clicked: in each control state, a ray
/// cast from outside at the centre of one of its six faces, along the face's outward normal, meets that
/// box before any other control's or the body's. The ray walks the cells along its axis as the game's
/// selection walk does: in each cell only the boxes that cell carries are tried, a reach box in the cell
/// it reaches into, and the walk stops at the first cell with a hit.</summary>
internal static class ControlReach
{
  private const double Distance = 3.0;
  private const double Tolerance = 1e-5;

  private sealed record Placed(
    string Cell,
    string? Id,
    Cuboidf Box,
    Vec3i Walk,
    bool Reaching
  );

  private static readonly Vec3i[] Normals =
  [
    new(1, 0, 0),
    new(-1, 0, 0),
    new(0, 1, 0),
    new(0, -1, 0),
    new(0, 0, 1),
    new(0, 0, -1),
  ];

  /// <summary>Composes every cell of <paramref name="block"/> in north orientation, at its offset from the
  /// principal, in the states <c>placed</c> (controls with a stage above 0 hidden, the structure unbuilt),
  /// <c>all open</c> and each door open alone (every control composed, staged ones included), and tests every id-carrying box that is not a tracked control's.</summary>
  /// <returns>One finding per unreachable box and state, naming the cell, the state, the control id and the
  /// boxes its face centres hit first (none when the rays pass it by).</returns>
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

    foreach ((string state, System.Func<string, ControlState> of) in states)
    {
      List<Placed> boxes = Compose(cells, of);
      foreach (Placed target in boxes)
      {
        if (target.Id == null || tracked.Contains(target.Id))
          continue;
        List<Placed> blockers = [];
        bool reached = false;
        foreach (Vec3i normal in Normals)
        {
          Placed? first = FirstHit(boxes, target, normal);
          if (first != null && first.Id == target.Id)
          {
            reached = true;
            break;
          }
          if (first != null && !blockers.Contains(first))
            blockers.Add(first);
        }
        if (!reached)
          yield return $"{block.Code} control {target.Id} in {target.Cell} {Describe(target.Box)} cannot be reached in state {state}: its faces hit "
            + string.Join(
              ", ",
              blockers.Select(b =>
                $"{b.Id ?? "body"} in {b.Cell} {Describe(b.Box)}"
              )
            );
      }
    }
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
              : new Vec3i(at.X + reach.X, at.Y + reach.Y, at.Z + reach.Z),
            reach != null
          )
        );
      }
    }
    return all;
  }

  private static Placed? FirstHit(
    List<Placed> boxes,
    Placed target,
    Vec3i normal
  )
  {
    Cuboidf t = target.Box;
    double[] centre = [(t.X1 + t.X2) / 2, (t.Y1 + t.Y2) / 2, (t.Z1 + t.Z2) / 2];
    int axis =
      normal.X != 0 ? 0
      : normal.Y != 0 ? 1
      : 2;
    int sign = normal.X + normal.Y + normal.Z;
    double face = sign > 0 ? Max(t, axis) : Min(t, axis);
    double origin = face + sign * Distance;

    int step = -sign;
    Placed? best = null;
    double bestAt = 0;
    int bestCell = 0;
    foreach (Placed other in boxes)
    {
      if (
        other.Walk.X != CellOf(centre[0], axis, 0, other.Walk.X)
        || other.Walk.Y != CellOf(centre[1], axis, 1, other.Walk.Y)
        || other.Walk.Z != CellOf(centre[2], axis, 2, other.Walk.Z)
      )
        continue;
      bool aligned = true;
      for (int a = 0; a < 3 && aligned; a++)
        if (a != axis)
          aligned =
            centre[a] > Min(other.Box, a) + Tolerance
            && centre[a] < Max(other.Box, a) - Tolerance;
      if (!aligned)
        continue;
      double near =
        sign > 0
          ? origin - Max(other.Box, axis)
          : Min(other.Box, axis) - origin;
      double far =
        sign > 0
          ? origin - Min(other.Box, axis)
          : Max(other.Box, axis) - origin;
      if (far <= 0)
        continue;
      near = Math.Max(near, 0);
      if (near >= Distance - Tolerance && !ReferenceEquals(other, target))
        continue;
      int cell =
        axis == 0 ? other.Walk.X
        : axis == 1 ? other.Walk.Y
        : other.Walk.Z;
      int order = (cell - bestCell) * step;
      bool nearer = best == null || order < 0 || (order == 0 && near < bestAt);
      if (nearer)
      {
        best = other;
        bestAt = near;
        bestCell = cell;
      }
    }
    return best;
  }

  private static int CellOf(double centre, int axis, int a, int own) =>
    a == axis ? own : (int)Math.Floor(centre);

  private static double Min(Cuboidf b, int axis) =>
    axis == 0 ? b.X1
    : axis == 1 ? b.Y1
    : b.Z1;

  private static double Max(Cuboidf b, int axis) =>
    axis == 0 ? b.X2
    : axis == 1 ? b.Y2
    : b.Z2;

  private static string Describe(Cuboidf b) =>
    FormattableString.Invariant(
      $"[{b.X1:0.###}, {b.Y1:0.###}, {b.Z1:0.###} - {b.X2:0.###}, {b.Y2:0.###}, {b.Z2:0.###}]"
    );
}
#endif
