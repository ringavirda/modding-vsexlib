using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The postfix on the vanilla placed-block info: an exlib block's and a dependent mod's
/// placed text carries no description, the item tooltip keeps it, and a block of any other domain
/// keeps both.</summary>
[Collection(ExHarmonyCollection.Name)]
public class PlacedDescriptionTests {
  private static readonly BlockPos Cell = new(64, 64, 64);

  private static HarmonyFixture Patched() =>
    new("exlibtest.placeddescription", typeof(PlacedDescriptionPatch).Assembly);

  private static void Describe(string domain, string path, string text) {
    TestLang.Init();
    TestLang
      .Service.GetMatching($"{domain}:blockdesc-{path}", Arg.Any<object[]>())
      .Returns(text);
  }

  private static string PlacedInfo(string domain, string path, int id) {
    var world = new TestWorld();
    world.Mods.Add("exlib", "1.0.0");
    world.Mods.Add("dependent", "1.0.0", true, "exlib");
    world.Mods.Add("independent", "1.0.0");
    PlacedDescriptionPatch.Resolve(world.Mods);
    try {
      using var fixture = Patched();
      using (world) {
        var block = TestBlocks.Configure(new Block(), $"{domain}:{path}", id);
        world.Place(Cell, block);
        return block.GetPlacedBlockInfo(
          world.World,
          Cell,
          world.Player().Player
        );
      }
    } finally {
      PlacedDescriptionPatch.Resolve(new TestModLoader());
    }
  }

  // Fails when the postfix leaves the description in an exlib block's placed info.
  [Fact]
  public void A_placed_exlib_block_prints_no_description() {
    Describe("exlib", "pdplaced", "A block that does a thing.");

    Assert.Equal("", PlacedInfo("exlib", "pdplaced", 1));
  }

  // Fails when the domain set is exlib's alone: a dependent mod's block keeps its description.
  [Fact]
  public void A_placed_block_of_a_dependent_mod_prints_no_description() {
    Describe("dependent", "pdplaced", "A block that does a thing.");

    Assert.Equal("", PlacedInfo("dependent", "pdplaced", 2));
  }

  // Fails when the mod system's AssetsFinalize no longer resolves the domains from the loaded mods.
  [Fact]
  public void The_mod_system_resolves_the_dependent_domains_at_asset_finalize() {
    var world = new TestWorld();
    world.Mods.Add("exlib", "1.0.0");
    world.Mods.Add("dependent", "1.0.0", true, "exlib");
    Describe("dependent", "pdfinalize", "A block that does a thing.");
    PlacedDescriptionPatch.Resolve(new TestModLoader());
    try {
      new ExpandedLibModSystem().AssetsFinalize(world.Api);
      using var fixture = Patched();
      using (world) {
        var block = TestBlocks.Configure(
          new Block(),
          "dependent:pdfinalize",
          6
        );
        world.Place(Cell, block);

        Assert.Equal(
          "",
          block.GetPlacedBlockInfo(world.World, Cell, world.Player().Player)
        );
      }
    } finally {
      PlacedDescriptionPatch.Resolve(new TestModLoader());
    }
  }

  // Fails when the domain test is dropped: a block of a mod not listing exlib loses its description.
  [Fact]
  public void A_placed_block_of_an_independent_mod_keeps_its_description() {
    Describe("independent", "pdplaced", "Their words.");

    Assert.Equal("Their words.", PlacedInfo("independent", "pdplaced", 3));
  }

  // Fails when the domain test is dropped: a game block loses the description vanilla prints.
  [Fact]
  public void A_placed_game_block_keeps_its_description() {
    Describe("game", "pdplaced", "Vanilla words.");

    Assert.Equal("Vanilla words.", PlacedInfo("game", "pdplaced", 4));
  }

  // Fails when the postfix patches the item's text too: the held tooltip loses the description.
  [Fact]
  public void The_item_of_a_described_exlib_block_keeps_it_in_its_held_tooltip() {
    Describe("exlib", "pdheld", "Held words.");
    using var fixture = Patched();
    using var world = new TestWorld();
    var block = TestBlocks.Configure(new Block(), "exlib:pdheld", 5);
    world.Place(Cell, block);

    Assert.Equal("Held words.\n", block.GetItemDescText());
    var held = new StringBuilder();
    block.GetHeldItemInfo(
      new DummySlot(new ItemStack(block)),
      held,
      world.World,
      false
    );
    Assert.Contains("Held words.", held.ToString());
  }

  // Fails when the cut takes more than the description: the entity's lines and their breaks go with it.
  [Fact]
  public void The_other_lines_stay_as_vanilla_joins_them() {
    Assert.Equal(
      "Fuel: 3\nFire: lit\nWith decor",
      PlacedDescriptionPatch.Without(
        "Fuel: 3\nFire: lit\nWords here.With decor",
        "Words here."
      )
    );
  }

  // Fails when a description whose trailing newline vanilla trimmed is not matched without it.
  [Fact]
  public void A_description_vanilla_trimmed_at_the_end_is_cut() {
    Assert.Equal(
      "Fuel: 3",
      PlacedDescriptionPatch.Without("Fuel: 3\nWords here.", "Words here.\n")
    );
  }

  // Fails when a block without a description loses text.
  [Fact]
  public void A_block_without_a_description_keeps_its_text() =>
    Assert.Equal("Fuel: 3", PlacedDescriptionPatch.Without("Fuel: 3", ""));
}
