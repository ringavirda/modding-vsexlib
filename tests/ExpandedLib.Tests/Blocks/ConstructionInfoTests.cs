using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Tests the stage progress lines of an unfinished construction's block info.
/// </summary>
public class ConstructionInfoTests {
  private sealed class StubBlockEntity : BlockEntity;

  private static TestWorld MetalWorld() {
    var world = new TestWorld();
    foreach (string metal in new[] { "iron", "steel" })
      foreach (string part in new[] { "metalplate", "rod" })
        world.RegisterItem($"game:{part}-{metal}").VariantStrict["metal"] = metal;
    world.RegisterItem("game:hammer-iron");
    world.RegisterItem("game:saw-iron");
    return world;
  }

  // Stage 1 takes two plates and a rod, each storing metal; stage 2 takes a rod of the stored
  // metal; stage 3 takes nothing.
  private static ExRightClickConstructable Construction(TestWorld world) =>
    Initialized(
      world,
      new Definitions.ConstructionStages()
        .Stage(_ => { })
        .Stage(s => s.RequireMetalPlate("stub", 2).RequireMetalRod("stub", 1))
        .Stage(s => s.RequireMetalRod("stub", 1))
        .Stage(s => s.AddElements("Frame"))
    );

  private static ExRightClickConstructable Initialized(
    TestWorld world,
    Definitions.ConstructionStages stages
  ) {
    var be = new StubBlockEntity {
      Block = TestBlocks.Configure(new Block(), "stub:infowork", 5003),
      Pos = new BlockPos(0, 0, 0, 0),
    };
    be.Initialize(world.Api);
    var behavior = new ExRightClickConstructable(be);
    behavior.Initialize(world.Api, new JsonObject(stages.Build()));
    return behavior;
  }

  private static ExRightClickConstruction Rcc(
    ExRightClickConstructable behavior
  ) => (ExRightClickConstruction)ReflectionHelpers.GetField(behavior, "rcc")!;

  private static void Load(
    ExRightClickConstruction rcc,
    int stage,
    string? metal = null,
    int stepsPaid = 0
  ) {
    var tree = new TreeAttribute();
    tree.SetInt("currentStage", stage);
    tree.SetInt("stepsPaid", stepsPaid);
    if (metal != null) {
      var wildcards = new TreeAttribute();
      wildcards["metal"] = new StringAttribute(metal);
      tree["wildcards"] = wildcards;
    }
    rcc.FromTreeAttributes(tree);
  }

  private static List<object[]> Calls(string key) =>
    Lang.AvailableLanguages["en"]!
      .ReceivedCalls()
      .Where(c => c.GetMethodInfo().Name == "Get")
      .Select(c => c.GetArguments())
      .Where(a => (string?)a[0] == key)
      .Select(a => (object[])a[1]!)
      .ToList();

  private static string Info(ExRightClickConstruction rcc, TestWorld world) {
    TestLang.Init();
    Lang.AvailableLanguages["en"]!.ClearReceivedCalls();
    var sb = new StringBuilder();
    rcc.AppendStageInfo(world.Api.World, sb);
    return sb.ToString();
  }

