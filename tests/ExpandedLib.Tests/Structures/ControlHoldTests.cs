#if GAME_GE_1_22
using ExpandedLib.Blocks;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A click on a tracked control must lie in its box at the server's pose; a hold on it is latched
/// on its box id, kept while the aim or packet stays on the control, and relatched across cells.</summary>
public class ControlHoldTests
{
  private static string? Stored(TrackScene scene) =>
    scene.Player.Entity.Controls.HandUsingBlockSel?.SelectionBoxId;

  private static void Latch(TrackScene scene, int northX, string id) =>
    scene.Player.Entity.Controls.HandUsingBlockSel = scene.Sel(northX, id);

  #region Admits

  // Fails when a click inside the box is refused.
  [Fact]
  public void A_click_in_the_box_is_admitted()
  {
    using var scene = new TrackScene();

    Assert.True(
      ControlHold.Admits(
        scene.Block,
        scene.Entity,
        scene.Sel(0, "turret", 0.5),
        scene.Cell(0)
      )
    );
  }

  // Fails when the tolerance is not ClickToleranceVoxels per face, or is applied to the wrong side.
  [Fact]
  public void The_tolerance_is_one_and_a_half_voxels()
  {
    using var scene = new TrackScene();

    Assert.True(
      ControlHold.Admits(
        scene.Block,
        scene.Entity,
        scene.Sel(0, "turret", 0.75 + 1.4 / 16),
        scene.Cell(0)
      )
    );
    Assert.False(
      ControlHold.Admits(
        scene.Block,
        scene.Entity,
        scene.Sel(0, "turret", 0.75 + 1.6 / 16),
        scene.Cell(0)
      )
    );
  }

  // Fails when Admits tests the rest box instead of the pose, or reads the hit in the wrong cell.
  [Fact]
  public void The_box_is_the_one_at_the_pose_in_the_clicked_cell()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("feed", 10f);
    BlockSelection onCell1 = scene.Sel(1, "turret", 0.9);
    onCell1.Position = TrackScene.PrincipalPos.Copy();

