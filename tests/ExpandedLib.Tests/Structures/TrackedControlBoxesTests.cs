#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A tracked control's selection box follows the principal's pose, is clipped to each cell it
/// spans, is turned by the structure angle, and leaves the collision alone.</summary>
public class TrackedControlBoxesTests
{
  private static CuboidfWithId? Turret(Cuboidf[] boxes) =>
    boxes.OfType<CuboidfWithId>().FirstOrDefault(b => b.Id == "turret");

  private static void AssertBox(Cuboidf expected, Cuboidf? actual)
  {
    Assert.NotNull(actual);
    Assert.Equal(expected.X1, actual.X1, 4);
    Assert.Equal(expected.Y1, actual.Y1, 4);
    Assert.Equal(expected.Z1, actual.Z1, 4);
    Assert.Equal(expected.X2, actual.X2, 4);
    Assert.Equal(expected.Y2, actual.Y2, 4);
    Assert.Equal(expected.Z2, actual.Z2, 4);
  }

  // Fails when the rest box is not used for a null pose.
  [Fact]
  public void Without_a_pose_the_box_sits_at_rest()
  {
    using var scene = new TrackScene();

    CuboidfWithId? box = Turret(scene.Selection(0));

    AssertBox(new Cuboidf(0.25f, 0.125f, 0.25f, 0.75f, 0.625f, 0.75f), box);
    Assert.Null(Turret(scene.Selection(1)));
  }

  // Fails when the frame is not lerped between the two keys.
  [Fact]
  public void Mid_frame_is_lerped_into_the_next_cell()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("feed", 5f);

    Assert.Null(Turret(scene.Selection(0)));
    AssertBox(
      new Cuboidf(0f, 0.125f, 0.25f, 0.5f, 0.625f, 0.75f),
      Turret(scene.Selection(1))
    );
  }

  // Fails when the box is not clipped to the cell, or a cell it only touches gets a box.
  [Fact]
  public void A_box_across_two_cells_is_clipped_to_each()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("feed", 10f);

    AssertBox(
      new Cuboidf(0.75f, 0.125f, 0.25f, 1f, 0.625f, 0.75f),
      Turret(scene.Selection(1))
    );
    AssertBox(
      new Cuboidf(0f, 0.125f, 0.25f, 0.25f, 0.625f, 0.75f),
      Turret(scene.Selection(2))
    );
    Assert.Null(Turret(scene.Selection(0)));
  }

  // Fails when the clipped box is not turned by the structure angle.
  [Fact]
  public void The_boxes_turn_with_the_angle()
  {
    using var scene = new TrackScene(90);
    scene.Entity.Pose = ("feed", 10f);
    Cuboidf north = new(0.75f, 0.125f, 0.25f, 1f, 0.625f, 0.75f);

    AssertBox(
      ExOrientation.RotateBoxes([north], 90)[0],
      Turret(scene.Selection(1))
    );
  }

  // Fails when a Hidden control is still composed.
  [Fact]
  public void A_hidden_control_is_dropped()
  {
    using var scene = new TrackScene();
    scene.Entity.States["turret"] = ControlState.Hidden;

    Assert.Null(Turret(scene.Selection(0)));
    Assert.Empty(ControlBoxes.BoxesOf(scene.Block, scene.Entity, "turret"));
    Assert.Single(
      scene.Selection(2).OfType<CuboidfWithId>(),
      b => b.Id == "tailstock"
    );
  }

  // Fails when an unknown clip is not answered with the rest box.
  [Fact]
  public void An_unknown_clip_gives_the_rest_box()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("nowhere", 9f);

    AssertBox(
      new Cuboidf(0.25f, 0.125f, 0.25f, 0.75f, 0.625f, 0.75f),
      Turret(scene.Selection(0))
    );
  }

  // Fails when the pose reaches the collision composition.
  [Fact]
  public void Collision_is_the_same_with_and_without_a_pose()
  {
    using var scene = new TrackScene();
    BlockPos pos = scene.Cell(1);
    Cuboidf[] rest = scene
      .Accessor.GetBlock(pos)
      .GetCollisionBoxes(scene.Accessor, pos);
    Cuboidf[] ownRest = ControlBoxes.Collision(
      scene.Block,
      scene.Accessor,
      TrackScene.PrincipalPos
    )!;

    scene.Entity.Pose = ("feed", 10f);
    Cuboidf[] posed = scene
      .Accessor.GetBlock(pos)
      .GetCollisionBoxes(scene.Accessor, pos);
    Cuboidf[] ownPosed = ControlBoxes.Collision(
      scene.Block,
      scene.Accessor,
      TrackScene.PrincipalPos
    )!;

    Assert.Equal(rest.Length, posed.Length);
    for (int i = 0; i < rest.Length; i++)
      AssertBox(rest[i], posed[i]);
    Assert.Equal(ownRest.Length, ownPosed.Length);
    for (int i = 0; i < ownRest.Length; i++)
      AssertBox(ownRest[i], ownPosed[i]);
  }

  // Fails when BoxesOf clips the tracked box to the footprint.
  [Fact]
  public void BoxesOf_returns_the_whole_box()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("feed", 10f);

    Cuboidf box = Assert.Single(
      ControlBoxes.BoxesOf(scene.Block, scene.Entity, "turret")
    );

    AssertBox(new Cuboidf(1.75f, 0.125f, 0.25f, 2.25f, 0.625f, 0.75f), box);
  }
}
#endif