  // Fails when the total counts Stages.Length instead of Stages.Length - 1.
  [Fact]
  public void Info_says_the_stage_reached_of_the_required_stages() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Construction(world));
    Load(rcc, 1, "iron");

    string text = Info(rcc, world);

    Assert.Contains(ExlibLang.ConstructionInfoUnfinished, text);
    Assert.Equal(
      new object[] { 1, 3 },
      Assert.Single(Calls(ExlibLang.ConstructionInfoUnfinished))
    );
  }

  // Fails when the IsComplete guard is dropped: a finished construction says it is unfinished.
  [Fact]
  public void A_complete_construction_appends_nothing() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Construction(world));
    Load(rcc, 3, "iron");

    Assert.Equal("", Info(rcc, world));
  }

  // Fails when the stored wildcards are not filled into the ingredient, so the stage names the
  // first metal found instead of the chosen one.
  [Fact]
  public void Stack_lines_carry_the_count_and_the_stored_metal() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Construction(world));
    Load(rcc, 1, "steel");

    Info(rcc, world);

    object[] line = Assert.Single(Calls(ExlibLang.ConstructionInfoStack));
    Assert.Equal(1, line[0]);
    Assert.Contains("rod-steel", (string)line[1]);
  }

  // Fails when the tool line names the stage's tool and an off-hand tool is not listed after it.
  [Fact]
  public void An_off_hand_tool_gets_its_own_line_after_the_tool() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Construction(world));
    rcc.Stages = new[]
    {
      new ExConstructionStage(),
      new ExConstructionStage
      {
        Tool = "game:saw-*",
        OffHandTool = "game:hammer-*",
      },
      new ExConstructionStage(),
    };
    Load(rcc, 0, null, 1);

    Info(rcc, world);

    object[] line = Assert.Single(Calls(ExlibLang.ConstructionInfoTool));
    Assert.Equal("exlib:construction-toolkind-saw", line[0]);
    object[] off = Assert.Single(Calls(ExlibLang.ConstructionInfoOffhand));
    Assert.Equal("exlib:construction-toolkind-hammer", off[0]);
  }

  private static string ToolLineArgument(string pattern) {
    TestWorld world = MetalWorld();
    world.RegisterItem("iiex:trowel-iron");
    ExRightClickConstruction rcc = Rcc(Construction(world));
    rcc.Stages = new[]
    {
      new ExConstructionStage(),
      new ExConstructionStage { Tool = pattern },
      new ExConstructionStage(),
    };
    Load(rcc, 0);

    Info(rcc, world);

    return (string)Assert.Single(Calls(ExlibLang.ConstructionInfoTool))[0];
  }

  // Fails when the tool line is asked for the tool pattern instead of the kind name.
  [Fact]
  public void The_tool_line_asks_for_the_kind_key_of_the_pattern() {
    Assert.Equal(
      "exlib:construction-toolkind-hammer",
      ToolLineArgument("game:hammer-*")
    );
  }

  // Fails when a kind of a non-game domain is looked up in exlib instead of its own domain.
  [Fact]
  public void A_non_game_domain_asks_for_its_own_kind_key() {
    Assert.Equal(
      "iiex:construction-toolkind-trowel",
      ToolLineArgument("iiex:trowel-*")
    );
  }

  // Fails when the HasTranslation check is dropped: an unnamed kind shows its key, not a tool name.
  [Fact]
  public void A_kind_without_a_translation_falls_back_to_the_first_tool_name() {
    TestLang.Init();
    string key = "exlib:construction-toolkind-saw";
    TestLang.Service.HasTranslation(key, Arg.Any<bool>()).Returns(false);
    TestLang
      .Service.HasTranslation(key, Arg.Any<bool>(), Arg.Any<bool>())
      .Returns(false);
    try {
      Assert.Contains("saw-iron", ToolLineArgument("game:saw-*"));
    } finally {
      TestLang.Service.HasTranslation(key, Arg.Any<bool>()).Returns(true);
      TestLang
        .Service.HasTranslation(key, Arg.Any<bool>(), Arg.Any<bool>())
        .Returns(true);
    }
  }

  // Fails when the stage info resolves the ingredient through the vanilla Resolve, which warns
  // that an exact code the world lacks failed to resolve.
  [Fact]
  public void An_exact_ingredient_absent_from_the_world_shows_its_code_and_logs_nothing() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Construction(world));
    rcc.Stages = new[]
    {
      new ExConstructionStage(),
      new ExConstructionStage
      {
        RequireStacks = new[]
        {
          new ExConstructionIngredient
          {
            Code = new AssetLocation("game:mortar"),
            Type = EnumItemClass.Block,
            Quantity = 2,
          },
        },
      },
      new ExConstructionStage(),
    };
    Load(rcc, 0);

    Info(rcc, world);

    object[] line = Assert.Single(Calls(ExlibLang.ConstructionInfoStack));
    Assert.Equal(2, line[0]);
    Assert.Equal("game:mortar", line[1]);
    Assert.Empty(world.Log.Warnings);
  }

  // Fails when a wildcard ingredient that was never resolved is told apart from an exact one by its match type
  // alone, so its stage shows the wildcard code instead of its declared name.
  [Fact]
  public void An_unresolved_wildcard_shows_its_declared_name_not_its_code() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Construction(world));
    rcc.Stages = new[]
    {
      new ExConstructionStage(),
      new ExConstructionStage
      {
        RequireStacks = new[]
        {
          new ExConstructionIngredient
          {
            Code = new AssetLocation("game:plank-*"),
            Name = "stub:rcc-ingredient-plank",
            Quantity = 3,
          },
        },
      },
      new ExConstructionStage(),
    };
    Load(rcc, 0);

    Info(rcc, world);

    object[] line = Assert.Single(Calls(ExlibLang.ConstructionInfoStack));
    Assert.Equal(3, line[0]);
    Assert.Equal("stub:rcc-ingredient-plank", line[1]);
  }

  // Fails when the creative-and-debug gate is restored on ExRightClickConstructable.GetBlockInfo.
  [Fact]
  public void A_survival_player_without_debug_mode_sees_the_lines() {
    TestWorld world = MetalWorld();
    ExRightClickConstructable behavior = Construction(world);
    TestPlayer player = world.Player();
    player.GameMode = EnumGameMode.Survival;
    TestLang.Init();
    var sb = new StringBuilder();

    behavior.GetBlockInfo(player.Player, sb);

    Assert.Contains(ExlibLang.ConstructionInfoUnfinished, sb.ToString());
  }

  // Stage 1 takes two iron plates; the optional last stage takes one iron rod.
  private static ExRightClickConstructable Fitted(TestWorld world) =>
    Initialized(
      world,
      new Definitions.ConstructionStages()
        .Stage(_ => { })
        .Stage(s => s.Require("game:metalplate-iron", 2))
        .Stage(s =>
          s.Require("game:rod-iron", 1).AddElements("Vices").Optional()
        )
    );

  // Fails when the total counts the optional last stage.
  [Fact]
  public void Info_counts_the_stages_before_an_optional_last_one() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(Fitted(world));

    Info(rcc, world);

    Assert.Equal(
      new object[] { 0, 1 },
      Assert.Single(Calls(ExlibLang.ConstructionInfoUnfinished))
    );
  }

  // Fails when the info or the help goes on to ask for the optional stage.
  [Fact]
  public void Nothing_asks_for_an_optional_last_stage() {
    TestWorld world = MetalWorld();
    ExRightClickConstructable behavior = Fitted(world);
    Assert.NotNull(behavior.GetConstructionInteractionHelp());
    Load(Rcc(behavior), 1);

    EnumHandling handling = EnumHandling.PassThrough;
    var selection = new BlockSelection { Position = new BlockPos(0, 0, 0, 0) };

    Assert.Equal("", Info(Rcc(behavior), world));
    Assert.Null(behavior.GetConstructionInteractionHelp());
    Assert.Null(
      behavior.GetPlacedBlockInteractionHelp(
        world.World,
        selection,
        world.Player().Player,
        ref handling
      )
    );
    Assert.False(behavior.IsComplete);
  }

  // Fails when the payment stops short of the optional stage.
  [Fact]
  public void A_click_with_its_materials_fits_the_optional_stage() {
    TestWorld world = MetalWorld();
    ExRightClickConstructable behavior = Fitted(world);
    Load(Rcc(behavior), 1);
    TestPlayer payer = world.Player();
    payer.GameMode = EnumGameMode.Survival;
    payer.Hotbar[0].Itemstack = new ItemStack(
      world.GetItem(new AssetLocation("game:rod-iron")),
      1
    );
    EnumHandling handling = EnumHandling.PassThrough;

    Assert.True(
      behavior.OnBlockInteractStart(
        world.World,
        payer.Player,
        new BlockSelection { Position = new BlockPos(0, 0, 0, 0) },
        ref handling
      )
    );

    Assert.Equal(2, behavior.CurrentCompletedStage);
    Assert.True(behavior.IsComplete);
    Assert.Null(payer.Hotbar[0].Itemstack);
    Assert.Contains("Vices/*", behavior.shape.SelectiveElements!);
  }

  // Fails when a stage that is not the last may be optional.
  [Fact]
  public void An_optional_stage_before_the_last_is_refused_at_load() {
    var error = Assert.Throws<InvalidOperationException>(() =>
      Initialized(
        MetalWorld(),
        new Definitions.ConstructionStages()
          .Stage(_ => { })
          .Stage(s => s.Optional())
          .Stage(_ => { })
      )
    );

    Assert.Contains("stage 1 is optional", error.Message);
  }

  // Fails when the placed block's own stage may be optional.
  [Fact]
  public void An_optional_stage_0_is_refused_at_load() {
    var error = Assert.Throws<InvalidOperationException>(() =>
      Initialized(
        MetalWorld(),
        new Definitions.ConstructionStages().Stage(s => s.Optional())
      )
    );

    Assert.Contains("stage 0 is optional", error.Message);
  }

  // Fails under "Tools without the memo": the info of a stage paid with a tool then walks every collectible on
  // each look.
  [Fact]
  public void Repeated_looks_at_a_tooled_stage_scan_the_collectibles_once() {
    TestWorld world = MetalWorld();
    ExRightClickConstruction rcc = Rcc(
      Initialized(
        world,
        new Definitions.ConstructionStages()
          .Stage(_ => { })
          .Stage(s => s.RequireMetalPlate("stub", 2).Tool("game:saw-*"))
      )
    );
    string first = Info(rcc, world);
    world.World.ClearReceivedCalls();

    string second = Info(rcc, world);

    Assert.Equal(first, second);
    Assert.DoesNotContain(
      world.World.ReceivedCalls(),
      c => c.GetMethodInfo().Name == "get_Collectibles"
    );
  }

  // Fails under "Tools keeps an empty answer": a tool registered after the first look is then never found.
  [Fact]
  public void A_tool_pattern_nothing_matched_is_looked_up_again() {
    TestWorld world = MetalWorld();
    Assert.Empty(ConstructionHints.Tools(world.World, "game:oddtool-*"));

    Item tool = world.RegisterItem("game:oddtool-iron");

    Assert.Same(
      tool,
      Assert.Single(ConstructionHints.Tools(world.World, "game:oddtool-*"))
    );
  }
}