    Assert.True(
      ControlHold.Admits(scene.Block, scene.Entity, onCell1, scene.Cell(1))
    );
    Assert.False(
      ControlHold.Admits(
        scene.Block,
        scene.Entity,
        scene.Sel(0, "turret", 0.5),
        scene.Cell(0)
      )
    );
  }

  // Fails when an untracked id is tested against boxes.
  [Fact]
  public void An_untracked_or_idless_click_is_admitted()
  {
    using var scene = new TrackScene();

    Assert.True(
      ControlHold.Admits(
        scene.Block,
        scene.Entity,
        scene.Sel(0, "bed", 0.99),
        scene.Cell(0)
      )
    );
    Assert.True(
      ControlHold.Admits(
        scene.Block,
        scene.Entity,
        scene.Sel(0, null, 0.99),
        scene.Cell(0)
      )
    );
  }

  // Fails when Route does not test Admits before the handlers.
  [Fact]
  public void Route_refuses_a_click_off_a_tracked_control()
  {
    using var scene = new TrackScene();
    bool ran = false;
    var router = new ControlRouter().On("turret", _ => true, _ => ran = true);

    bool far = router.Route(
      scene.Server,
      scene.Player.Player,
      scene.Sel(0, "turret", 0.95),
      scene.Cell(0)
    );

    Assert.False(far);
    Assert.False(ran);
    Assert.Null(Stored(scene));
  }

  // Fails when Route does not latch the hold on the id of a taken click, from the clicked cell.
  [Fact]
  public void Route_latches_a_taken_click_at_the_clicked_cell()
  {
    using var scene = new TrackScene();
    scene.Entity.Pose = ("feed", 10f);
    var router = new ControlRouter().On("turret", _ => true, _ => true);
    BlockSelection principalSel = scene.Sel(0, "turret", 0.9);
    principalSel.Position = TrackScene.PrincipalPos.Copy();

    bool taken = router.Route(
      scene.Server,
      scene.Player.Player,
      principalSel,
      scene.Cell(1)
    );

    Assert.True(taken);
    Assert.Equal("turret", Stored(scene));
    Assert.Equal(
      scene.Cell(1),
      scene.Player.Entity.Controls.HandUsingBlockSel.Position
    );
  }

  #endregion

  #region Latched

  // Fails when the stored latch is not preferred, or the selection is not the fallback.
  [Fact]
  public void Latched_is_the_stored_id_else_the_selections()
  {
    using var scene = new TrackScene();
    BlockSelection sel = scene.Sel(0, "bed");

    Assert.Equal(
      "bed",
      ControlHold.Latched(scene.Server, scene.Player.Player, sel)
    );
    Latch(scene, 0, "turret");
    Assert.Equal(
      "turret",
      ControlHold.Latched(scene.Server, scene.Player.Player, sel)
    );
  }

  #endregion

  #region Keeps

  // Fails when the server compares anything but the step's id with the latch.
  [Fact]
  public void The_server_keeps_while_the_step_names_the_latch()
  {
    using var scene = new TrackScene();
    Latch(scene, 0, "turret");

    Assert.True(
      ControlHold.Keeps(
        scene.Block,
        scene.Server,
        TrackScene.PrincipalPos,
        scene.Player.Player,
        scene.Sel(1, "turret")
      )
    );
    Assert.False(
      ControlHold.Keeps(
        scene.Block,
        scene.Server,
        TrackScene.PrincipalPos,
        scene.Player.Player,
        scene.Sel(1, "bed")
      )
    );
    Assert.False(
      ControlHold.Keeps(
        scene.Block,
        scene.Server,
        TrackScene.PrincipalPos,
        scene.Player.Player,
        scene.Sel(1, null)
      )
    );
  }

  // Fails when a Hidden, unknown or missing latch is kept.
  [Fact]
  public void A_hidden_unknown_or_missing_latch_is_not_kept()
  {
    using var scene = new TrackScene();
    BlockPos pos = TrackScene.PrincipalPos;
    Player(scene, out IPlayer who);

    Assert.False(
      ControlHold.Keeps(scene.Block, scene.Server, pos, who, scene.Sel(0, null))
    );
    Latch(scene, 0, "ghost");
    Assert.False(
      ControlHold.Keeps(
        scene.Block,
        scene.Server,
        pos,
        who,
        scene.Sel(0, "ghost")
      )
    );
    Latch(scene, 0, "turret");
    scene.Entity.States["turret"] = ControlState.Hidden;
    Assert.False(
      ControlHold.Keeps(
        scene.Block,
        scene.Server,
        pos,
        who,
        scene.Sel(0, "turret")
      )
    );
  }

  // Fails when the client keeps on no aim, or ignores an aim with the latched id.
  [Fact]
  public void The_client_keeps_on_the_latched_id_and_not_on_no_aim()
  {
    using var scene = new TrackScene();
    IWorldAccessor client = scene.Client();
    Latch(scene, 0, "turret");

    scene.Player.Player.CurrentBlockSelection.Returns((BlockSelection)null!);
    Assert.False(
      ControlHold.Keeps(
        scene.Block,
        client,
        TrackScene.PrincipalPos,
        scene.Player.Player,
        scene.Sel(0, null)
      )
    );
    scene.Player.Player.CurrentBlockSelection.Returns(scene.Sel(1, "turret"));
    Assert.True(
      ControlHold.Keeps(
        scene.Block,
        client,
        TrackScene.PrincipalPos,
        scene.Player.Player,
        scene.Sel(1, "turret")
      )
    );
  }

  // Fails when the client keeps on any other id without the pick ray passing the control.
  [Fact]
  public void The_client_drops_an_aim_on_another_control_off_the_ray()
  {
    using var scene = new TrackScene();
    IWorldAccessor client = scene.Client();
    Latch(scene, 0, "turret");
    scene.Player.Player.CurrentBlockSelection.Returns(
      scene.Sel(2, "tailstock")
    );

    Assert.False(
      ControlHold.Keeps(
        scene.Block,
        client,
        TrackScene.PrincipalPos,
        scene.Player.Player,
        scene.Sel(2, "tailstock")
      )
    );
  }

  #endregion

  #region Relatch

  // Fails when the server clears or refuses on a different cell, or drops the latched id.
  [Fact]
  public void The_server_relatches_on_a_different_cell()
  {
    using var scene = new TrackScene();
    Latch(scene, 0, "turret");

    bool refused = ControlHold.Relatch(
      scene.Block,
      scene.Server,
      scene.Player.Player,
      TrackScene.PrincipalPos,
      scene.Sel(1, null),
      EnumItemUseCancelReason.MovedAway
    );

    Assert.True(refused);
    Assert.Equal("turret", Stored(scene));
    Assert.Equal(
      scene.Cell(1),
      scene.Player.Entity.Controls.HandUsingBlockSel.Position
    );
  }

  // Fails when the cancel on the stored cell is refused, or the latch is not cleared.
  [Fact]
  public void The_server_lets_a_cancel_on_the_stored_cell_stand_and_clears_the_latch()
  {
    using var scene = new TrackScene();
    Latch(scene, 1, "turret");

    bool refused = ControlHold.Relatch(
      scene.Block,
      scene.Server,
      scene.Player.Player,
      TrackScene.PrincipalPos,
      scene.Sel(1, null),
      EnumItemUseCancelReason.MovedAway
    );

    Assert.False(refused);
    Assert.Null(scene.Player.Entity.Controls.HandUsingBlockSel);
  }

  // Fails when ReleasedMouse or an untracked latch is refused.
  [Fact]
  public void Only_a_moved_away_hold_on_a_tracked_control_is_relatched()
  {
    using var scene = new TrackScene();
    Latch(scene, 0, "turret");
    Assert.False(
      ControlHold.Relatch(
        scene.Block,
        scene.Server,
        scene.Player.Player,
        TrackScene.PrincipalPos,
        scene.Sel(1, null),
        EnumItemUseCancelReason.ReleasedMouse
      )
    );
    Assert.Equal(
      scene.Cell(0),
      scene.Player.Entity.Controls.HandUsingBlockSel.Position
    );

    Latch(scene, 0, "bed");
    Assert.False(
      ControlHold.Relatch(
        scene.Block,
        scene.Server,
        scene.Player.Player,
        TrackScene.PrincipalPos,
        scene.Sel(1, null),
        EnumItemUseCancelReason.MovedAway
      )
    );
    Assert.Equal(
      scene.Cell(0),
      scene.Player.Entity.Controls.HandUsingBlockSel.Position
    );
  }

  // Fails when the client refuses without the aim on the structure and the control, or does not store the aim.
  [Fact]
  public void The_client_relatches_on_an_aim_on_the_control()
  {
    using var scene = new TrackScene();
    IWorldAccessor client = scene.Client();
    Latch(scene, 0, "turret");
    scene.Player.Player.CurrentBlockSelection.Returns(scene.Sel(1, "turret"));

    bool refused = ControlHold.Relatch(
      scene.Block,
      client,
      scene.Player.Player,
      TrackScene.PrincipalPos,
      scene.Sel(0, null),
      EnumItemUseCancelReason.MovedAway
    );

    Assert.True(refused);
    Assert.Equal(
      scene.Cell(1),
      scene.Player.Entity.Controls.HandUsingBlockSel.Position
    );
    Assert.Equal("turret", Stored(scene));
  }

  // Fails when the client refuses an aim off the structure.
  [Fact]
  public void The_client_lets_a_cancel_off_the_structure_stand()
  {
    using var scene = new TrackScene();
    IWorldAccessor client = scene.Client();
    Latch(scene, 0, "turret");
    scene.Player.Player.CurrentBlockSelection.Returns(
      new BlockSelection
      {
        Position = new BlockPos(40, 5, 40),
        SelectionBoxId = "turret",
      }
    );

    Assert.False(
      ControlHold.Relatch(
        scene.Block,
        client,
        scene.Player.Player,
        TrackScene.PrincipalPos,
        scene.Sel(0, null),
        EnumItemUseCancelReason.MovedAway
      )
    );
  }

  #endregion

  private static void Player(TrackScene scene, out IPlayer who) =>
    who = scene.Player.Player;
}
#endif
