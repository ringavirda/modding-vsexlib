#if GAME_GE_1_22
using System;
using System.IO;
using System.Text;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Setups;

internal sealed class SetupControlBlock : Block
{
  public string? Seen;
  public Vec3d? Hit;
  public int Index = -1;
  public BlockFacing? Face;

  public override Cuboidf[] GetSelectionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) =>
    [
      new CuboidfWithId(new Cuboidf(0.25f, 0.5f, 0.25f, 0.75f, 1f, 0.5f))
      {
        Id = "handle",
      },
      new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f),
    ];

  public override bool OnBlockInteractStart(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel
  )
  {
    Seen = blockSel.SelectionBoxId;
    Hit = blockSel.HitPosition;
    Index = blockSel.SelectionBoxIndex;
    Face = blockSel.Face;
    return true;
  }

  public override string GetPlacedBlockInfo(
    IWorldAccessor world,
    BlockPos pos,
    IPlayer forPlayer
  ) => $"Reads: {forPlayer.CurrentBlockSelection?.SelectionBoxId ?? "body"}";
}

internal sealed class SetupControlEntity : BlockEntity
{
  public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc) =>
    dsc.AppendLine(
      $"Reads: {forPlayer.CurrentBlockSelection?.SelectionBoxId ?? "body"}"
    );
}

