using ExpandedLib.Assembling;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;
using Scene = ExpandedLib.Tests.HandAssemblyFixTests.Scene;

namespace ExpandedLib.Tests;

/// <summary>A laid part: set with the tool alone, spending the part and one use of the tool, and never taken off.</summary>
public class HandLaidTests {
  private static readonly BlockPos Cell = new(64, 16, 64, 0);
  private static readonly BlockPos Ground = new(64, 15, 64, 0);
  private static readonly BlockPos East = Cell.AddCopy(BlockFacing.EAST);

  private const string LaidSpec =
    """{"handAssembly":{"tool":"test:wrench-*","laid":true}}""";

  private static Scene Laid() {
    var scene = Scene.Standing(["ns", "we"], spec: LaidSpec);
    scene.Bolts(10);
    scene.Parts = 2;
    return scene;
  }

  // Fails when the wear is removed from the fix, or a second DamageItem is added beside it.
  [Fact]
  public void A_fix_in_survival_takes_one_part_and_one_tool_use_and_nothing_else() {
    var scene = Laid();

    AssemblyResult? result = scene.Fix("ns", Ground, BlockFacing.UP);

    Assert.Null(result);
    Assert.Equal(1, scene.Parts);
    Assert.Equal(10, scene.Carried);
    Assert.Equal(
      99,
      scene.Wrench.GetRemainingDurability(scene.Player.OffHandSlot.Itemstack)
    );
    Assert.True(scene.RecordAt(Cell).Fixed);
    Assert.Null(scene.RecordAt(Cell).FastenerAt(BlockFacing.NORTH));
  }

  // Fails when a joint made against a laid piece's neighbour is charged, so the pack is asked for the fastener.
  [Fact]
  public void A_fix_beside_a_neighbour_spends_no_fastener() {
    var scene = Laid();
    scene.Pipe(East, "we");
    scene.Bolts(0);

    AssemblyResult? result = scene.Fix("we", Ground, BlockFacing.UP);

    Assert.Null(result);
    Assert.Equal(1, scene.Parts);
  }

  // Fails when the tool check is skipped for a laid part.
  [Fact]
  public void No_tool_in_the_off_hand_refuses_needstool_and_takes_nothing() {
    var scene = Laid();
    scene.Player.HoldOffHand(null);

    AssemblyResult? result = scene.Fix("ns", Ground, BlockFacing.UP);

    Assert.Equal(HandAssemblyServer.NeedsTool, result!.Code);
    Assert.Equal(2, scene.Parts);
    Assert.Equal(10, scene.Carried);
    Assert.Equal(0, scene.World.GetBlock(Cell).Id);
  }

  // Fails when the creative branch takes the part, or asks the tool.
  [Fact]
  public void Creative_lays_the_part_taking_nothing_and_needing_no_tool() {
    var scene = Laid();
    scene.Player.GameMode = EnumGameMode.Creative;
    scene.Player.HoldOffHand(null);

    AssemblyResult? result = scene.Fix("ns", Ground, BlockFacing.UP);

    Assert.Null(result);
    Assert.Equal(2, scene.Parts);
    Assert.NotEqual(0, scene.World.GetBlock(Cell).Id);
    Assert.True(scene.RecordAt(Cell).Fixed);
  }

  // Fails when TakeOffPiece does not refuse a laid part.
  [Fact]
  public void A_take_off_packet_with_the_tool_in_the_main_hand_is_refused_notfixed_and_the_block_stands() {
    var scene = Laid();
    Assert.Null(scene.Fix("ns", Ground, BlockFacing.UP));
    scene.Player.Hold(new ItemStack(scene.Wrench));
    scene.Player.Sneaking = true;

    AssemblyResult? result = HandAssemblyServer.TakeOff(
      scene.World.World,
      scene.Player.Player,
      new AssemblyTakeOff {
        X = Cell.X,
        Y = Cell.Y,
        Z = Cell.Z,
      }
    );

    Assert.Equal(HandAssemblyServer.NotFixed, result!.Code);
    Assert.NotEqual(0, scene.World.GetBlock(Cell).Id);
  }

  // Fails when the control offers the take-off of a laid part.
  [Fact]
  public void The_control_sends_no_take_off_for_a_laid_part() {
    var scene = Laid();
    Assert.Null(scene.Fix("ns", Ground, BlockFacing.UP));
    scene.Player.Hold(new ItemStack(scene.Wrench));
    scene.Player.Sneaking = true;
    var driver = new HandAssemblyControlTests.Driver(
      scene,
      Scene.Select(Cell, BlockFacing.UP)
    ).Start();

    bool pressed = driver.Control.Press(
      scene.World.World,
      scene.Player.Player,
      Scene.Select(Cell, BlockFacing.UP),
      sneak: true
    );

    Assert.False(pressed);
    Assert.Empty(driver.Channel.Sent);
  }

  // Fails when a block the node names through IsValidNonNetworkConnection is not counted as a joined arm.
  [Fact]
  public void A_node_beside_a_block_it_names_joins_that_arm() {
    var scene = Scene.Standing(["we"], joins: "test:bed");
    scene.World.Place(
      Cell.AddCopy(BlockFacing.EAST),
      TestBlocks.Configure(new Block(), "test:bed", 700)
    );

    AssemblyCandidate we = Assert.Single(scene.Offer(Ground, BlockFacing.UP));

    Assert.Equal([BlockFacing.WEST], we.OpenArms);
    Assert.Equal(1, we.Joints);
  }
}
