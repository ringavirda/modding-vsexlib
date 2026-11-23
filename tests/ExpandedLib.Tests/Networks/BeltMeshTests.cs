using System;
using System.Linq;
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
    MeshData mesh = BeltMesh.Build(axis, offset, Small, Large);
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
    float expected = sense * (uv[b * 2 + 1] - uv[a * 2 + 1]) / MathF.Abs(turn);

    float actual = BeltMesh.TravelPerRad(axis, offset, Small, Large);

    Assert.Equal(expected, actual, MathF.Abs(expected) * 0.01f);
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
}
