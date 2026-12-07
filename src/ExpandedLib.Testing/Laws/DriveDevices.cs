#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>The drive law over a block drawn from a vanilla mechanical network: the shaft its animator draws at a
/// port of a <see cref="BEBehaviorMPBase"/> of its structure turns as vanilla draws an axle in that cell, by the
/// device's <see cref="BEBehaviorMPBase.AngleRad"/> about its <see cref="BEBehaviorMPBase.AxisSign"/>.</summary>
internal static class DriveDevices
{
  /// <summary>Largest turn, in rad, between the drawn shaft and the axle vanilla draws.</summary>
  private const double Tolerance = 0.05;

  /// <summary>How far from the port plane along the axis, in blocks, a shaft leaf's centre may lie.</summary>
  private const double Reach = 6 / 16.0;

  /// <summary>How far from the axis, in blocks, a shaft leaf's centre may lie.</summary>
  private const double Radius = 4 / 16.0;

  /// <summary>How far, in blocks, a shaft leaf's joint may carry the axis through the end's centre off it.
  /// </summary>
  private const double Drift = 1 / 32.0;

  /// <summary>The entities of the structure <paramref name="server"/> heads, itself first, that carry a
  /// <see cref="BEBehaviorMPBase"/>.</summary>
  internal static BlockEntity[] Hosts(TestWorld world, BlockEntity server) =>
    [
      .. new[] { server.Pos }
        .Concat(BlockLaws.FillersOf(world, server.Pos))
        .Select(world.GetBlockEntity)
        .OfType<BlockEntity>()
        .Where(be => be.GetBehavior<BEBehaviorMPBase>() != null)
        .Distinct(),
    ];

  /// <summary>Walks a twin of <paramref name="server"/> along <paramref name="legs"/> from
  /// <paramref name="start"/> on a network bound to every device twin of its structure, once propagating along
  /// each device's axis and once against it, and at each leg's end compares the shaft drawn at each end of each
  /// device's cell with the turn vanilla draws there.</summary>
  /// <remarks>A device end where the animator draws no leaf on a joint near the axis is not judged. The network
  /// turns at each leg's speed taken whole: a vanilla network turns one way and propagation reverses it.</remarks>
  /// <param name="hosts">The structure's device entities, from <see cref="Hosts"/>.</param>
  /// <param name="code">The key each finding starts with.</param>
  /// <param name="legs">Each leg's speed in rad/s, frame time in seconds and frames.</param>
  /// <param name="start">The network's angle when the walk starts, in rad.</param>
  /// <returns>The leaves judged, by name, and one finding per device end and direction drawn off.</returns>
  internal static DriveLaw.Walked Judge(
    TestWorld world,
    BlockEntity server,
    BlockEntity[] hosts,
    string code,
    IReadOnlyList<(float Speed, float Dt, int Frames)> legs,
    double start
  )
  {
    BlockEntity[] servers =
    [
      server,
      .. hosts.Where(h => !ReferenceEquals(h, server)),
    ];
    var judged = new SortedSet<string>(StringComparer.Ordinal);
    var findings = new List<string>();
    var off = new HashSet<string>();
    var shown = new HashSet<BlockPos>();
    foreach (bool back in new[] { false, true })
    {
      ClientTwin[] twins = ClientTwin.Stand(world, servers);
      try
      {
        MechanicalNetwork network = MechPower.Network(0f);
        network.AngleRad = (float)start;
        BEBehaviorMPBase[] devices =
        [
          .. twins
            .Select(t => t.Twin.GetBehavior<BEBehaviorMPBase>())
            .OfType<BEBehaviorMPBase>(),
        ];
        foreach (BEBehaviorMPBase device in devices)
        {
          ReflectionHelpers.SetField(device, "network", network);
          if (Axis(device) is { } axis)
            ReflectionHelpers.SetField(
              device,
              "propagationDir",
              BlockFacing.FromNormal(
                new Vec3i(
                  (int)axis[0] * (back ? -1 : 1),
                  (int)axis[1] * (back ? -1 : 1),
                  (int)axis[2] * (back ? -1 : 1)
                )
              )
            );
        }
        ClientTwin main = twins[0];
        for (int i = 0; i < 4; i++)
          world.StepTwinFrame(main.Twin, 1f / 60f);
        foreach ((float speed, float dt, int frames) in legs)
        {
          network.Speed = Math.Abs(speed);
          for (int i = 0; i < frames; i++)
          {
            network.AngleRad += Math.Abs(speed) * dt;
            world.StepTwinFrame(main.Twin, dt);
          }
          if (main.Animator is not { } animator)
            continue;
          float[] model = DrivePorts.Model(main.Twin);
          string[]? drawnBy = main
            .Twin.GetBehavior<BEBehaviorAnimatable>()
            ?.animUtil
            is { } util
            ? ConstructedAnimator.DrawnBy(util)
            : null;
          foreach (BEBehaviorMPBase device in devices)
          foreach (int end in new[] { 1, -1 })
          {
            (string? line, bool drawn) = JudgeEnd(
              animator,
              model,
              drawnBy,
              server.Pos,
              device,
              end,
              judged
            );
            if (drawn)
              shown.Add(device.Position);
            if (line != null && off.Add($"{device.Position} {end} {back}"))
              findings.Add(
                $"{code} {line}, propagating {(back ? "against" : "along")} its axis: walked to "
                  + $"{DrivePorts.Number(network.AngleRad)} rad at {DrivePorts.Number(network.Speed)} rad/s"
              );
          }
        }
      }
      finally
      {
        foreach (ClientTwin twin in twins)
          world.ReleaseClientTwin(twin.Twin);
      }
    }
    foreach (BlockEntity host in hosts)
      if (!shown.Contains(host.Pos))
        findings.Add(
          $"{code} draws no shaft turning about the axis at either end of ({host.Pos.X - server.Pos.X},"
            + $"{host.Pos.Y - server.Pos.Y},{host.Pos.Z - server.Pos.Z}), where vanilla couples an axle"
        );
    return new DriveLaw.Walked([.. judged], findings);
  }

