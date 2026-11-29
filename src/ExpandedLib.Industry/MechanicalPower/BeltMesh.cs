using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>The mesh of an open or crossed belt strung between two pulleys on parallel shafts, built without a client.</summary>
public static class BeltMesh {
  private const float Voxel = 1f / 16f;

  /// <summary>Strap width along the shafts, in blocks; <see cref="BeltPath.WidthBlocks"/>.</summary>
  public const float StrapWidth = (float)BeltPath.WidthBlocks;

  /// <summary>Strap thickness, in blocks (0.25 voxel).</summary>
  public const float StrapThickness = 0.25f * Voxel;

  /// <summary>Wrap segment count per full turn.</summary>
  public const int SegmentsPerTurn = 48;

  /// <summary>The belt length one texture tile covers, in blocks: the strap's width, so a tile is square across the strap's face.</summary>
  public const float TileLength = StrapWidth;

  // Half the width a belt's return run is laid at where it crosses the first run, so their edge faces share no plane.
  private const float RunInset = 0.05f * Voxel;

  // Turn is +1 where the path circles its centre counter-clockwise, -1 clockwise.
  private readonly record struct Sample(
    float Cu,
    float Cv,
    float Inner,
    float Angle,
    int Turn
  );

  /// <summary>The angle the strap wraps round each rim, in radians.</summary>
  /// <param name="driverRim">The driving pulley's drawn rim radius, in blocks; over zero.</param>
  /// <param name="drivenRim">The driven pulley's drawn rim radius, in blocks; over zero.</param>
  /// <param name="centreDistance">Axis to axis across the shafts, in blocks; over the sum of the rim radii.</param>
  /// <param name="crossed">Whether the belt runs on the inner tangents, crossing between the pulleys.</param>
  /// <returns>The driver's wrap and the driven's, each in (0, 2 pi); equal radii give pi each on an open belt.
  /// A crossed belt wraps both by the same angle, over pi.</returns>
  /// <exception cref="ArgumentException">A radius is not over zero, or <paramref name="centreDistance"/> is at or under the sum of the rim radii.</exception>
  public static (float Driver, float Driven) WrapAngles(
    float driverRim,
    float drivenRim,
    float centreDistance,
    bool crossed = false
  ) {
    RequireClear(driverRim, drivenRim, centreDistance);
    float phi = TangentAngle(driverRim, drivenRim, centreDistance, crossed);
    return crossed
      ? (MathF.Tau - 2f * phi, MathF.Tau - 2f * phi)
      : (MathF.Tau - 2f * phi, 2f * phi);
  }

  private static void RequireClear(
    float driverRim,
    float drivenRim,
    float centreDistance
  ) {
    if (!(driverRim > 0f))
      throw new ArgumentException(
        $"Rim radius {driverRim} is not over zero.",
        nameof(driverRim)
      );
    if (!(drivenRim > 0f))
      throw new ArgumentException(
        $"Rim radius {drivenRim} is not over zero.",
        nameof(drivenRim)
      );
    if (centreDistance <= driverRim + drivenRim)
      throw new ArgumentException(
        $"Pulleys {centreDistance} blocks apart touch or overlap.",
        nameof(centreDistance)
      );
  }

  private static float TangentAngle(
    float driverRim,
    float drivenRim,
    float centreDistance,
    bool crossed
  ) {
    float ratio =
      (crossed ? driverRim + drivenRim : driverRim - drivenRim)
      / centreDistance;
    return MathF.Acos(Math.Clamp(ratio, -1f, 1f));
  }

