using Vintagestory.API.MathTools;

namespace ExpandedLib.Helpers;

/// <summary>Frames for parts that stand on a face of a cell: 16-float column-major <see cref="Mat4f"/> rotations in world axes about the cell centre, as <c>HandFitMesh.Frame</c> and <c>TurningPart.Frame</c> read them.</summary>
public static class ExCellFrames {
  /// <summary>The rotation that carries a part standing on face <paramref name="from"/> onto face <paramref name="to"/>.</summary>
  /// <param name="from">The face the part is modelled on.</param>
  /// <param name="to">The face it is to stand on.</param>
  /// <returns>A new 16-float matrix, applied about the cell centre (it is a pure rotation: compose it as T(0.5) * frame * T(-0.5) on cell coordinates). The identity for the same face; 90 degrees about the axis normal to both for adjacent faces; 180 degrees about Y for north/south and east/west, about X for up/down.</returns>
  public static float[] Turn(BlockFacing from, BlockFacing to) {
    float[] m = Mat4f.Create();
    if (from == to)
      return m;
    if (from.Opposite == to) {
      if (from.Axis == EnumAxis.Y)
        Mat4f.RotateX(m, m, GameMath.PI);
      else
        Mat4f.RotateY(m, m, GameMath.PI);
      return m;
    }
    Vec3i f = from.Normali;
    Vec3i t = to.Normali;
    int x = f.Y * t.Z - f.Z * t.Y;
    int y = f.Z * t.X - f.X * t.Z;
    int z = f.X * t.Y - f.Y * t.X;
    float quarter = GameMath.PIHALF;
    if (x != 0)
      Mat4f.RotateX(m, m, x * quarter);
    else if (y != 0)
      Mat4f.RotateY(m, m, y * quarter);
    else
      Mat4f.RotateZ(m, m, z * quarter);
    return m;
  }
}
