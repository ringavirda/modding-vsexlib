using System;
using System.Collections.Concurrent;
using System.Numerics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Machining;

/// <summary>The selection box of a piece mounted on a machine tool, from the piece's shape and its mount.</summary>
internal static class MachinePieceBox {
  private static readonly ConcurrentDictionary<
    (string Item, MachineAnchor Anchor, Vector3 Rotation, Cuboidf? Override),
    Cuboidf?
  > Cache = new();

  /// <summary>Empties the cache; the shapes it was read from belong to the world being left.</summary>
  internal static void Reset() => Cache.Clear();

  /// <summary>The box of the piece <paramref name="item"/> mounted at <paramref name="anchor"/>, cached per item
  /// code, anchor, mount rotation and override.</summary>
  /// <param name="item">Domain-qualified item code of the piece.</param>
  /// <param name="anchor">The anchor the piece is mounted at.</param>
  /// <param name="rotation">The mount's <see cref="MachineMount.Rotation"/>, degrees about X, Y and Z, applied after the anchor's.</param>
  /// <param name="box">The mount's <see cref="MachineMount.Box"/>, or null for the hull of the shape.</param>
  /// <param name="shape">Reads the piece's shape; asked once per cache miss.</param>
  /// <returns>Voxels of the block's north frame, or null when the piece has no override and no shape with elements.</returns>
  internal static Cuboidf? Of(
    string item,
    MachineAnchor anchor,
    Vector3 rotation,
    Cuboidf? box,
    Func<Shape?> shape
  ) =>
    Cache.GetOrAdd(
      (item.ToLowerInvariant(), anchor, rotation, box),
      _ =>
        box is { } offset
          ? new Cuboidf(
            anchor.Origin.X + offset.X1,
            anchor.Origin.Y + offset.Y1,
            anchor.Origin.Z + offset.Z1,
            anchor.Origin.X + offset.X2,
            anchor.Origin.Y + offset.Y2,
            anchor.Origin.Z + offset.Z2
          )
        : shape() is { } found ? Hull(found, anchor, rotation)
        : null
    );

  /// <summary>The box of every element of <paramref name="shape"/>, each corner turned by its element's rotation and
  /// its parents', then placed by <see cref="MachineAnchors.Compose(MachineAnchor, Vec3f, MachineSpindle?, float, float[], Vector3)"/>
  /// with the mount's rotation and without a block rotation.</summary>
  /// <param name="rotation">The mount's rotation, degrees about X, Y and Z, applied after the anchor's.</param>
  /// <returns>Voxels of the block's north frame; null when the shape has no element with a size.</returns>
  internal static Cuboidf? Hull(
    Shape shape,
    MachineAnchor anchor,
    Vector3 rotation
  ) {
    float[] place = MachineAnchors.Compose(
      anchor,
      new Vec3f(),
      null,
      0f,
      null,
      rotation
    );
    var hull = new Cuboidf(
      float.MaxValue,
      float.MaxValue,
      float.MaxValue,
      float.MinValue,
      float.MinValue,
      float.MinValue
    );
    bool any = false;
    Walk(shape.Elements, place, [0d, 0d, 0d]);
    return any ? hull : null;

    void Walk(ShapeElement[]? elements, float[] parent, double[] offset) {
      foreach (ShapeElement element in elements ?? []) {
        double[] from = element.From ?? [0d, 0d, 0d];
        double[] to = element.To ?? from;
        double[] origin = element.RotationOrigin ?? [0d, 0d, 0d];
        float[] turned = (float[])parent.Clone();
        Mat4f.Translate(
          turned,
          turned,
          (float)(origin[0] + offset[0]) / 16f,
          (float)(origin[1] + offset[1]) / 16f,
          (float)(origin[2] + offset[2]) / 16f
        );
        Mat4f.RotateX(
          turned,
          turned,
          (float)element.RotationX * GameMath.DEG2RAD
        );
        Mat4f.RotateY(
          turned,
          turned,
          (float)element.RotationY * GameMath.DEG2RAD
        );
        Mat4f.RotateZ(
          turned,
          turned,
          (float)element.RotationZ * GameMath.DEG2RAD
        );
        Mat4f.Translate(
          turned,
          turned,
          -(float)(origin[0] + offset[0]) / 16f,
          -(float)(origin[1] + offset[1]) / 16f,
          -(float)(origin[2] + offset[2]) / 16f
        );
        if (to[0] > from[0] || to[1] > from[1] || to[2] > from[2])
          for (int corner = 0; corner < 8; corner++) {
            float[] at = Mat4f.MulWithVec4(
              turned,
              (float)(
                (corner & 1) == 0 ? from[0] + offset[0] : to[0] + offset[0]
              ) / 16f,
              (float)(
                (corner & 2) == 0 ? from[1] + offset[1] : to[1] + offset[1]
              ) / 16f,
              (float)(
                (corner & 4) == 0 ? from[2] + offset[2] : to[2] + offset[2]
              ) / 16f,
              1f
            );
            hull.X1 = Math.Min(hull.X1, at[0] * 16f);
            hull.Y1 = Math.Min(hull.Y1, at[1] * 16f);
            hull.Z1 = Math.Min(hull.Z1, at[2] * 16f);
            hull.X2 = Math.Max(hull.X2, at[0] * 16f);
            hull.Y2 = Math.Max(hull.Y2, at[1] * 16f);
            hull.Z2 = Math.Max(hull.Z2, at[2] * 16f);
            any = true;
          }
        Walk(
          element.Children,
          turned,
          [from[0] + offset[0], from[1] + offset[1], from[2] + offset[2]]
        );
      }
    }
  }
}
