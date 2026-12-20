using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ExpandedLib.Industry.MechanicalPower;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The free belt's mesh: <see cref="BeltMesh"/>.</summary>
public class BeltMeshTests {
  private const float Tolerance = 1e-4f;
  private const float Voxel = 1f / 16f;
  private const float Small = 7.7f * Voxel;
  private const float Large = 15.6f * Voxel;
  private const float Overshoot = 0.05f * Voxel;
  private const int QuadVertices = 4;
  private const int SegmentVertices = 16;

  private static Vec3f[] Vertices(MeshData mesh) =>
    Enumerable
      .Range(0, mesh.VerticesCount)
      .Select(i => new Vec3f(
        mesh.xyz[i * 3],
        mesh.xyz[i * 3 + 1],
        mesh.xyz[i * 3 + 2]
      ))
      .ToArray();

  // Distance of a vertex from a pulley axis along X through the cell centre at (y, z), in blocks.
  private static float Radial(Vec3f v, float y, float z) =>
    MathF.Sqrt((v.Y - y) * (v.Y - y) + (v.Z - z) * (v.Z - z));

  private static float[] Uvs(MeshData mesh) =>
    mesh.Uv.Take(mesh.VerticesCount * 2).ToArray();

  // Vertex index of corner `corner` of face `face` (0 inner, 1 and 3 edges, 2 outer) of segment `segment`.
  private static int At(int segment, int face, int corner) =>
    segment * SegmentVertices + face * QuadVertices + corner;

  private static int Segments(MeshData mesh) =>
    mesh.VerticesCount / SegmentVertices;

  private static float Dist(Vec3f a, Vec3f b) =>
    MathF.Sqrt(
      (a.X - b.X) * (a.X - b.X)
        + (a.Y - b.Y) * (a.Y - b.Y)
        + (a.Z - b.Z) * (a.Z - b.Z)
    );

