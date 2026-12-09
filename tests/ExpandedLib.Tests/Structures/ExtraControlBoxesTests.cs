#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The extra boxes an <see cref="IControlBoxSource"/> entity adds to a control join its selection, clipped
/// to each cell it spans, and leave the collision alone.</summary>
public class ExtraControlBoxesTests
{
  private static readonly Cuboidf Across = new(12f, 0f, 4f, 20f, 4f, 12f);

  private static CuboidfWithId[] Of(Cuboidf[] boxes, string id) =>
    boxes.OfType<CuboidfWithId>().Where(b => b.Id == id).ToArray();

  // Fails when the extra box is added whole instead of clipped to each cell, or dropped from a cell it spans.
  [Fact]
  public void An_extra_box_joins_its_control_clipped_per_cell()
  {
    using var scene = new TrackScene();
    scene.Entity.Extras["bed"] = [Across];

    CuboidfWithId first = Assert.Single(Of(scene.Selection(0), "bed"));
    CuboidfWithId second = Assert.Single(Of(scene.Selection(1), "bed"));

    Assert.Equal(0.75f, first.X1, 4);
    Assert.Equal(1f, first.X2, 4);
    Assert.Equal(0f, second.X1, 4);
    Assert.Equal(0.25f, second.X2, 4);
    Assert.Empty(Of(scene.Selection(2), "bed"));
  }

  // Fails when the extra box of one control is given to another.
  [Fact]
  public void An_extra_box_joins_only_its_control()
  {
    using var scene = new TrackScene();
    scene.Entity.Extras["bed"] = [Across];

    Assert.Empty(Of(scene.Selection(1), "tailstock"));
    Assert.Empty(Of(scene.Selection(1), "turret"));
  }

  // Fails when the extra boxes are added to the collision boxes.
  [Fact]
  public void An_extra_box_leaves_the_collision_alone()
  {
    using var scene = new TrackScene();
    BlockPos pos = scene.Cell(1);
    Cuboidf[] before = scene
      .Accessor.GetBlock(pos)
      .GetCollisionBoxes(scene.Accessor, pos);
    int own = ControlBoxes
      .Collision(scene.Block, scene.Accessor, TrackScene.PrincipalPos)!
      .Length;

    scene.Entity.Extras["bed"] = [Across];
    Cuboidf[] after = scene
      .Accessor.GetBlock(pos)
      .GetCollisionBoxes(scene.Accessor, pos);

    Assert.Equal(before.Length, after.Length);
    Assert.Equal(
      own,
      ControlBoxes
        .Collision(scene.Block, scene.Accessor, TrackScene.PrincipalPos)!
        .Length
    );
  }

  // Fails when a tracked control's extra box is dropped, or the whole-control boxes leave it out.
  [Fact]
  public void A_tracked_control_keeps_its_extra_box_beside_the_track()
  {
    using var scene = new TrackScene();
    scene.Entity.Extras["turret"] = [Across];

    Assert.Equal(2, Of(scene.Selection(0), "turret").Length);
    Assert.Equal(
      2,
      ControlBoxes.BoxesOf(scene.Block, scene.Entity, "turret").Length
    );
  }

  // Fails when a Hidden control still offers its extra boxes.
  [Fact]
  public void A_hidden_control_drops_its_extra_box()
  {
    using var scene = new TrackScene();
    scene.Entity.Extras["bed"] = [Across];
    scene.Entity.States["bed"] = ControlState.Hidden;

    Assert.Empty(Of(scene.Selection(1), "bed"));
  }

  // Fails when the extra box is not turned by the structure angle.
  [Fact]
  public void An_extra_box_turns_with_the_angle()
  {
    using var scene = new TrackScene(90);
    scene.Entity.Extras["bed"] = [Across];

    CuboidfWithId box = Assert.Single(Of(scene.Selection(1), "bed"));
    Cuboidf north = new(0f, 0f, 0.25f, 0.25f, 0.25f, 0.75f);

    Assert.Equal(ExOrientation.RotateBoxes([north], 90)[0].Z1, box.Z1, 4);
  }
}
#endif