  /// <summary>The unit vector of <paramref name="device"/>'s <see cref="BEBehaviorMPBase.AxisSign"/>; null when it
  /// names no single world axis.</summary>
  private static double[]? Axis(BEBehaviorMPBase device) =>
    device.AxisSign is { Length: >= 3 } s
    && Math.Abs(s[0]) + Math.Abs(s[1]) + Math.Abs(s[2]) == 1
      ? [s[0], s[1], s[2]]
      : null;

  private static string Face(double[] axis, int end) =>
    BlockFacing
      .FromNormal(
        new Vec3i(
          (int)axis[0] * end,
          (int)axis[1] * end,
          (int)axis[2] * end
        )
      )
      .Code;

  /// <summary>Compares the shaft drawn at the end of <paramref name="device"/>'s cell toward
  /// <paramref name="end"/> times its axis with the turn vanilla draws an axle at in that cell. A shaft leaf is
  /// a leaf near the axis there whose joint turns it about the axis through the end's centre.</summary>
  /// <param name="judged">Takes the name of each leaf compared.</param>
  /// <returns>The finding, null when the shaft turns as the axle does or none is drawn there; and whether a
  /// shaft leaf is drawn there.</returns>
  private static (string? Finding, bool Drawn) JudgeEnd(
    AnimatorBase animator,
    float[] model,
    string[]? drawnBy,
    BlockPos origin,
    BEBehaviorMPBase device,
    int end,
    ISet<string> judged
  )
  {
    if (Axis(device) is not { } axis)
      return (null, false);
    BlockPos cell = device.Position;
    double[] centre =
    [
      cell.X - origin.X + 0.5 + end * axis[0] / 2,
      cell.Y - origin.Y + 0.5 + end * axis[1] / 2,
      cell.Z - origin.Z + 0.5 + end * axis[2] / 2,
    ];
    float[] inverse = Mat4f.Invert(Mat4f.Create(), model);
    float[] joints = animator.TransformationMatrices;
    double[] u = DrivePorts.Across(axis);
    double[] sum = [0, 0, 0];
    foreach (
      (ShapeElement leaf, float[] rest) in DrivePorts.Leaves(
        animator.RootPoses.Select(p => p.ForElement),
        drawnBy,
        false
      )
    )
    {
      if (leaf.JointId <= 0 || 16 * leaf.JointId + 16 > joints.Length)
        continue;
      float[] joint = joints[(16 * leaf.JointId)..(16 * leaf.JointId + 16)];
      float[] placed = Mat4f.Mul(Mat4f.Create(), model, joint);
      (double[] at, double volume) = DrivePorts.Placed(
        Mat4f.Mul(Mat4f.Create(), placed, rest),
        leaf
      );
      float[] turn = Mat4f.Mul(Mat4f.Create(), placed, inverse);
      float[] moved = Mat4f.MulWithVec4(
        turn,
        [(float)centre[0], (float)centre[1], (float)centre[2], 1f]
      );
      if (
        Across([at[0] - centre[0], at[1] - centre[1], at[2] - centre[2]], axis)
          is var (along, off)
        && (Math.Abs(along) > Reach || off > Radius)
      )
        continue;
      if (
        Across(
          [moved[0] - centre[0], moved[1] - centre[1], moved[2] - centre[2]],
          axis
        ).Off > Drift
      )
        continue;
      float[] v = Mat4f.MulWithVec4(
        turn,
        [(float)u[0], (float)u[1], (float)u[2], 0f]
      );
      for (int i = 0; i < 3; i++)
        sum[i] += volume * v[i];
      judged.Add(leaf.Name);
    }
    if (DrivePorts.Dot(sum, sum) == 0)
      return (null, false);
    double gap = DrivePorts.Wrap(DrivePorts.Angle(sum, axis) - device.AngleRad);
    return (
      Math.Abs(gap) > Tolerance
        ? $"draws its shaft at the {Face(axis, end)} end of ({cell.X - origin.X},{cell.Y - origin.Y},"
          + $"{cell.Z - origin.Z}) {DrivePorts.Number(gap)} rad off the axle vanilla draws there"
        : null,
      true
    );
  }

  /// <summary>The part of <paramref name="d"/> along <paramref name="axis"/> and the length of the rest, in
  /// blocks.</summary>
  private static (double Along, double Off) Across(double[] d, double[] axis)
  {
    double along = DrivePorts.Dot(d, axis);
    double[] rest =
    [
      d[0] - along * axis[0],
      d[1] - along * axis[1],
      d[2] - along * axis[2],
    ];
    return (along, Math.Sqrt(DrivePorts.Dot(rest, rest)));
  }
}
#endif
