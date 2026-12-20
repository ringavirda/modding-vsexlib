#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Testing;

/// <summary>The drive law's absolute reference: a shaft stood against each port of a structure, and each port's
/// lip compared with the lip of that shaft as <see cref="TurningPartsRenderer"/> draws it.</summary>
/// <remarks>Two lips of a joint are the two halves of a lap: the half the port draws lies opposite the half the
/// shaft draws about the shaft's axis.</remarks>
internal static partial class DrivePorts
{
  /// <summary>Largest turn, in rad, between a port's lip and the half opposite its shaft's.</summary>
  internal const double Tolerance = 0.05;

  /// <summary>How far from the joint plane along the axis, in blocks, a lip leaf's centre may lie.</summary>
  private const double Reach = 6 / 16.0;

  /// <summary>How far from the axis, in blocks, a lip leaf's centre may lie.</summary>
  private const double Radius = 4 / 16.0;

  /// <summary>Least distance, in blocks, of a lip's centre from the axis that gives it a direction.</summary>
  private const double Least = 1 / 128.0;

  /// <summary>A shaft stood against a port of the structure at <paramref name="Origin"/>.</summary>
  /// <param name="Origin">The structure's principal cell.</param>
  /// <param name="Cell">The structure's cell holding the port.</param>
  /// <param name="Face">The port's face of <paramref name="Cell"/>.</param>
  /// <param name="Shaft">The shaft's server entity, in the cell beside the port.</param>
  internal sealed record Port(
    BlockPos Origin,
    BlockPos Cell,
    BlockFacing Face,
    BlockEntity Shaft
  );

  /// <summary>Stands the shaft <paramref name="shafts"/> names for each port's axis in the empty cell beside
  /// each centre crossing of an "mpshaft" node of the structure at <paramref name="at"/> that leads out of
  /// it.</summary>
  /// <param name="findings">Takes a line, keyed by <paramref name="key"/>, for a shaft code that names no
  /// block or a shaft that stands with no entity.</param>
  /// <returns>The ports a shaft stands against; a port whose cell beside is taken has none.</returns>
  internal static List<Port> Stand(
    TestWorld world,
    BlockPos at,
    System.Func<EnumAxis, AssetLocation> shafts,
    List<string> findings,
    string key
  )
  {
    IBlockAccessor accessor = world.Accessor;
    BlockPos[] cells = [at, .. BlockLaws.FillersOf(world, at)];
    var ports = new List<Port>();
    foreach (BlockPos cell in cells)
    {
      if (
        NetworkMembership.Resolve(accessor, cell, "mpshaft") is not { } member
      )
        continue;
      BlockFacing[] faces =
      [
        .. member
          .Slots(accessor, cell)
          .SelectMany(slot =>
            member.Crossings(accessor, new NodeKey(cell, slot))
          )
          .Where(c => c.Edge == null)
          .Select(c => c.Face)
          .Distinct(),
      ];
      foreach (BlockFacing face in faces)
      {
        BlockPos beside = cell.AddCopy(face);
        if (cells.Any(beside.Equals) || world.GetBlock(beside).Id != 0)
          continue;
        AssetLocation code = shafts(face.Axis);
        if (world.World.GetBlock(code) is not { Id: > 0 } shaft)
        {
          findings.Add($"{key} names no shaft block {code}");
          continue;
        }
        accessor.SetBlock(shaft.BlockId, beside);
        shaft.OnBlockPlaced(world.World, beside, new ItemStack(shaft));
        if (world.GetBlockEntity(beside) is { } entity)
          ports.Add(new Port(at.Copy(), cell.Copy(), face, entity));
        else
          findings.Add(
            $"{key}: the shaft {code} beside {face.Code} has no entity"
          );
      }
    }
    return ports;
  }

