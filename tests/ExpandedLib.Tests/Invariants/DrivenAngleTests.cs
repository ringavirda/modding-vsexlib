using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The sense a filler port gives the axle it couples, face by face.</summary>
public class DrivenAngleTests {
  // Fails when the leading minus of DrivenAngleRad is dropped: every face reads the raw network angle.
  [Theory]
  [MemberData(nameof(Faces))]
  public void A_ports_driven_angle_is_the_axis_sign_times_the_network_angle(
    string face
  ) {
    BlockFacing facing = BlockFacing.FromCode(face)!;
    var be = new BlockEntityStructureFiller();
    var port = MechPower.Attach(
      be,
      new BEBehaviorMPFillerPort(be),
      MechPower.Network(0.3f)
    );
    port.ConfigureFromFiller(null, facing, null);
    port.SetOrientations();
    port.Network!.AngleRad = 1f;
    Vec3i n = facing.Normali;

    float sign = -(
      port.AxisSign[0] * n.X + port.AxisSign[1] * n.Y + port.AxisSign[2] * n.Z
    );

    Assert.NotEqual(0f, sign);
    Assert.NotEqual(0f, port.CurrentAngleRad);
    Assert.Equal(sign * port.CurrentAngleRad, port.DrivenAngleRad, 5);
  }

  public static TheoryData<string> Faces() =>
    new() { "north", "east", "south", "west", "up", "down" };
}