  /// <summary>Builds the belt: its two straight runs and the wrap round each rim, as boxes of <see cref="StrapWidth"/> by <see cref="StrapThickness"/>. The rim face lies on the rims: its chords stay at or outside the radius and its vertices stand under 0.05 voxel over it.
  /// A crossed belt runs on the inner tangents; its slab shifts sideways by <see cref="StrapThickness"/> along each run, so the face on one rim is the outer face on the other, and its return run is laid slightly narrower where it crosses the first.</summary>
  /// <param name="axis">The shafts' axis.</param>
  /// <param name="offset">The driven pulley's cell minus the driving pulley's; the component along <paramref name="axis"/> is ignored. The in-plane distance must exceed the sum of the rim radii.</param>
  /// <param name="driverRim">The driving pulley's drawn rim radius, in blocks; over zero.</param>
  /// <param name="drivenRim">The driven pulley's drawn rim radius, in blocks; over zero.</param>
  /// <param name="crossed">Whether the belt runs on the inner tangents, crossing between the pulleys.</param>
  /// <exception cref="ArgumentException">A radius is not over zero, or the pulleys' in-plane distance is at or under the sum of their rim radii.</exception>
  /// <returns>Vertices in blocks, the driving pulley's cell corner the origin, with white vertex colours. V runs along the belt, one tile per <see cref="TileLength"/> (adjusted so a whole number of tiles closes the loop) and continuous round it; U runs 0 to 1 across the width on the inner and outer faces and 0 to <see cref="StrapThickness"/> over <see cref="StrapWidth"/> on the edge faces.</returns>
  public static MeshData Build(
    EnumAxis axis,
    Vec3i offset,
    float driverRim,
    float drivenRim,
    bool crossed = false
  ) {
    (List<Sample> path, float[] along, float scale) = Loop(
      axis,
      offset,
      driverRim,
      drivenRim,
      crossed
    );

    MeshData mesh = new(16, 24);
    for (int i = 0; i < path.Count; i++)
      AddSegment(
        mesh,
        axis,
        path[i],
        path[(i + 1) % path.Count],
        along[i] * scale,
        along[i + 1] * scale,
        crossed && i == path.Count - 1
          ? StrapWidth / 2f - RunInset
          : StrapWidth / 2f
      );
    mesh.Rgba.Fill(byte.MaxValue);
    return mesh;
  }

  /// <summary>How far the strap's texture runs as the driving pulley turns: V's texture lengths per radian of a
  /// right-hand turn of the driving pulley about the shafts' positive axis, the rim speed on the scale
  /// <see cref="Build"/> lays V at.</summary>
  /// <param name="axis">The shafts' axis.</param>
  /// <param name="offset">The driven pulley's cell minus the driving pulley's, as <see cref="Build"/> takes it.</param>
  /// <param name="driverRim">The driving pulley's drawn rim radius, in blocks; over zero.</param>
  /// <param name="drivenRim">The driven pulley's drawn rim radius, in blocks; over zero.</param>
  /// <param name="crossed">Whether the belt runs on the inner tangents, as <see cref="Build"/> takes it.</param>
  /// <returns>The driver's rim radius times V's texture lengths per block of belt; positive when such a turn carries
  /// the strap toward increasing V, negative when against it.</returns>
  /// <exception cref="ArgumentException">A radius is not over zero, or the pulleys' in-plane distance is at or under the sum of their rim radii.</exception>
  public static float TravelPerRad(
    EnumAxis axis,
    Vec3i offset,
    float driverRim,
    float drivenRim,
    bool crossed = false
  ) {
    float scale = Loop(axis, offset, driverRim, drivenRim, crossed).Scale;
    // V runs counter-clockwise in the (u, v) plane InPlane gives, which is a left-hand turn about +Y.
    float sense = axis == EnumAxis.Y ? -1f : 1f;
    return sense * driverRim * scale;
  }

  private static (List<Sample> Path, float[] Along, float Scale) Loop(
    EnumAxis axis,
    Vec3i offset,
    float driverRim,
    float drivenRim,
    bool crossed
  ) {
    (float du, float dv) = InPlane(axis, offset.X, offset.Y, offset.Z);
    float distance = MathF.Sqrt(du * du + dv * dv);
    float heading = MathF.Atan2(dv, du);
    float phi = TangentAngle(driverRim, drivenRim, distance, crossed);
    (float driverWrap, float drivenWrap) = WrapAngles(
      driverRim,
      drivenRim,
      distance,
      crossed
    );

    List<Sample> path = [];
    AddArc(path, 0f, 0f, driverRim, heading + phi, driverWrap);
    if (crossed)
      AddArc(path, du, dv, drivenRim, heading + MathF.PI - phi, -drivenWrap);
    else
      AddArc(path, du, dv, drivenRim, heading - phi, drivenWrap);

    float[] along = new float[path.Count + 1];
    for (int i = 0; i < path.Count; i++) {
      (float ax, float ay) = InnerPoint(path[i]);
      (float bx, float by) = InnerPoint(path[(i + 1) % path.Count]);
      along[i + 1] =
        along[i] + MathF.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
    }
    float tiles = MathF.Max(1f, MathF.Round(along[^1] / TileLength));
    return (path, along, tiles / along[^1]);
  }