  /// <summary>Compares the lip the machine draws at <paramref name="port"/> with the lip the shaft twin
  /// <paramref name="shaft"/> draws there at the run's angle now.</summary>
  /// <param name="animator">The machine twin's animator, posed this frame.</param>
  /// <param name="model">The machine's model matrix without its translation to the camera, from its origin
  /// cell's corner.</param>
  /// <param name="drawnBy">The element paths the machine's mesh holds; null for the whole shape.</param>
  /// <returns>The finding: a lip off the half opposite the shaft's, both halves or none drawn where the shape
  /// has a lip, or a shaft with no lip at the joint. Null when the lips lie opposite or the shape has no lip
  /// at the port.</returns>
  internal static string? Judge(
    TestWorld world,
    AnimatorBase animator,
    float[] model,
    string[]? drawnBy,
    BlockEntity shaft,
    Port port
  )
  {
    Vec3f normal = port.Face.Normalf;
    double[] axis = [normal.X, normal.Y, normal.Z];
    double[] centre =
    [
      port.Cell.X - port.Origin.X + 0.5 + axis[0] / 2,
      port.Cell.Y - port.Origin.Y + 0.5 + axis[1] / 2,
      port.Cell.Z - port.Origin.Z + 0.5 + axis[2] / 2,
    ];
    (double[]? drawn, bool drawsLip) = Direction(
      Machine(animator, model, drawnBy),
      centre,
      axis
    );
    if (drawn == null)
    {
      if (drawsLip)
        return $"draws both lip halves at its {port.Face.Code} port";
      return Direction(Machine(animator, model, null), centre, axis).Any
        ? $"draws no lip at its {port.Face.Code} port, where its shape has one"
        : null;
    }
    if (
      Direction(Shaft(world, shaft, port.Origin), centre, axis)
      is not
      ({ } beside, _)
    )
      return $"stands a shaft at its {port.Face.Code} port that draws no lip half at the joint";
    double turn = Wrap(Angle(drawn, axis) - Angle(beside, axis) - Math.PI);
    return Math.Abs(turn) > Tolerance
      ? $"draws its {port.Face.Code} port's lip {Number(turn)} rad off the half its shaft leaves"
      : null;
  }

  /// <summary>The angle about the port's axis of the lip half the machine draws at <paramref name="port"/> and of the
  /// half the shaft twin <paramref name="shaft"/> draws there, as <see cref="Judge"/> reads them.</summary>
  /// <param name="animator">The machine twin's animator, posed this frame.</param>
  /// <param name="model">The machine's model matrix, as <see cref="Model"/> gives it.</param>
  /// <param name="drawnBy">The element paths the machine's mesh holds; null for the whole shape.</param>
  /// <returns>Each angle in rad in (-pi, pi]; null for a side that draws no single lip half at the joint.</returns>
  internal static (double? Machine, double? Shaft) Angles(
    TestWorld world,
    AnimatorBase animator,
    float[] model,
    string[]? drawnBy,
    BlockEntity shaft,
    Port port
  )
  {
    Vec3f normal = port.Face.Normalf;
    double[] axis = [normal.X, normal.Y, normal.Z];
    double[] centre =
    [
      port.Cell.X - port.Origin.X + 0.5 + axis[0] / 2,
      port.Cell.Y - port.Origin.Y + 0.5 + axis[1] / 2,
      port.Cell.Z - port.Origin.Z + 0.5 + axis[2] / 2,
    ];
    double[]? drawn = Direction(
      Machine(animator, model, drawnBy),
      centre,
      axis
    ).Direction;
    double[]? beside = Direction(
      Shaft(world, shaft, port.Origin),
      centre,
      axis
    ).Direction;
    return (
      drawn == null ? null : Angle(drawn, axis),
      beside == null ? null : Angle(beside, axis)
    );
  }

  /// <summary>The model matrix the twin's animatable renderer draws with, less the translation to the camera:
  /// its custom transform, or the block's turn about the vertical through the cell's centre.</summary>
  internal static float[] Model(BlockEntity twin)
  {
    AnimatableRenderer? renderer =
      twin.GetBehavior<BEBehaviorAnimatable>()?.animUtil?.renderer;
    float[] m = Mat4f.Create();
    if (renderer?.CustomTransform is { } custom)
      return Mat4f.Mul(m, m, custom);
    float turn = renderer?.rotationDeg?.Y ?? twin.Block.Shape.rotateY;
    Mat4f.Translate(m, m, 0.5f, 0f, 0.5f);
    Mat4f.Scale(
      m,
      m,
      renderer?.ScaleX ?? 1f,
      renderer?.ScaleY ?? 1f,
      renderer?.ScaleZ ?? 1f
    );
    Mat4f.RotateY(m, m, turn * GameMath.DEG2RAD);
    Mat4f.Translate(m, m, -0.5f, 0f, -0.5f);
    return m;
  }

