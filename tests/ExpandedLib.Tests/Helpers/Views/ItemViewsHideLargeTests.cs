using System.IO;
using ExpandedLib.Helpers;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The hide-large-objects setting through the load pass, on the views fixture mod.</summary>
[Collection("ItemViews")]
public class ItemViewsHideLargeTests {
  private static string Fixture =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Helpers",
      "Views",
      "Fixtures",
      "viewsfixture"
    );

  private static void AssertHidden(CollectibleObject c) {
    Assert.Equal(0, c.TpHandTransform.ScaleXYZ.X);
    Assert.Equal(0, c.FpHandTransform.ScaleXYZ.Y);
    Assert.Equal(0, c.TpOffHandTransform.ScaleXYZ.Z);
    Assert.Null(c.HeldRightTpIdleAnimation);
    Assert.Null(c.HeldRightReadyAnimation);
    Assert.Null(c.HeldLeftTpIdleAnimation);
    Assert.Null(c.HeldLeftReadyAnimation);
  }

  private static void AssertDrawn(CollectibleObject c) {
    Assert.NotEqual(0, c.TpHandTransform.ScaleXYZ.X);
    Assert.NotEqual(0, c.FpHandTransform.ScaleXYZ.X);
  }

  // Fails when the setting is not read: a long item and a multi-cell block then keep their hands.
  [Fact]
  public void With_the_setting_on_a_long_item_and_a_multicell_block_draw_nothing_in_hand() {
    using var world = new TestWorld();
    world.LoadAsGame([Fixture]);
    Item shaft = world.World.GetItem(
      new AssetLocation("viewsfixture:longshaft")
    );
    Block wide = world.World.GetBlock(
      new AssetLocation("viewsfixture:wideblock")
    );
    string gui = ViewGates.TransformKey(shaft.GuiTransform);
    string ground = ViewGates.TransformKey(wide.GroundTransform);
    try {
      ItemViewsPass.SetHideLarge(true);
      ItemViewsPass.Run(world.Api);

      AssertHidden(shaft);
      AssertHidden(wide);
      Assert.Equal(gui, ViewGates.TransformKey(shaft.GuiTransform));
      Assert.Equal(ground, ViewGates.TransformKey(wide.GroundTransform));
    } finally {
      ItemViewsPass.ResetForWorld();
    }
  }

  // Fails when the size test hides every collectible: an ingot and an offset bar stay drawn.
  [Fact]
  public void With_the_setting_on_a_short_item_and_a_single_cell_block_stay_drawn() {
    using var world = new TestWorld();
    world.LoadAsGame([Fixture]);
    try {
      ItemViewsPass.SetHideLarge(true);
      ItemViewsPass.Run(world.Api);

      AssertDrawn(
        world.World.GetItem(new AssetLocation("viewsfixture:plainbar"))
      );
      AssertDrawn(
        world.World.GetBlock(new AssetLocation("viewsfixture:offsetblock"))
      );
    } finally {
      ItemViewsPass.ResetForWorld();
    }
  }

  // Fails when a run with the setting off does not start from the original views: the hidden hands stay.
  [Fact]
  public void Switching_the_setting_off_again_gives_the_views_back() {
    using var world = new TestWorld();
    world.LoadAsGame([Fixture]);
    Item shaft = world.World.GetItem(
      new AssetLocation("viewsfixture:longshaft")
    );
    ModelTransform tp = shaft.TpHandTransform;
    try {
      ItemViewsPass.SetHideLarge(true);
      ItemViewsPass.Run(world.Api);
      ItemViewsPass.SetHideLarge(false);
      ItemViewsPass.Run(world.Api);

      AssertDrawn(shaft);
      Assert.Equal("exlib-longcarry2", shaft.HeldRightTpIdleAnimation);
      Assert.Equal(tp.ScaleXYZ.X, shaft.TpHandTransform.ScaleXYZ.X);
    } finally {
      ItemViewsPass.ResetForWorld();
    }
  }

  // Fails when the setting defaults on: the pass then hides without a choice.
  [Fact]
  public void The_setting_is_off_until_chosen() {
    Assert.Equal("off", new HideLargePreference().Default);
    using var world = new TestWorld();
    world.LoadAsGame([Fixture]);
    Item shaft = world.World.GetItem(
      new AssetLocation("viewsfixture:longshaft")
    );

    AssertDrawn(shaft);
    Assert.Equal("exlib-longcarry2", shaft.HeldRightTpIdleAnimation);
  }

  // Fails when Apply ignores its value: on does not set the flag and off does not clear it.
  [Fact]
  public void The_preference_sets_and_clears_the_flag() {
    try {
      new HideLargePreference().Apply("on");
      Assert.True(ItemViewsPass.HideLarge);
      new HideLargePreference().Apply("off");
      Assert.False(ItemViewsPass.HideLarge);
    } finally {
      ItemViewsPass.ResetForWorld();
    }
  }
}
