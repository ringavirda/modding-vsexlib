using System.Collections.Generic;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The sound of a paid construction stage: the material's place sound on a stage that takes
/// material, its <see cref="CraftPlaceDefault"/> when it has none, the tool's default when no material
/// taken has either, and vanilla's build sound on a stage that names no tool.</summary>
[Collection("Setups")]
public class ConstructionSoundTests {
  private const string Anvil = "game:sounds/block/anvil";
  private const string Planks = "game:sounds/block/planks";
  private const string HammerHit = "game:sounds/effect/anvilhit";
  private const string Build = "game:sounds/player/build";

  private sealed class StubBlockEntity : BlockEntity;

  // A stage after an empty stage 0, naming the hammer unless tool is false, paying one test:rod and one
  // plank as asked, clicked by a survival player holding a hammer; returns every sound the click played.
  private static List<string> PayHammerStage(
    bool rod,
    bool plank,
    bool tool = true
  ) {
    using var world = new TestWorld();
    Item hammer = world.RegisterItem("game:hammer-iron");
    hammer.Tool = EnumTool.Hammer;
    hammer.Durability = 100;
    Item rodItem = world.RegisterItem("test:rod");
    Block plankBlock = TestBlocks.Configure(
      new Block(),
      "game:plank-oak",
      6101
    );
    plankBlock.Sounds = new BlockSounds();
#if GAME_GE_1_22
    plankBlock.Sounds.Place = new SoundAttributes(
      new AssetLocation(Planks),
      true
    );
#else
    plankBlock.Sounds.Place = new AssetLocation(Planks);
#endif
    ReflectionHelpers.SetField(plankBlock, "api", world.Api);
    world.Register(plankBlock);
    var be = new StubBlockEntity {
      Block = TestBlocks.Configure(new Block(), "stub:sounded", 6102),
      Pos = new BlockPos(0, 0, 0, 0),
    };
    be.Initialize(world.Api);
    var behavior = new ExRightClickConstructable(be);
    behavior.Initialize(
      world.Api,
      new JsonObject(
        new Definitions.ConstructionStages()
          .Stage(_ => { })
          .Stage(s => {
            if (tool)
              s.Tool("game:hammer-*");
            if (plank)
              s.Require("game:plank-oak", 1, type: "block");
            if (rod)
              s.Require("test:rod", 1);
          })
          .Build()
      )
    );
    TestPlayer payer = world.Player();
    payer.GameMode = EnumGameMode.Survival;
    payer.Hotbar[1].Itemstack = new ItemStack(rodItem, 1);
    payer.Hotbar[2].Itemstack = new ItemStack(plankBlock, 1);
    payer.Hold(new ItemStack(hammer));
    world.World.ClearReceivedCalls();

    EnumHandling handling = EnumHandling.PassThrough;
    behavior.OnBlockInteractStart(
      world.World,
      payer.Player,
      new BlockSelection { Position = be.Pos },
      ref handling
    );

    Assert.Equal(1, behavior.CurrentCompletedStage);
    return HandAssemblySoundTests.Played(world);
  }

  private static List<string> WithRodFallback(System.Func<List<string>> pay) {
    CraftSequenceRegistry.Shared.Clear();
    CraftSequenceRegistry.Shared.DefinePlace(
      new CraftPlaceDefault("test:rod*", Anvil)
    );
    try {
      return pay();
    } finally {
      CraftSequenceRegistry.Shared.Clear();
    }
  }

  // Fails when a tool stage that takes material plays the tool's default instead of the material's
  // place sound, or the material with none does not fall back to its CraftPlaceDefault.
  [Fact]
  public void A_tool_stage_taking_a_part_with_no_sound_plays_its_fallback() {
    List<string> played = WithRodFallback(() =>
      PayHammerStage(rod: true, plank: false)
    );

    Assert.Equal([Anvil], played);
  }

  // Fails when the fallback is played over a material's own place sound.
  [Fact]
  public void A_materials_own_place_sound_wins_over_its_fallback() {
    CraftSequenceRegistry.Shared.Clear();
    CraftSequenceRegistry.Shared.DefinePlace(
      new CraftPlaceDefault("game:plank-*", Anvil)
    );
    try {
      Assert.Equal([Planks], PayHammerStage(rod: false, plank: true));
    } finally {
      CraftSequenceRegistry.Shared.Clear();
    }
  }

  // Fails when a tool stage taking only material with no place sound and no fallback is silent
  // instead of playing the tool's default.
  [Fact]
  public void A_tool_stage_taking_a_part_with_no_sound_and_no_fallback_plays_the_tools_default() {
    CraftSequenceRegistry.Shared.Clear();

    Assert.Equal([HammerHit], PayHammerStage(rod: true, plank: false));
  }

  // Fails when a stage naming no tool and taking only material with no place sound is silent instead
  // of playing vanilla's build sound.
  [Fact]
  public void A_stage_without_a_tool_taking_a_part_with_no_sound_plays_the_build_sound() {
    CraftSequenceRegistry.Shared.Clear();

    Assert.Equal([Build], PayHammerStage(rod: true, plank: false, tool: false));
  }

  // Fails when a tool stage that takes no material stops playing the tool's default.
  [Fact]
  public void A_tool_stage_taking_no_material_plays_the_tools_default() {
    List<string> played = WithRodFallback(() =>
      PayHammerStage(rod: false, plank: false)
    );

    Assert.Equal([HammerHit], played);
  }
}