  /// <summary>Each lip leaf the animator draws: its centre in blocks from the origin cell's corner and its
  /// volume in cubic voxels.</summary>
  private static IEnumerable<(double[] Centre, double Volume)> Machine(
    AnimatorBase animator,
    float[] model,
    string[]? drawnBy
  )
  {
    float[] joints = animator.TransformationMatrices;
    foreach (
      (ShapeElement leaf, float[] rest) in Leaves(
        animator.RootPoses.Select(p => p.ForElement),
        drawnBy,
        true
      )
    )
    {
      float[] m = Mat4f.Create();
      if (leaf.JointId > 0 && 16 * leaf.JointId + 16 <= joints.Length)
        Mat4f.Mul(
          m,
          model,
          joints[(16 * leaf.JointId)..(16 * leaf.JointId + 16)]
        );
      else
        Mat4f.Mul(m, m, model);
      yield return Placed(Mat4f.Mul(m, m, rest), leaf);
    }
  }

  /// <summary>Each lip leaf the shaft's turning parts draw at their angle now, as
  /// <see cref="Machine"/> gives them.</summary>
  private static IEnumerable<(double[] Centre, double Volume)> Shaft(
    TestWorld world,
    BlockEntity shaft,
    BlockPos origin
  )
  {
    if (
      shaft.GetBehavior<BEBehaviorTurningParts>() is not { } turning
      || ExMeshCache.LoadShape(
        world.ClientApi,
        ExMeshCache.ShapePathOf(shaft.Block)
      )
        is not { } shape
    )
      yield break;
    var offset = new Vec3f(
      shaft.Pos.X - origin.X,
      shaft.Pos.Y - origin.Y,
      shaft.Pos.Z - origin.Z
    );
    var rotation = new Vec3f(
      shaft.Block.Shape.rotateX,
      shaft.Block.Shape.rotateY,
      shaft.Block.Shape.rotateZ
    );
    foreach (TurningInstance instance in turning.Instances)
    {
      float[] m = TurningPartsRenderer.Compose(
        offset,
        rotation,
        instance.Part,
        instance.Theta
      );
      foreach (
        (ShapeElement leaf, float[] rest) in Leaves(
          ExShapeElements.Pruned(shape, instance.Part.Elements).Elements,
          null,
          true
        )
      )
        yield return Placed(Mat4f.Mul(Mat4f.Create(), m, rest), leaf);
    }
  }

  /// <summary>Each leaf the tesselator draws given <paramref name="drawnBy"/>, under an element named for a lap
  /// half when <paramref name="lips"/>, with the product of the local transforms from its root down to it.
  /// </summary>
  internal static IEnumerable<(ShapeElement Leaf, float[] Chain)> Leaves(
    IEnumerable<ShapeElement?> roots,
    string[]? drawnBy,
    bool lips
  )
  {
    var found = new List<(ShapeElement, float[])>();
    void Walk(
      ShapeElement element,
      string[]? selected,
      float[] parent,
      bool lip
    )
    {
      if (!Selects(element.Name ?? "", selected, out string[]? below))
        return;
      float[] rest = Mat4f.Mul(
        Mat4f.Create(),
        parent,
        element.GetLocalTransformMatrix(0)
      );
      lip = lip || LipName().IsMatch(element.Name ?? "");
      if (element.Children is { Length: > 0 } children)
        foreach (ShapeElement child in children)
          Walk(child, below ?? selected, rest, lip);
      else if (lip)
        found.Add((element, rest));
    }
    foreach (ShapeElement? root in roots)
      if (root != null)
        Walk(root, drawnBy, Mat4f.Create(), !lips);
    return found;
  }

