using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The turn sense <see cref="MPAnim.FaceSign"/> gives a part, against the sign
/// <see cref="BEBehaviorMPFillerPort.DrivenAngleRad"/> applies and against a vanilla axle.</summary>
public class MPAnimFaceSignTests {
  private const float Angle = 0.5f;

  private sealed class Host : BlockEntity;

  // Fails when the sign is flipped for north: FaceSign then differs from the port's driven angle there.
  [Fact]
  public void FaceSign_matches_the_driven_angle_of_a_port_on_every_face() {
    foreach (BlockFacing face in BlockFacing.ALLFACES) {
      var port = MechPower.Attach(
        new Host(),
        new BEBehaviorMPFillerPort(new BlockEntityStructureFiller()),
        MechPower.Network(1f)
      );
      port.Network!.AngleRad = Angle;
      port.ConfigureFromFiller(null, face, null);
      port.SetOrientations();

      Assert.Equal(MPAnim.FaceSign(face) * Angle, port.DrivenAngleRad, 5);
    }
  }

  // Vanilla's axle turns about its axis by the run's angle times AxisSign (we -x, ns -z, ud +y).
  [Theory]
  [InlineData("east", 1, 0, 0, -1)]
  [InlineData("west", -1, 0, 0, -1)]
  [InlineData("north", 0, 0, -1, -1)]
  [InlineData("south", 0, 0, 1, -1)]
  [InlineData("up", 0, 1, 0, 1)]
  [InlineData("down", 0, -1, 0, 1)]
  public void FaceSign_is_the_negated_vanilla_axle_sign_along_the_face(
    string face,
    int nx,
    int ny,
    int nz,
    int axleSign
  ) {
    int along = axleSign * (nx + ny + nz);

    Assert.Equal(-along, MPAnim.FaceSign(BlockFacing.FromCode(face)));
  }

  [Fact]
  public void FaceSign_is_plus_one_on_east_south_and_down_and_minus_one_on_the_others() {
    Assert.Equal(1, MPAnim.FaceSign(BlockFacing.EAST));
    Assert.Equal(1, MPAnim.FaceSign(BlockFacing.SOUTH));
    Assert.Equal(1, MPAnim.FaceSign(BlockFacing.DOWN));
    Assert.Equal(-1, MPAnim.FaceSign(BlockFacing.WEST));
    Assert.Equal(-1, MPAnim.FaceSign(BlockFacing.NORTH));
    Assert.Equal(-1, MPAnim.FaceSign(BlockFacing.UP));
  }
}