  private static void AddArc(
    List<Sample> path,
    float cu,
    float cv,
    float rim,
    float start,
    float wrap
  ) {
    int segments = Math.Max(
      1,
      (int)
        MathF.Ceiling(MathF.Abs(wrap) / (MathF.Tau / SegmentsPerTurn) - 1e-4f)
    );
    float step = wrap / segments;
    float chordRadius = rim / MathF.Cos(MathF.Abs(step) / 2f);
    int turn = wrap < 0f ? -1 : 1;
    path.Add(new Sample(cu, cv, rim, start, turn));
    for (int i = 0; i < segments; i++)
      path.Add(
        new Sample(cu, cv, chordRadius, start + step * (i + 0.5f), turn)
      );
    path.Add(new Sample(cu, cv, rim, start + wrap, turn));
  }

  private static (float, float) InPlane(
    EnumAxis axis,
    float x,
    float y,
    float z
  ) =>
    axis switch {
      EnumAxis.X => (y, z),
      EnumAxis.Y => (x, z),
      _ => (x, y),
    };

  private static (float, float) InnerPoint(Sample s) =>
    (s.Cu + s.Inner * MathF.Cos(s.Angle), s.Cv + s.Inner * MathF.Sin(s.Angle));

  // The four corners of the strap's cross-section at one path sample, in blocks, `half` the width over two. The first two
  // lie on the left of travel round a counter-clockwise arc and on the right round a clockwise one.
  private static Vec3f[] Section(EnumAxis axis, Sample sample, float half) {
    float inner = sample.Inner;
    float outer = inner + StrapThickness;
    float cos = MathF.Cos(sample.Angle),
      sin = MathF.Sin(sample.Angle);
    (float R, float A)[] corners =
      sample.Turn > 0
        ? [(inner, -half), (inner, half), (outer, half), (outer, -half)]
        : [(outer, -half), (outer, half), (inner, half), (inner, -half)];
    Vec3f[] section = new Vec3f[4];
    for (int i = 0; i < 4; i++) {
      float u = 0.5f + sample.Cu + corners[i].R * cos;
      float v = 0.5f + sample.Cv + corners[i].R * sin;
      float a = 0.5f + corners[i].A;
      section[i] = axis switch {
        EnumAxis.X => new Vec3f(a, u, v),
        EnumAxis.Y => new Vec3f(u, a, v),
        _ => new Vec3f(u, v, a),
      };
    }
    return section;
  }

  private static void AddSegment(
    MeshData mesh,
    EnumAxis axis,
    Sample from,
    Sample to,
    float v0,
    float v1,
    float half
  ) {
    Vec3f[] a = Section(axis, from, half),
      b = Section(axis, to, half);
    float edge = StrapThickness / StrapWidth;
    // Per face: U at the quad's first and second corner. Inner and outer run 0 to 1 across the width; the edges 0 at the inner side.
    (float, float)[] us = [(0f, 1f), (0f, edge), (1f, 0f), (edge, 0f)];
    for (int k = 0; k < 4; k++) {
      int n = (k + 1) % 4;
      int start = mesh.VerticesCount;
      mesh.AddVertex(a[k].X, a[k].Y, a[k].Z, us[k].Item1, v0);
      mesh.AddVertex(a[n].X, a[n].Y, a[n].Z, us[k].Item2, v0);
      mesh.AddVertex(b[n].X, b[n].Y, b[n].Z, us[k].Item2, v1);
      mesh.AddVertex(b[k].X, b[k].Y, b[k].Z, us[k].Item1, v1);
      mesh.AddIndex(start);
      mesh.AddIndex(start + 1);
      mesh.AddIndex(start + 2);
      mesh.AddIndex(start);
      mesh.AddIndex(start + 2);
      mesh.AddIndex(start + 3);
    }
  }
}
