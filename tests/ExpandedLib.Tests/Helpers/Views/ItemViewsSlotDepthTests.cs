using System.IO;
using System.Linq;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The slot depth of an item and a block drawn far behind their origin, and gate G19 slot.depth, on the views
/// depth fixture mod.</summary>
[Collection("ItemViews")]
public class ItemViewsSlotDepthTests {
  private static string Fixture =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Helpers",
      "Views",
      "Fixtures",
      "viewsdepth"
    );

  private static TestWorld World => GameWorlds.Get([Fixture]);

  private static ViewGroup Group(string code) =>
    ViewGates.Groups(World, "viewsdepth").Single(g => g.Codes.Contains(code));

  private static ModelTransform Unshifted(ModelTransform gui) {
    ModelTransform flat = gui.Clone();
    flat.Translation = new FastVec3f(gui.Translation.X, gui.Translation.Y, 0);
    return flat;
  }

  // Fails when the slot views leave the gui translation's z at 0: the kit and the slab then draw behind the slot
  // background; the rake fails when the shift sets the box centre alone, as its shaft reaches deeper behind it.
  [Theory]
  [InlineData("viewsdepth:deepkit")]
  [InlineData("viewsdepth:deepblock")]
  [InlineData("viewsdepth:deeprake")]
  public void A_shape_far_behind_its_origin_draws_in_front_of_the_slot_background(
    string code
  ) {
    GateReading reading = ViewGates.SlotDepth(Group(code));

    Assert.True(reading.Pass, reading.Detail);
  }

  // Fails when G19 always passes or counts the drawn area without its depth: the same view with no shift along z
  // draws behind the slot background.
  [Theory]
  [InlineData("viewsdepth:deepkit")]
  [InlineData("viewsdepth:deepblock")]
  public void G19_fails_the_slot_view_with_no_depth_shift(string code) {
    ViewGroup group = Group(code);

    GateReading reading = ViewGates.SlotDepth(
      group with {
        Gui = Unshifted(group.Gui),
      }
    );

    Assert.False(reading.Pass);
    Assert.True(reading.Value < ViewGates.SlotDepthFloor);
  }
}