  /// <summary>Whether the tesselator draws the element <paramref name="name"/> given the paths
  /// <paramref name="selected"/> at its level, and the paths its children are read against: the first path
  /// naming the element exactly draws it alone, the element with "/*" or a pattern ending in "*" that it starts
  /// with draws it whole, and a path through it passes every path through it on.</summary>
  /// <param name="selected">The paths at this level; null draws everything.</param>
  /// <param name="below">The paths at the children's level; null when they are read against
  /// <paramref name="selected"/> as given.</param>
  private static bool Selects(
    string name,
    string[]? selected,
    out string[]? below
  )
  {
    below = null;
    if (selected == null)
      return true;
    foreach (string path in selected)
    {
      if (path.Length == 0)
        continue;
      if (path == name)
      {
        below = [];
        return true;
      }
      if (
        path == "*"
        || path == name + "/*"
        || (
          path[^1] == '*'
          && name.StartsWith(path[..^1], StringComparison.Ordinal)
        )
      )
      {
        below = ["*"];
        return true;
      }
      if (
        path.IndexOf('/') == name.Length
        && path.StartsWith(name, StringComparison.Ordinal)
      )
      {
        below =
        [
          .. selected
            .SkipWhile(p => p != path)
            .Where(p =>
              p.IndexOf('/') == name.Length
              && p.StartsWith(name, StringComparison.Ordinal)
            )
            .Select(p => p[(name.Length + 1)..]),
        ];
        return true;
      }
    }
    return false;
  }

  /// <summary>The centre of <paramref name="leaf"/> placed by <paramref name="m"/>, in blocks, and its volume in
  /// cubic voxels.</summary>
  internal static (double[] Centre, double Volume) Placed(
    float[] m,
    ShapeElement leaf
  )
  {
    float[] size =
    [
      (float)(leaf.To[0] - leaf.From[0]),
      (float)(leaf.To[1] - leaf.From[1]),
      (float)(leaf.To[2] - leaf.From[2]),
    ];
    float[] at = Mat4f.MulWithVec4(
      m,
      [size[0] / 32f, size[1] / 32f, size[2] / 32f, 1f]
    );
    return (
      [at[0], at[1], at[2]],
      Math.Abs((double)size[0] * size[1] * size[2])
    );
  }

  /// <summary>The volume-weighted centre of the leaves within <see cref="Reach"/> of the joint plane through
  /// <paramref name="centre"/> and <see cref="Radius"/> of the axis through it, less its part along the axis.
  /// </summary>
  /// <returns>The centre, null when no leaf is there or it lies within <see cref="Least"/> of the axis; and
  /// whether any leaf is there.</returns>
  private static (double[]? Direction, bool Any) Direction(
    IEnumerable<(double[] Centre, double Volume)> leaves,
    double[] centre,
    double[] axis
  )
  {
    double[] sum = [0, 0, 0];
    double weight = 0;
    foreach ((double[] at, double volume) in leaves)
    {
      double[] d = [at[0] - centre[0], at[1] - centre[1], at[2] - centre[2]];
      double along = Dot(d, axis);
      double[] across =
      [
        d[0] - along * axis[0],
        d[1] - along * axis[1],
        d[2] - along * axis[2],
      ];
      if (Math.Abs(along) > Reach || Math.Sqrt(Dot(across, across)) > Radius)
        continue;
      for (int i = 0; i < 3; i++)
        sum[i] += volume * across[i];
      weight += volume;
    }
    if (weight <= 0)
      return (null, false);
    double[] direction = [sum[0] / weight, sum[1] / weight, sum[2] / weight];
    return (
      Math.Sqrt(Dot(direction, direction)) < Least ? null : direction,
      true
    );
  }

  /// <summary>The direction's angle about <paramref name="axis"/>, from a fixed axis across it.</summary>
  internal static double Angle(double[] direction, double[] axis)
  {
    double[] u = Across(axis);
    double[] w =
    [
      axis[1] * u[2] - axis[2] * u[1],
      axis[2] * u[0] - axis[0] * u[2],
      axis[0] * u[1] - axis[1] * u[0],
    ];
    return Math.Atan2(Dot(direction, w), Dot(direction, u));
  }

  /// <summary>The fixed direction across <paramref name="axis"/> that <see cref="Angle"/> measures from.</summary>
  internal static double[] Across(double[] axis) =>
    Math.Abs(axis[1]) > 0.5 ? [1, 0, 0] : [0, 1, 0];

  /// <summary>The angle folded to (-pi, pi].</summary>
  internal static double Wrap(double rad) =>
    rad - 2 * Math.PI * Math.Ceiling((rad - Math.PI) / (2 * Math.PI));

  internal static double Dot(double[] a, double[] b) =>
    a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

  internal static string Number(double value) =>
    value.ToString("0.###", CultureInfo.InvariantCulture);

  [GeneratedRegex("Lip[NS]$")]
  private static partial Regex LipName();
}
#endif
