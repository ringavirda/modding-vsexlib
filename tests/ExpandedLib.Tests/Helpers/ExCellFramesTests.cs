using ExpandedLib.Helpers;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="ExCellFrames.Turn"/>: the rotation a part takes from one face of a cell to another.</summary>
public class ExCellFramesTests {
  private static Vec3d Map(float[] m, double x, double y, double z) =>
    new(
      m[0] * x + m[4] * y + m[8] * z + m[12],
      m[1] * x + m[5] * y + m[9] * z + m[13],
      m[2] * x + m[6] * y + m[10] * z + m[14]
    );

  private static Vec3d Centre(BlockFacing f) =>
    new(
      0.5 + f.Normali.X / 2.0,
      0.5 + f.Normali.Y / 2.0,
      0.5 + f.Normali.Z / 2.0
    );

  // Fails when the adjacent case turns by -90 instead of +90, or any pair lands on the wrong face.
  [Fact]
  public void Turn_carries_the_centre_of_one_face_onto_another() {
    foreach (BlockFacing from in BlockFacing.ALLFACES)
      foreach (BlockFacing to in BlockFacing.ALLFACES) {
        float[] m = ExCellFrames.Turn(from, to);
        Vec3d c = Centre(from);
        Vec3d at = Map(m, c.X - 0.5, c.Y - 0.5, c.Z - 0.5);
        Vec3d want = Centre(to);

        Assert.Equal(want.X, at.X + 0.5, 4);
        Assert.Equal(want.Y, at.Y + 0.5, 4);
        Assert.Equal(want.Z, at.Z + 0.5, 4);
        Assert.Equal(0.5, new Vec3d(at.X, at.Y, at.Z).Length(), 4);
      }
  }

  // Fails when the same-face turn spins the part about its own face's axis instead of leaving it, which still carries the face centre onto itself.
  [Fact]
  public void Turn_to_the_same_face_is_the_identity() {
    foreach (BlockFacing f in BlockFacing.ALLFACES)
      Assert.Equal(Mat4f.Create(), ExCellFrames.Turn(f, f));
  }

  // Fails when Turn hands out one cached array per face pair, which a caller that edits it would corrupt for the next.
  [Fact]
  public void Turn_returns_a_new_array_each_call() =>
    Assert.NotSame(
      ExCellFrames.Turn(BlockFacing.NORTH, BlockFacing.EAST),
      ExCellFrames.Turn(BlockFacing.NORTH, BlockFacing.EAST)
    );
}
