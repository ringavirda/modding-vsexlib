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
}
#endif