  [Fact]
  public void Runs_touch_both_rims() {
    // Offset (3, 4): the tangent points sit on the rims, not on the centre-to-centre line.
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 4),
      Small,
      Small
    );
    Vec3f[] vs = Vertices(mesh);
    float rim = Small;

    float nearDriver = vs.Min(v => Radial(v, 0.5f, 0.5f));
    float nearDriven = vs.Min(v => Radial(v, 3.5f, 4.5f));
    Assert.InRange(nearDriver, rim - 1e-5f, rim + Overshoot);
    Assert.InRange(nearDriven, rim - 1e-5f, rim + Overshoot);

    // Two runs leave the driver's rim square to the line between the centres.
    int tangents = vs.Where(v =>
        Radial(v, 0.5f, 0.5f) < rim + Overshoot
        && MathF.Abs(v.X - 0.5f + BeltMesh.StrapWidth / 2f) < Tolerance
        && MathF.Abs((v.Y - 0.5f) * 3f + (v.Z - 0.5f) * 4f) < 1e-3f
      )
      .Select(v => (MathF.Round(v.Y, 3), MathF.Round(v.Z, 3)))
      .Distinct()
      .Count();
    Assert.Equal(2, tangents);
  }

  [Fact]
  public void Strap_is_4_wide() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 4),
      Small,
      Small
    );
    Vec3f[] vs = Vertices(mesh);

    Assert.Equal(0.25f, vs.Max(v => v.X) - vs.Min(v => v.X), Tolerance);
    Assert.Equal(0.5f, (vs.Max(v => v.X) + vs.Min(v => v.X)) / 2f, Tolerance);
  }

  [Fact]
  public void Wrap_angles_follow_the_sizes() {
    (float small, float large) = BeltMesh.WrapAngles(0.5f, 1f, 3f);
    float expectedSmall = MathF.PI - 2f * MathF.Asin(0.5f / 3f);
    Assert.Equal(expectedSmall, small, Tolerance);
    Assert.True(small < MathF.PI);

    (float driver, float driven) = BeltMesh.WrapAngles(1f, 0.5f, 3f);
    Assert.Equal(MathF.PI + 2f * MathF.Asin(0.5f / 3f), driver, Tolerance);
    Assert.Equal(MathF.Tau, large + small, Tolerance);
    Assert.Equal(MathF.Tau, driver + driven, Tolerance);

    (float equalA, float equalB) = BeltMesh.WrapAngles(0.5f, 0.5f, 3f);
    Assert.Equal(MathF.PI, equalA, Tolerance);
    Assert.Equal(MathF.PI, equalB, Tolerance);
  }

  [Fact]
  public void Mesh_follows_the_wrap_angles() {
    // On a 1:2 belt the large rim carries more vertices than the small one.
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 0),
      Small,
      Large
    );
    Vec3f[] vs = Vertices(mesh);
    float onSmall = vs.Count(v => Radial(v, 0.5f, 0.5f) < Small + Overshoot);
    float onLarge = vs.Count(v => Radial(v, 3.5f, 0.5f) < Large + Overshoot);

    Assert.True(onLarge > onSmall);
  }

  [Fact]
  public void Mesh_follows_the_offset_direction() {
    MeshData below = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, -3, 0),
      Small,
      Small
    );
    MeshData above = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 0),
      Small,
      Small
    );

    Assert.True(Vertices(below).Min(v => v.Y) < -2f);
    Assert.True(Vertices(below).Max(v => v.Y) < 1.5f);
    Assert.True(Vertices(above).Max(v => v.Y) > 3.9f);
    Assert.True(Vertices(above).Min(v => v.Y) > -0.5f);
  }

  [Fact]
  public void Vertices_in_the_driver_frame() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 0, 3),
      Small,
      Small
    );
    Vec3f[] vs = Vertices(mesh);

    // The driver's rim, in the driver cell's own frame: centre (0.5, 0.5) and no world offset.
    float reach = Small + BeltMesh.StrapThickness;
    Assert.InRange(vs.Min(v => v.Y), 0.5f - reach - Overshoot, 0.5f - reach);
    Assert.InRange(vs.Max(v => v.Y), 0.5f + reach, 0.5f + reach + Overshoot);
  }

  [Fact]
  public void Axis_decides_the_plane() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.Z,
      new Vec3i(3, 0, 0),
      Small,
      Small
    );
    Vec3f[] vs = Vertices(mesh);

    Assert.Equal(0.25f, vs.Max(v => v.Z) - vs.Min(v => v.Z), Tolerance);
    Assert.True(vs.Max(v => v.X) > 3.5f);
  }

  [Theory]
  [InlineData(0, 0, 0.5f, 0.5f)]
  [InlineData(0, 1, 0.5f, 0.5f)]
  [InlineData(0, 1, 0.5f, 1f)]
  [InlineData(0, 2, 1f, 1f)]
  public void Pulleys_touching_or_overlapping_are_refused(
    int y,
    int z,
    float driver,
    float driven
  ) {
    Assert.Throws<ArgumentException>(() =>
      BeltMesh.Build(EnumAxis.X, new Vec3i(0, y, z), driver, driven)
    );
    Assert.Throws<ArgumentException>(() =>
      BeltMesh.WrapAngles(driver, driven, MathF.Sqrt(y * y + z * z))
    );
  }

  [Fact]
  public void Pulleys_clear_by_a_hair_are_accepted() {
    (float driver, float driven) = BeltMesh.WrapAngles(0.5f, 0.5f, 1.001f);
    Assert.True(float.IsFinite(driver) && float.IsFinite(driven));
  }

  [Theory]
  [InlineData(0f, 0.5f)]
  [InlineData(0.5f, 0f)]
  [InlineData(-0.5f, 0.5f)]
  [InlineData(0.5f, float.NaN)]
  public void A_radius_not_over_zero_is_refused(float driver, float driven) {
    Assert.Throws<ArgumentException>(() =>
      BeltMesh.Build(EnumAxis.X, new Vec3i(0, 3, 0), driver, driven)
    );
    Assert.Throws<ArgumentException>(() =>
      BeltMesh.WrapAngles(driver, driven, 3f)
    );
  }

  [Theory]
  [InlineData(Small, Small)]
  [InlineData(Large, Large)]
  [InlineData(Small, Large)]
  public void Inner_face_lies_on_the_rims(float driver, float driven) {
    Vec3i offset = new(0, 3, 2);
    MeshData mesh = BeltMesh.Build(EnumAxis.X, offset, driver, driven);
    Vec3f[] vs = Vertices(mesh);
    (float Y, float Z, float Rim)[] rims =
    [
      (0.5f, 0.5f, driver),
      (0.5f + offset.Y, 0.5f + offset.Z, driven),
    ];

    for (int s = 0; s < Segments(mesh); s++) {
      foreach (int c in new[] { 0, 1, 2, 3 }) {
        Vec3f v = vs[At(s, 0, c)];
        Assert.Contains(
          rims,
          r => {
            float radial = Radial(v, r.Y, r.Z);
            return radial >= r.Rim - 1e-5f && radial <= r.Rim + Overshoot;
          }
        );
      }
      Vec3f a = vs[At(s, 0, 0)],
        b = vs[At(s, 0, 3)];
      Vec3f mid = new((a.X + b.X) / 2f, (a.Y + b.Y) / 2f, (a.Z + b.Z) / 2f);
      foreach ((float y, float z, float rim) in rims)
        Assert.True(Radial(mid, y, z) >= rim - 1e-5f);
    }
  }

  [Fact]
  public void Size_1_strap_between_floor_shafts_stays_within_its_cell_row() {
    const float rim = 7.7463f / 16f;
    MeshData mesh = BeltMesh.Build(EnumAxis.X, new Vec3i(0, 0, 3), rim, rim);

    Vec3f[] vs = Vertices(mesh);
    Assert.All(vs, v => Assert.InRange(v.Y, 0f, 1f));
    Assert.Equal(rim + BeltMesh.StrapThickness, vs.Max(v => v.Y) - 0.5f, 1e-5f);
  }

  [Fact]
  public void Size_1_strap_stays_inside_its_cell_row() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 0),
      Small,
      Small
    );
    Vec3f[] vs = Vertices(mesh);

    float driverReach = vs.Where(v => v.Y < 2f).Max(v => Radial(v, 0.5f, 0.5f));
    float drivenReach = vs.Where(v => v.Y > 2f).Max(v => Radial(v, 3.5f, 0.5f));
    Assert.InRange(driverReach, Small + BeltMesh.StrapThickness, 0.5f - 1e-4f);
    Assert.InRange(drivenReach, Small + BeltMesh.StrapThickness, 0.5f - 1e-4f);
  }

  [Fact]
  public void Wide_faces_carry_V_along_the_belt_at_one_scale() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 2),
      Small,
      Large
    );
    Vec3f[] vs = Vertices(mesh);
    float[] uv = Uvs(mesh);
    int n = Segments(mesh);

    float Scale(int s) =>
      (uv[At(s, 0, 3) * 2 + 1] - uv[At(s, 0, 0) * 2 + 1])
      / Dist(vs[At(s, 0, 0)], vs[At(s, 0, 3)]);

    int Near(int vertex) =>
      Radial(vs[vertex], 0.5f, 0.5f) < Radial(vs[vertex], 3.5f, 2.5f) ? 0 : 1;
    int run = Enumerable
      .Range(0, n)
      .First(s => Near(At(s, 0, 0)) != Near(At(s, 0, 3)));
    Assert.Equal(Scale(run), Scale(0), 1e-3f);
    Assert.InRange(Scale(0) * BeltMesh.TileLength, 0.5f, 2f);

    for (int s = 0; s < n; s++)
      Assert.Equal(Scale(0), Scale(s), 1e-3f);
    for (int s = 0; s < n - 1; s++)
      Assert.Equal(
        uv[At(s, 0, 3) * 2 + 1],
        uv[At(s + 1, 0, 0) * 2 + 1],
        Tolerance
      );

    float tiles = uv[At(n - 1, 0, 3) * 2 + 1];
    Assert.Equal(MathF.Round(tiles), tiles, Tolerance);
    Assert.Equal(0f, uv[At(0, 0, 0) * 2 + 1], Tolerance);
  }

  [Fact]
  public void Wide_faces_span_U_across_the_width() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 0),
      Small,
      Small
    );
    float[] uv = Uvs(mesh);

    for (int s = 0; s < Segments(mesh); s++)
      foreach (int face in new[] { 0, 2 }) {
        float[] us = Enumerable
          .Range(0, QuadVertices)
          .Select(c => uv[At(s, face, c) * 2])
          .ToArray();
        Assert.Equal(0f, us.Min(), Tolerance);
        Assert.Equal(1f, us.Max(), Tolerance);
      }
  }

  [Fact]
  public void Edge_faces_take_a_thin_strip_with_V_along_the_belt() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 0),
      Small,
      Small
    );
    float[] uv = Uvs(mesh);
    float strip = BeltMesh.StrapThickness / BeltMesh.StrapWidth;

    for (int s = 0; s < Segments(mesh); s++)
      foreach (int face in new[] { 1, 3 }) {
        float[] us = Enumerable
          .Range(0, QuadVertices)
          .Select(c => uv[At(s, face, c) * 2])
          .ToArray();
        Assert.Equal(0f, us.Min(), Tolerance);
        Assert.Equal(strip, us.Max(), Tolerance);
        Assert.Equal(
          uv[At(s, 0, 0) * 2 + 1],
          uv[At(s, face, 0) * 2 + 1],
          Tolerance
        );
        Assert.Equal(
          uv[At(s, 0, 3) * 2 + 1],
          uv[At(s, face, 3) * 2 + 1],
          Tolerance
        );
      }
  }

  // Fails when the Y sense is flipped (Y reds) or the driven rim sets the rate (every row reds). Expected: V gained per
  // radian over the driver's first wrap chord, signed by whether axis x radius runs toward rising V; 1% takes the chord.
  [Theory]
  [InlineData(EnumAxis.X, 0, 3, 0)]
  [InlineData(EnumAxis.Y, 3, 0, 0)]
  [InlineData(EnumAxis.Z, 3, 0, 0)]
  public void Travel_per_radian_follows_a_right_hand_turn_of_the_driver(
    EnumAxis axis,
    int x,
    int y,
    int z
  ) {
    Vec3i offset = new(x, y, z);
    ExpectedTravel(axis, offset, false, out float expected);

    float actual = BeltMesh.TravelPerRad(axis, offset, Small, Large);

    Assert.Equal(expected, actual, MathF.Abs(expected) * 0.01f);
  }

  // Fails when TravelPerRad takes its scale from the open loop for a crossed belt.
  [Fact]
  public void Travel_per_radian_of_a_crossed_belt_takes_the_crossed_loop() {
    Vec3i offset = new(0, 5, 0);
    ExpectedTravel(EnumAxis.X, offset, true, out float expected);

    float actual = BeltMesh.TravelPerRad(
      EnumAxis.X,
      offset,
      Small,
      Large,
      crossed: true
    );

    Assert.Equal(expected, actual, MathF.Abs(expected) * 4e-3f);
  }

  private static void ExpectedTravel(
    EnumAxis axis,
    Vec3i offset,
    bool crossed,
    out float expected
  ) {
    MeshData mesh = BeltMesh.Build(axis, offset, Small, Large, crossed);
    Vec3f[] vs = Vertices(mesh);
    float[] uv = Uvs(mesh);
    Vec3f n = axis switch {
      EnumAxis.X => new Vec3f(1f, 0f, 0f),
      EnumAxis.Y => new Vec3f(0f, 1f, 0f),
      _ => new Vec3f(0f, 0f, 1f),
    };
    Vec3f centre = new(0.5f, 0.5f, 0.5f);
    int a = At(1, 0, 0);
    int b = At(1, 0, 3);
    Vec3f ra = Flat(vs[a] - centre, n);
    Vec3f rb = Flat(vs[b] - centre, n);
    float turn = MathF.Atan2(Dot(n, Cross(ra, rb)), Dot(ra, rb));
    float sense = MathF.Sign(Dot(Cross(n, ra), vs[b] - vs[a]));
    expected = sense * (uv[b * 2 + 1] - uv[a * 2 + 1]) / MathF.Abs(turn);
  }

  private const float Gap = 5f;

  private static readonly Vec3i Apart = new(0, 5, 0);

  // (Y, Z, rim) of the driver and the driven for Apart, in the driver's frame.
  private static (float Y, float Z, float Rim)[] Rims(
    float driver,
    float driven
  ) => [(0.5f, 0.5f, driver), (0.5f + Gap, 0.5f, driven)];

  // The pulley (index into rims) whose rim band holds every vertex of the segment, or -1 on a straight run.
  private static int ArcOf(
    Vec3f[] vs,
    int segment,
    (float Y, float Z, float Rim)[] rims
  ) {
    for (int r = 0; r < rims.Length; r++) {
      bool all = true;
      for (int c = 0; c < SegmentVertices; c++) {
        float radial = Radial(
          vs[segment * SegmentVertices + c],
          rims[r].Y,
          rims[r].Z
        );
        all &=
          radial >= rims[r].Rim - 1e-5f
          && radial <= rims[r].Rim + BeltMesh.StrapThickness + Overshoot;
      }
      if (all)
        return r;
    }
    return -1;
  }

  // Normal of the first triangle of a face, from the winding the mesh indexes it by.
  private static Vec3f Normal(Vec3f[] vs, int segment, int face) {
    Vec3f a = vs[At(segment, face, 0)];
    return Cross(vs[At(segment, face, 1)] - a, vs[At(segment, face, 2)] - a);
  }

  public static TheoryData<float, float, float> CrossedPairs =>
    new()
    {
      { Small, Small, Gap },
      { Small, Large, Gap },
      { Large, Small, Gap },
      { Small, Small, 3f },
    };

  // Fails when a crossed belt's wrap takes acos((r1 - r2) / d), the open tangent.
  [Theory]
  [MemberData(nameof(CrossedPairs))]
  public void Crossed_wraps_are_equal_and_wider_than_pi(
    float driver,
    float driven,
    float distance
  ) {
    (float a, float b) = BeltMesh.WrapAngles(driver, driven, distance, true);

    float expected = MathF.Tau - 2f * MathF.Acos((driver + driven) / distance);
    Assert.Equal(expected, a, Tolerance);
    Assert.Equal(expected, b, Tolerance);
    Assert.True(a > MathF.PI);
    Assert.Equal(
      BeltMesh.WrapAngles(driver, driven, distance).Driver,
      BeltMesh.WrapAngles(driver, driven, distance, false).Driver
    );
  }

  // Fails when the driven arc is laid counter-clockwise from heading - phi, the open path.
  [Theory]
  [MemberData(nameof(CrossedPairs))]
  public void Crossed_runs_pass_through_the_homothetic_centre(
    float driver,
    float driven,
    float distance
  ) {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, (int)distance, 0),
      driver,
      driven,
      true
    );
    Vec3f[] vs = Vertices(mesh);
    (float Y, float Z, float Rim)[] rims =
    [
      (0.5f, 0.5f, driver),
      (0.5f + distance, 0.5f, driven),
    ];
    float centre = 0.5f + distance * driver / (driver + driven);

    int[][] runs = RunsOf(vs, rims);

    Assert.Equal(2, runs.Length);
    for (int r = 0; r < 2; r++) {
      int[] run = runs[r];
      Vec3f p = OnRim(Corners(vs, run[0], false), rims[r]),
        q = OnRim(Corners(vs, run[^1], true), rims[1 - r]);
      // Where the line through the two rim points crosses the line of centres.
      float at = p.Z + (centre - p.Y) * (q.Z - p.Z) / (q.Y - p.Y);
      Assert.Equal(0.5f, at, 1e-4f);
    }
  }

  private static Vec3f OnRim(
    Vec3f[] corners,
    (float Y, float Z, float Rim) rim
  ) => corners.MinBy(v => Radial(v, rim.Y, rim.Z));

  // The segments of each straight run, in order, grouped by run.
  private static int[][] RunsOf(
    Vec3f[] vs,
    (float Y, float Z, float Rim)[] rims
  ) {
    int n = vs.Length / SegmentVertices;
    int[] straight = Enumerable
      .Range(0, n)
      .Where(s => ArcOf(vs, s, rims) < 0)
      .ToArray();
    return straight
      .Select((s, k) => (s, group: s - k))
      .GroupBy(x => x.group)
      .Select(g => g.Select(x => x.s).ToArray())
      .ToArray();
  }

  // Fails when Section ignores Turn: the driven arc's rim face is then face 0 and its outer face winds inward.
  [Theory]
  [InlineData(Small, Small)]
  [InlineData(Small, Large)]
  [InlineData(Large, Small)]
  public void Crossed_rim_faces_lie_on_their_rims(float driver, float driven) {
    MeshData mesh = BeltMesh.Build(EnumAxis.X, Apart, driver, driven, true);
    Vec3f[] vs = Vertices(mesh);
    (float Y, float Z, float Rim)[] rims = Rims(driver, driven);
    int[] arcs = [0, 0];

    for (int s = 0; s < Segments(mesh); s++) {
      int arc = ArcOf(vs, s, rims);
      if (arc < 0)
        continue;
      arcs[arc]++;
      int rimFace = arc == 0 ? 0 : 2;
      foreach (int c in new[] { 0, 1, 2, 3 }) {
        float radial = Radial(vs[At(s, rimFace, c)], rims[arc].Y, rims[arc].Z);
        Assert.InRange(
          radial,
          rims[arc].Rim - 1e-5f,
          rims[arc].Rim + Overshoot
        );
      }
      Vec3f towards = new(
        0f,
        rims[arc].Y - vs[At(s, rimFace, 0)].Y,
        rims[arc].Z - vs[At(s, rimFace, 0)].Z
      );
      Assert.True(Dot(Normal(vs, s, rimFace), towards) > 0f);
    }
    Assert.All(arcs, n => Assert.True(n > 20));
  }

  // Fails when Section ignores Turn: the driven arc's outer face then winds toward its pulley.
  [Theory]
  [InlineData(Small, Small)]
  [InlineData(Small, Large)]
  [InlineData(Large, Small)]
  public void Crossed_outer_faces_face_away_from_their_pulley(
    float driver,
    float driven
  ) {
    MeshData mesh = BeltMesh.Build(EnumAxis.X, Apart, driver, driven, true);
    Vec3f[] vs = Vertices(mesh);
    (float Y, float Z, float Rim)[] rims = Rims(driver, driven);

    for (int s = 0; s < Segments(mesh); s++) {
      int arc = ArcOf(vs, s, rims);
      if (arc < 0)
        continue;
      int outerFace =
        Radial(vs[At(s, 0, 0)], rims[arc].Y, rims[arc].Z)
        > Radial(vs[At(s, 2, 0)], rims[arc].Y, rims[arc].Z)
          ? 0
          : 2;
      Vec3f at = vs[At(s, outerFace, 0)];
      Vec3f away = new(0f, at.Y - rims[arc].Y, at.Z - rims[arc].Z);
      Assert.True(Dot(Normal(vs, s, outerFace), away) > 0f);
    }
  }

  // Fails when `along` restarts at the driven arc.
  [Fact]
  public void Crossed_v_rises_along_each_run() {
    MeshData mesh = BeltMesh.Build(EnumAxis.X, Apart, Small, Large, true);
    Vec3f[] vs = Vertices(mesh);
    float[] uv = Uvs(mesh);
    (float Y, float Z, float Rim)[] rims = Rims(Small, Large);
    int n = Segments(mesh);

    for (int s = 0; s < n; s++) {
      Assert.True(uv[At(s, 0, 3) * 2 + 1] > uv[At(s, 0, 0) * 2 + 1]);
      if (s + 1 < n)
        Assert.Equal(
          uv[At(s, 0, 3) * 2 + 1],
          uv[At(s + 1, 0, 0) * 2 + 1],
          Tolerance
        );
    }
    int[][] runs = RunsOf(vs, rims);
    Assert.Equal(2, runs.Length);
    Assert.All(runs, r => Assert.Equal(12, r.Length));
    Assert.True(
      uv[At(runs[1][0], 0, 0) * 2 + 1] > uv[At(runs[0][^1], 0, 3) * 2 + 1]
    );
    float tiles = uv[At(n - 1, 0, 3) * 2 + 1];
    Assert.Equal(MathF.Round(tiles), tiles, Tolerance);
  }

  private static (float Y, float Z, float Rim)[] CrossedRims(
    float driver,
    float driven
  ) => Rims(driver, driven);

  // The four corners at the start (`end` false) or the end of a segment.
  private static Vec3f[] Corners(Vec3f[] vs, int segment, bool end) =>
    Enumerable
      .Range(0, 4)
      .Select(k => vs[At(segment, k, end ? 3 : 0)])
      .ToArray();

  // Fails when the twist does not start at zero or does not end at a half turn: a run's end sections then stand tilted to the rim.
  [Theory]
  [InlineData(Small, Small)]
  [InlineData(Small, Large)]
  [InlineData(Large, Small)]
  public void Crossed_run_ends_lie_flat_on_the_rims(float driver, float driven) {
    MeshData mesh = BeltMesh.Build(EnumAxis.X, Apart, driver, driven, true);
    Vec3f[] vs = Vertices(mesh);
    (float Y, float Z, float Rim)[] rims = CrossedRims(driver, driven);

    int[][] runs = RunsOf(vs, rims);
    for (int r = 0; r < 2; r++) {
      int[] run = runs[r];
      for (int end = 0; end < 2; end++) {
        Vec3f[] ends =
          end == 0 ? Corners(vs, run[0], false) : Corners(vs, run[^1], true);
        (float y, float z, float rim) = rims[end == 0 ? r : 1 - r];
        float[] radial = ends.Select(v => Radial(v, y, z)).ToArray();
        Assert.Equal(2, radial.Count(r => MathF.Abs(r - rim) < 1e-5f));
        Assert.Equal(
          2,
          radial.Count(r =>
            MathF.Abs(r - rim - BeltMesh.StrapThickness) < 1e-3f * Voxel
          )
        );
        Assert.Equal(
          BeltMesh.StrapWidth,
          ends.Max(v => v.X) - ends.Min(v => v.X),
          Tolerance
        );
      }
    }
  }

  // Fails when the quarter turn sits at the middle of each run instead of where the runs cross (unequal rims put the crossing off the middle).
  [Theory]
  [InlineData(Small, Small)]
  [InlineData(Small, Large)]
  [InlineData(Large, Small)]
  public void Crossed_runs_stand_at_ninety_degrees_where_they_cross(
    float driver,
    float driven
  ) {
    MeshData mesh = BeltMesh.Build(EnumAxis.X, Apart, driver, driven, true);
    Vec3f[] vs = Vertices(mesh);
    float crossY = 0.5f + Gap * driver / (driver + driven);

    foreach (int[] run in RunsOf(vs, CrossedRims(driver, driven))) {
      Vec3f[] section = Corners(vs, run[5], true);
      Assert.Equal(
        BeltMesh.StrapThickness,
        section.Max(v => v.X) - section.Min(v => v.X),
        Tolerance
      );
      Assert.Equal(
        BeltMesh.StrapWidth,
        Dist(section[0], section[1]),
        Tolerance
      );
      Assert.Equal(crossY, section.Average(v => v.Y), 1e-3f);
      Assert.Equal(0.5f, section.Average(v => v.Z), 1e-3f);
    }
  }

  // Fails when both runs bow the same way, or the turn is the same sense on both and the gap is lost: a vertex of one run then lies inside the other's strap.
  [Theory]
  [InlineData(Small, Small, 5)]
  [InlineData(Small, Large, 5)]
  [InlineData(Large, Small, 5)]
  [InlineData(Small, Small, 3)]
  public void No_vertex_of_a_crossed_run_lies_inside_the_other(
    float driver,
    float driven,
    int distance
  ) {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, distance, 0),
      driver,
      driven,
      true
    );
    Vec3f[] vs = Vertices(mesh);
    (float Y, float Z, float Rim)[] rims =
    [
      (0.5f, 0.5f, driver),
      (0.5f + distance, 0.5f, driven),
    ];
    int[][] runs = RunsOf(vs, rims);

    for (int r = 0; r < 2; r++)
      foreach (int s in runs[r])
        foreach (Vec3f v in Corners(vs, s, true).Concat(Corners(vs, s, false)))
          foreach (int other in runs[1 - r])
            Assert.False(
              InsideHull(
                v,
                Corners(vs, other, false).Concat(Corners(vs, other, true)).ToArray()
              ),
              $"run {r} segment {s} vertex {v.X},{v.Y},{v.Z} is inside segment {other}"
            );
  }

  private static Vec3f Mid(Vec3f a, Vec3f b) =>
    new((a.X + b.X) / 2f, (a.Y + b.Y) / 2f, (a.Z + b.Z) / 2f);

  // Whether `p` lies strictly inside the convex hull of the eight `points`.
  private static bool InsideHull(Vec3f p, Vec3f[] points) {
    const float margin = 1e-5f;
    int facets = 0;
    for (int a = 0; a < 8; a++)
      for (int b = a + 1; b < 8; b++)
        for (int c = b + 1; c < 8; c++) {
          Vec3f n = Cross(points[b] - points[a], points[c] - points[a]);
          float len = MathF.Sqrt(Dot(n, n));
          if (len < 1e-9f)
            continue;
          n = new Vec3f(n.X / len, n.Y / len, n.Z / len);
          float[] side = points.Select(q => Dot(n, q - points[a])).ToArray();
          bool outward = side.All(d => d <= margin);
          bool inward = side.All(d => d >= -margin);
          if (!outward && !inward)
            continue;
          facets++;
          float d = Dot(n, p - points[a]);
          if (outward ? d >= -margin : d <= margin)
            return false;
        }
    return facets > 0;
  }

  // Fails when the twist turns a strap edge toward the pulley's axis faster than the run clears the rim: a run's edge then enters the rim's cylinder just past the tangent (a linear twist dips under it).
  [Theory]
  [InlineData(Small, Small, 5)]
  [InlineData(Small, Large, 5)]
  [InlineData(Large, Small, 5)]
  [InlineData(Large, Large, 5)]
  [InlineData(Small, Small, 3)]
  [InlineData(Small, Small, 2)]
  [InlineData(Small, Large, 3)]
  [InlineData(Large, Small, 3)]
  [InlineData(Large, Large, 3)]
  public void No_vertex_of_a_crossed_belt_enters_a_rim(
    float driver,
    float driven,
    int distance
  ) {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, distance, 0),
      driver,
      driven,
      true
    );
    Vec3f[] corners = Vertices(mesh);
    Vec3f[] vs = corners
      .Concat(
        Enumerable
          .Range(0, corners.Length / QuadVertices)
          .SelectMany(q =>
            new[] { (0, 3), (1, 2) }.Select(e =>
              Mid(corners[q * 4 + e.Item1], corners[q * 4 + e.Item2])
            )
          )
      )
      .ToArray();
    (float Y, float Z, float Rim)[] rims =
    [
      (0.5f, 0.5f, driver),
      (0.5f + distance, 0.5f, driven),
    ];

    float deepest = 0f;
    int at = -1;
    for (int i = 0; i < vs.Length; i++)
      foreach ((float y, float z, float rim) in rims) {
        float dip = rim - Radial(vs[i], y, z);
        if (dip > deepest) {
          deepest = dip;
          at = i;
        }
      }

    Assert.True(
      deepest < 1e-5f,
      $"deepest dip {deepest} blocks under a rim at vertex {at} (segment {at % (corners.Length) / SegmentVertices})"
    );
  }

  // Fails when each twist section restarts V from the run's start instead of advancing it along the run.
  [Fact]
  public void Crossed_twist_keeps_v_and_positions_continuous() {
    MeshData mesh = BeltMesh.Build(EnumAxis.X, Apart, Small, Large, true);
    Vec3f[] vs = Vertices(mesh);
    float[] uv = Uvs(mesh);

    int n = Segments(mesh);
    for (int s = 0; s + 1 < n; s++)
      for (int k = 0; k < 4; k++) {
        Assert.Equal(
          uv[At(s, k, 3) * 2 + 1],
          uv[At(s + 1, k, 0) * 2 + 1],
          Tolerance
        );
      }
    for (int s = 0; s < n; s++)
      foreach (Vec3f end in Corners(vs, s, true))
        Assert.Contains(
          Corners(vs, (s + 1) % n, false),
          start => Dist(end, start) < Tolerance
        );
    foreach (int[] run in RunsOf(vs, Rims(Small, Large))) {
      float first = uv[At(run[0], 0, 0) * 2 + 1];
      float last = uv[At(run[^1], 0, 3) * 2 + 1];
      float mid = uv[At(run[5], 0, 3) * 2 + 1];
      Assert.True(first < mid && mid < last);
    }
  }

  // Hash of the 1:2 open belt's positions, UVs and indices at 5 decimals, recorded before the crossed form existed.
  private const string OpenGolden = "0AA6A378B34FBAC8";

  // Fails when an open belt's mesh moves at all (Build or Section changing for crossed: false).
  [Fact]
  public void Open_mesh_is_unchanged() {
    MeshData mesh = BeltMesh.Build(
      EnumAxis.X,
      new Vec3i(0, 3, 2),
      Small,
      Large
    );
    StringBuilder text = new();
    for (int i = 0; i < mesh.VerticesCount * 3; i++)
      text.Append(mesh.xyz[i].ToString("F5", CultureInfo.InvariantCulture))
        .Append(' ');
    foreach (float f in Uvs(mesh))
      text.Append(f.ToString("F5", CultureInfo.InvariantCulture)).Append(' ');
    for (int i = 0; i < mesh.IndicesCount; i++)
      text.Append(mesh.Indices[i]).Append(' ');
    string hash = Convert.ToHexString(
      SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString()))
    );

    Assert.Equal(848, mesh.VerticesCount);
    Assert.Equal(OpenGolden, hash[..OpenGolden.Length]);
  }

  private static float Dot(Vec3f a, Vec3f b) =>
    a.X * b.X + a.Y * b.Y + a.Z * b.Z;

  private static Vec3f Cross(Vec3f a, Vec3f b) =>
    new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

  // `v` with its component along the unit `n` removed.
  private static Vec3f Flat(Vec3f v, Vec3f n) {
    float along = Dot(v, n);
    return new Vec3f(v.X - along * n.X, v.Y - along * n.Y, v.Z - along * n.Z);
  }

  // Fails when the anchors' pivots are dropped for the cell centre: the strap lies on the pulleys' own axes, shape voxels / 16.
  [Fact]
  public void Anchored_belt_lies_on_the_anchors_axes() {
    // Axes along X through (y, z) = (3, 12) and (9, 12) voxels, rims 2 and 1 voxels, in a shape's voxels.
    var driver = new BeltAnchor(new Vec3f(4f, 3f, 12f), 2f);
    var driven = new BeltAnchor(new Vec3f(4f, 9f, 12f), 1f);

    MeshData mesh = BeltMesh.Build(EnumAxis.X, driver, driven);

    float[] radial = Vertices(mesh)
      .Select(v => Radial(v, 3f * Voxel, 12f * Voxel))
      .ToArray();
    Assert.Equal(2f * Voxel, radial.Min(), Tolerance);
    Assert.All(
      Vertices(mesh),
      v => Assert.InRange(v.X, 4f * Voxel - 0.126f, 4f * Voxel + 0.126f)
    );
  }

  // Fails when the anchor form lays V another way than the offset form: both belts hold the same loop.
  [Fact]
  public void Anchored_belt_travels_as_the_offset_belt_does() {
    var driver = new BeltAnchor(new Vec3f(8f, 8f, 8f), 7.7f);
    var driven = new BeltAnchor(
      new Vec3f(8f, 8f + 3f * 16f, 8f + 4f * 16f),
      15.6f
    );

    Assert.Equal(
      BeltMesh.TravelPerRad(EnumAxis.X, new Vec3i(0, 3, 4), Small, Large),
      BeltMesh.TravelPerRad(EnumAxis.X, driver, driven),
      Tolerance
    );
    Assert.Equal(
      Uvs(BeltMesh.Build(EnumAxis.X, new Vec3i(0, 3, 4), Small, Large)),
      Uvs(BeltMesh.Build(EnumAxis.X, driver, driven))
    );
  }
}