/// <summary>The <c>control</c> key of the <c>interact</c> and <c>expect</c> <c>info</c> steps: the click lands on
/// the named control's box, and the info reads that box (setups.md, What the harness runs).</summary>
[Collection("Setups")]
public class SetupControlTests
{
  private static readonly string FixturePath = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Setups",
    "Fixtures",
    "SetupControl"
  );

  private const string Valve =
    "{\"place\": {\"id\": \"valve\", \"code\": \"setupcontrol:valve\", \"at\": [0, 0, 0]}}";

  private static SetupScene Build(string steps, string extra = "") =>
    SetupScene.Build(
      SetupFile.Parse(
        "{\"setup\": \"t\", \"description\": \"d\", \"mods\": [\"setupcontrol\"], \"steps\": "
          + steps
          + ", \"seconds\": 10, \"record\": {}"
          + extra
          + "}",
        "t.json"
      ),
      [FixturePath],
      null,
      w =>
      {
        SetupHoldTests.Register(w);
        w.RegisterClass("SetupControlBlock", typeof(SetupControlBlock))
          .RegisterClass("SetupControlEntity", typeof(SetupControlEntity))
          .RegisterBlockEntityFactory(
            "SetupControlEntity",
            () => new SetupControlEntity()
          );
      }
    );

  // Fails when the interact step drops the control key, so the click lands on the body with no id.
  [Fact]
  public void A_setup_interact_on_a_control_hands_its_id_to_the_block()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", {\"interact\": {\"at\": {\"of\": \"valve\"}, \"control\": \"handle\", \"returns\": true}}]"
    );

    Assert.Equal(
      "handle",
      Assert
        .IsType<SetupControlBlock>(
          scene.World.GetBlock(scene.PositionOf("valve"))
        )
        .Seen
    );
  }

  // Fails when the info step reads the body's line for a control, or a body info step after a control one
  // still looks at that control.
  [Fact]
  public void A_setup_expect_info_with_a_control_reads_that_controls_line()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", {\"expect\": {\"at\": [0, 0, 0], \"info\": \"^Reads: handle$\", \"control\": \"handle\"}}"
        + ", {\"expect\": {\"at\": [0, 0, 0], \"info\": \"^Reads: body$\"}}]"
    );

    Assert.NotNull(scene);
  }

  // Fails when the interact step drops the hit and the block reads the box's face centre.
  [Fact]
  public void A_setup_interact_with_a_hit_hands_that_point_to_the_block()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", {\"interact\": {\"at\": {\"of\": \"valve\"}, \"control\": \"handle\", \"hit\": [0.3, 0.6, 0.45]}}]"
    );

    Vec3d? hit = Assert
      .IsType<SetupControlBlock>(
        scene.World.GetBlock(scene.PositionOf("valve"))
      )
      .Hit;
    Assert.Equal(new Vec3d(0.3, 0.6, 0.45), hit);
  }

  // Fails when a hit with no control is let through to click the body.
  [Fact]
  public void A_hit_without_a_control_fails_the_step()
  {
    Exception e = Assert.ThrowsAny<Exception>(() =>
      Build(
        "["
          + Valve
          + ", {\"interact\": {\"at\": {\"of\": \"valve\"}, \"hit\": [0.5, 0.5, 0.5]}}]"
      )
    );
    Assert.Contains("interact).hit:", e.Message);
    Assert.Contains("needs \"control\"", e.Message);
  }

  // Fails when a hit off the control's box is let through.
  [Fact]
  public void A_hit_outside_the_box_fails_the_step_with_its_bounds()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "["
          + Valve
          + ", {\"interact\": {\"at\": {\"of\": \"valve\"}, \"control\": \"handle\", \"hit\": [0.9, 0.6, 0.4]}}]"
      )
    );
    Assert.Contains("x 0.25 to 0.75", e.Message);
  }

  // Fails when an unknown control id is not refused with the ids of the block named.
  [Fact]
  public void An_unknown_control_fails_the_interact_step()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "["
          + Valve
          + ", {\"interact\": {\"at\": {\"of\": \"valve\"}, \"control\": \"nope\"}}]"
      )
    );
    Assert.Contains("has no control \"nope\"", e.Message);
  }

  private const string Ray = ", \"aim\": \"ray\"";

  private static string Wall(int x, int y) =>
    "{\"place\": {\"code\": \"setupcontrol:wall\", \"at\": ["
    + x
    + ", "
    + y
    + ", 0]}}";

  private static string Click(string extra) =>
    ", {\"interact\": {\"at\": {\"of\": \"valve\"}" + extra + "}}";

  private static SetupControlBlock Valved(SetupScene scene) =>
    Assert.IsType<SetupControlBlock>(
      scene.World.GetBlock(scene.PositionOf("valve"))
    );

  // Fails when the ray mode sends the selection of the wrong box or a hit that is not on the control's top face.
  [Fact]
  public void A_ray_reaches_an_open_control_and_sends_its_box()
  {
    using SetupScene scene = Build(
      "[" + Valve + Click(", \"control\": \"handle\", \"face\": \"u\"") + "]",
      Ray
    );

    SetupControlBlock valve = Valved(scene);
    Assert.Equal("handle", valve.Seen);
    Assert.Equal(0, valve.Index);
    Assert.Equal(0.5, valve.Hit!.X, 6);
    Assert.Equal(1.0, valve.Hit.Y, 6);
    Assert.Equal(0.375, valve.Hit.Z, 6);
  }

  // Fails when FirstHit skips other boxes (always returns the target), so a block above the control is ignored.
  [Fact]
  public void A_ray_blocked_by_another_block_fails_naming_it()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "["
          + Valve
          + ", "
          + Wall(0, 1)
          + Click(", \"control\": \"handle\", \"face\": \"u\"")
          + "]",
        Ray
      )
    );

    Assert.Contains("control \"handle\"", e.Message);
    Assert.Contains("up: handle of (0, 1, 0) (setupcontrol:wall", e.Message);
  }

  // Fails when FirstHit skips other boxes, so the body box under the control is ignored from below.
  [Fact]
  public void A_ray_blocked_by_the_blocks_own_body_names_the_body()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "[" + Valve + Click(", \"control\": \"handle\", \"face\": \"d\"") + "]",
        Ray
      )
    );

    Assert.Contains("down: body of (0, 0, 0) (setupcontrol:valve", e.Message);
  }

  // Fails when the face is ignored and all six sides are tried: the east is blocked, the north and top are open.
  [Fact]
  public void A_given_face_is_the_only_side_tried()
  {
    string wall = ", " + Wall(1, 0);
    using SetupScene north = Build(
      "["
        + Valve
        + wall
        + Click(", \"control\": \"handle\", \"face\": \"n\"")
        + "]",
      Ray
    );
    Assert.Equal("handle", Valved(north).Seen);

    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "["
          + Valve
          + wall
          + Click(", \"control\": \"handle\", \"face\": \"e\"")
          + "]",
        Ray
      )
    );
    Assert.Contains("east: handle of (1, 0, 0) (setupcontrol:wall", e.Message);
    Assert.DoesNotContain("up:", e.Message);
  }

  // Fails when the ray mode is applied to a setup that does not ask for it: direct mode clicks the hidden control.
  [Fact]
  public void Direct_aim_clicks_a_blocked_control()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", "
        + Wall(0, 1)
        + Click(", \"control\": \"handle\", \"face\": \"u\"")
        + "]",
      ", \"aim\": \"direct\""
    );

    Assert.Equal("handle", Valved(scene).Seen);
  }

  // Fails when a step's own "aim": "ray" is ignored in a direct file: the blocked control is clicked.
  [Fact]
  public void A_step_aim_ray_in_a_direct_file_is_blocked_by_the_wall_above()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "["
          + Valve
          + ", "
          + Wall(0, 1)
          + Click(
            ", \"control\": \"handle\", \"face\": \"u\", \"aim\": \"ray\""
          )
          + "]"
      )
    );

    Assert.Contains("up: handle of (0, 1, 0) (setupcontrol:wall", e.Message);
  }

  // Fails when a step's "aim": "direct" is ignored in a ray file: the wall above stops the click.
  [Fact]
  public void A_step_aim_direct_in_a_ray_file_clicks_the_blocked_control()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", "
        + Wall(0, 1)
        + Click(
          ", \"control\": \"handle\", \"face\": \"u\", \"aim\": \"direct\""
        )
        + "]",
      Ray
    );

    Assert.Equal("handle", Valved(scene).Seen);
  }

  // Fails when a step aim other than direct or ray is accepted.
  [Fact]
  public void An_unknown_step_aim_fails_preflight_naming_both()
  {
    Exception e = Assert.ThrowsAny<Exception>(() =>
      Build("[" + Valve + Click(", \"aim\": \"laser\"") + "]")
    );

    Assert.Contains("interact).aim:", e.Message);
    Assert.Contains("\"laser\" is not \"direct\" or \"ray\"", e.Message);
  }

  // Fails when an aim other than direct or ray is accepted.
  [Fact]
  public void An_unknown_aim_fails_preflight_naming_both()
  {
    Exception e = Assert.ThrowsAny<Exception>(() =>
      Build("[" + Valve + "]", ", \"aim\": \"laser\"")
    );

    Assert.Contains("\"laser\" is not \"direct\" or \"ray\"", e.Message);
  }

  // Fails when the ray mode without a control sends the face centre of the cell regardless of what lies above.
  [Fact]
  public void A_ray_without_a_control_hits_the_cells_box()
  {
    using SetupScene scene = Build("[" + Valve + Click("") + "]", Ray);

    Assert.Equal("handle", Valved(scene).Seen);
  }

  // Fails when the body ray of a cell with a block above it is let through to a box of the cell.
  [Fact]
  public void A_ray_without_a_control_blocked_from_above_fails()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build("[" + Valve + ", " + Wall(0, 1) + Click("") + "]", Ray)
    );

    Assert.Contains("not reached by ray from up", e.Message);
  }

  // Fails when a ray-mode info expect without a control reads the entity's info with the player looking away: it reads "body", not the box the ray enters.
  [Fact]
  public void A_ray_info_without_a_control_reads_the_box_the_ray_enters()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", {\"expect\": {\"at\": {\"of\": \"valve\"}, \"info\": \"^Reads: handle$\"}}]",
      Ray
    );

    Assert.NotNull(scene);
  }

  // Fails when direct mode stops reading the entity's info with the player looking away.
  [Fact]
  public void A_direct_info_without_a_control_reads_the_body()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", {\"expect\": {\"at\": {\"of\": \"valve\"}, \"info\": \"^Reads: body$\"}}]"
    );

    Assert.NotNull(scene);
  }

  private static string Eyed(string eye, string extra = "") =>
    Click(", \"control\": \"handle\", \"eye\": " + eye + extra);

  // Fails when the eye segment is replaced by the axis ray: the wall above the valve blocks the control, and the
  // eye below the wall's underside is not reached.
  [Fact]
  public void An_eye_reaches_a_control_the_axis_ray_cannot()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "["
          + Valve
          + ", "
          + Wall(0, 1)
          + Click(", \"control\": \"handle\", \"face\": \"u\"")
          + "]",
        Ray
      )
    );
    Assert.Contains("up: handle of (0, 1, 0) (setupcontrol:wall", e.Message);

    using SetupScene scene = Build(
      "[" + Valve + ", " + Wall(0, 1) + Eyed("[3, 0.9, 0.375]") + "]",
      Ray
    );
    SetupControlBlock valve = Valved(scene);
    Assert.Equal("handle", valve.Seen);
    Assert.Equal(BlockFacing.EAST, valve.Face);
    Assert.Equal(0.75, valve.Hit!.X, 6);
    Assert.Equal(0.765, valve.Hit.Y, 6);
    Assert.Equal(0.375, valve.Hit.Z, 6);
  }

  // Fails when the face sent is the axis side instead of the side the segment enters through: from above and to the
  // east of the handle's box the segment meets the east side at x 0.75 first, from higher up the top.
  [Fact]
  public void An_eye_enters_by_the_side_the_geometry_gives()
  {
    using SetupScene east = Build(
      "[" + Valve + Eyed("[2, 1.75, 0.375]") + "]",
      Ray
    );
    Assert.Equal(BlockFacing.EAST, Valved(east).Face);
    Assert.Equal(0.75, Valved(east).Hit!.X, 6);

    using SetupScene top = Build(
      "[" + Valve + Eyed("[1, 3, 0.375]") + "]",
      Ray
    );
    Assert.Equal(BlockFacing.UP, Valved(top).Face);
    Assert.Equal(1.0, Valved(top).Hit!.Y, 6);
  }

  // Fails when the reach is not checked: an eye 5.25 blocks from the entry is accepted.
  [Fact]
  public void An_eye_past_the_picking_range_fails_naming_the_distance()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build("[" + Valve + Eyed("[6, 0.75, 0.375]") + "]", Ray)
    );

    Assert.Contains("5.25 blocks from the eye", e.Message);
    Assert.Contains("reach of 4.5", e.Message);

    using SetupScene near = Build(
      "[" + Valve + Eyed("[5.2, 0.75, 0.375]") + "]",
      Ray
    );
    Assert.Equal("handle", Valved(near).Seen);
  }

  // Fails when an eye without a control aims anywhere but a box of the cell: the body click enters the east side.
  [Fact]
  public void An_eye_without_a_control_aims_at_the_cells_boxes()
  {
    using SetupScene scene = Build(
      "[" + Valve + Click(", \"eye\": [3, 0.75, 0.375]") + "]",
      Ray
    );

    Assert.Equal(BlockFacing.EAST, Valved(scene).Face);
    Assert.Equal(0, Valved(scene).Index);
  }

  // Fails when an eye with a face is accepted.
  [Fact]
  public void An_eye_with_a_face_is_refused()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "[" + Valve + Eyed("[3, 0.9, 0.375]", ", \"face\": \"u\"") + "]",
        Ray
      )
    );

    Assert.Contains("\"eye\" and \"face\"", e.Message);
  }

  // Fails when an eye in direct aim is accepted and silently ignored.
  [Fact]
  public void An_eye_needs_the_ray_aim()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build("[" + Valve + Eyed("[3, 0.9, 0.375]") + "]")
    );

    Assert.Contains("needs \"aim\": \"ray\"", e.Message);
  }

  // Fails when the eye's ray check reads the file's aim only: a step's own ray aim in a direct file is refused.
  [Fact]
  public void An_eye_with_the_steps_own_ray_aim_is_accepted_in_a_direct_file()
  {
    using SetupScene scene = Build(
      "["
        + Valve
        + ", "
        + Wall(0, 1)
        + Eyed("[3, 0.9, 0.375]", ", \"aim\": \"ray\"")
        + "]"
    );

    Assert.Equal(BlockFacing.EAST, Valved(scene).Face);
  }

  // Fails when the eye's ray check reads the file's aim only: a step's direct aim in a ray file is accepted.
  [Fact]
  public void An_eye_with_the_steps_own_direct_aim_is_refused_in_a_ray_file()
  {
    InvalidOperationException e = Assert.Throws<InvalidOperationException>(() =>
      Build(
        "[" + Valve + Eyed("[3, 0.9, 0.375]", ", \"aim\": \"direct\"") + "]",
        Ray
      )
    );

    Assert.Contains("needs \"aim\": \"ray\"", e.Message);
  }
}
#endif
