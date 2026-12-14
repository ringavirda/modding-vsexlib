using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using ExpandedLib.Testing.Live;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Scenarios.Live;

/// <summary>The construction walk of <c>complete</c>: the stage it stops at, the variants it supplies and
/// what it needs to run (scenarios.md, <c>place</c> and <c>complete</c>).</summary>
public class ScenarioPlayerConstructionTests {
  private sealed class StubBlockEntity : BlockEntity;

  private sealed class StubHost : Block, ExpandedLib.Structures.IFillerHost {
    public JsonObject? FillerOffsets =>
      new(
        new JArray
        {
          new JObject
          {
            ["x"] = 1,
            ["y"] = 0,
            ["z"] = 0,
          },
        }
      );
  }

  private static ExConstructionIngredient Ingredient(
    string code,
    int quantity,
    string? stores,
    string? storeAs = null
  ) =>
    new() {
      Code = new AssetLocation(code),
      Type = EnumItemClass.Item,
      Quantity = quantity,
      StoreWildCard = stores,
      StoreAs = storeAs,
    };

  private static (TestWorld World, ExRightClickConstruction Rcc) Stages(
    params ExConstructionIngredient[] stage
  ) {
    var world = new TestWorld();
    foreach (
      string code in new[]
      {
        "ingot-iron",
        "ingot-steel",
        "plate-steel",
        "plate-iron",
      }
    )
      world.RegisterItem("game:" + code).VariantStrict["metal"] = code[
        (code.IndexOf('-') + 1)..
      ];
    var rcc = new ExRightClickConstruction {
      Stages =
      [
        new ExConstructionStage(),
        new ExConstructionStage { RequireStacks = stage },
      ],
    };
    return (world, rcc);
  }

  private static string[] Codes(IEnumerable<ItemStack> stacks) =>
    [.. stacks.Select(s => $"{s.Collectible.Code} x {s.StackSize}")];

  /// <summary>Fails when "all" or an absent stage stops one past the last (S42), or a stage past the
  /// last is accepted (S43).</summary>
  [Fact]
  public void A_stage_is_an_index_of_the_construction_or_all() {
    Assert.Equal(3, ConstructionWalk.Target(null, 4));
    Assert.Equal(3, ConstructionWalk.Target(JValue.CreateString("all"), 4));
    Assert.Equal(3, ConstructionWalk.Target(new JValue(true), 4));
    Assert.Equal(2, ConstructionWalk.Target(new JValue(2), 4));
    var e = Assert.Throws<StepFailure>(() =>
      ConstructionWalk.Target(new JValue(4), 4)
    );
    Assert.Equal(
      "\"to\" 4 is not a stage of a construction of 4 stage(s), 0 to 3.",
      e.Message
    );
  }

  /// <summary>Fails when a negative stage is accepted (S44).</summary>
  [Fact]
  public void A_negative_stage_fails_the_step() {
    Assert.Throws<StepFailure>(() =>
      ConstructionWalk.Target(new JValue(-1), 4)
    );
  }

  /// <summary>Fails when a materials value that is not a name passes (S45).</summary>
  [Fact]
  public void Materials_map_each_key_to_a_variant_name() {
    Dictionary<string, string> read = ConstructionWalk.Materials(
      JObject.Parse("""{ "metal": "iron", "wood": "oak" }""")
    );
    Assert.Equal("iron", read["metal"]);
    Assert.Equal("oak", read["wood"]);
    Assert.Empty(ConstructionWalk.Materials(null));
    var e = Assert.Throws<StepFailure>(() =>
      ConstructionWalk.Materials(JObject.Parse("""{ "metal": 3 }"""))
    );
    Assert.Equal(
      "\"materials\" maps each wildcard key to a variant name.",
      e.Message
    );
  }

  /// <summary>Fails when a stage with no tool leaves the active slot empty, so a block that reads the
  /// hand for its ingredient (the bench's vice) is clicked with nothing in it, or when a tool is not
  /// kept in the active slot.</summary>
  [Fact]
  public void A_stage_without_a_tool_puts_its_first_material_in_the_hand() {
    var vice = new ItemStack(
      new Item { Code = new AssetLocation("game:vice") }
    );
    var plank = new ItemStack(
      new Item { Code = new AssetLocation("game:plank") }
    );
    var hammer = new ItemStack(
      new Item { Code = new AssetLocation("game:hammer") }
    );
    ItemStack?[] bare = ScenarioPlayer.Lay(4, 2, [vice, plank], null);
    Assert.Same(vice, bare[2]);
    Assert.Same(plank, bare[0]);
    ItemStack?[] held = ScenarioPlayer.Lay(4, 2, [vice, plank], hammer);
    Assert.Same(hammer, held[2]);
    Assert.Same(vice, held[0]);
    Assert.Same(plank, held[1]);
  }

  /// <summary>Fails when a variant other than the wanted one is allowed (S46), or a key the materials
  /// leave out is refused (S47).</summary>
  [Fact]
  public void A_variant_is_allowed_when_its_key_is_unwanted_or_wanted_in_it() {
    var wanted = new Dictionary<string, string> { ["metal"] = "iron" };
    Assert.True(ConstructionWalk.Allows(null, null, wanted));
    Assert.True(ConstructionWalk.Allows("wood", "oak", wanted));
    Assert.True(ConstructionWalk.Allows("metal", "iron", wanted));
    Assert.False(ConstructionWalk.Allows("metal", "steel", wanted));
  }

  /// <summary>Fails when the materials do not pick the variant supplied (S48).</summary>
  [Fact]
  public void The_supply_takes_the_variant_the_materials_name() {
    (TestWorld world, ExRightClickConstruction rcc) = Stages(
      Ingredient("game:ingot-*", 2, "metal")
    );
    Assert.Equal(
      ["game:ingot-iron x 2"],
      Codes(
        ConstructionWalk.Supply(
          world.World,
          rcc,
          1,
          new Dictionary<string, string>()
        )
      )
    );
    Assert.Equal(
      ["game:ingot-steel x 2"],
      Codes(
        ConstructionWalk.Supply(
          world.World,
          rcc,
          1,
          new Dictionary<string, string> { ["metal"] = "steel" }
        )
      )
    );
  }

  /// <summary>Fails when a second ingredient storing the same key is supplied in another variant
  /// than the first took (S49).</summary>
  [Fact]
  public void Ingredients_of_one_stage_storing_one_key_are_supplied_in_one_variant() {
    (TestWorld world, ExRightClickConstruction rcc) = Stages(
      Ingredient("game:plate-*", 1, "metal"),
      Ingredient("game:ingot-*", 1, "metal")
    );
    Assert.Equal(
      ["game:plate-steel x 1", "game:ingot-steel x 1"],
      Codes(
        ConstructionWalk.Supply(
          world.World,
          rcc,
          1,
          new Dictionary<string, string>()
        )
      )
    );
  }

  /// <summary>Fails when the supply keys a stored variant by storeWildCard instead of storeAs: the
  /// materials name for "alloy" is ignored and the second ingredient is not held to the first's
  /// variant.</summary>
  [Fact]
  public void Ingredients_storing_one_storeAs_key_are_supplied_in_one_variant() {
    (TestWorld world, ExRightClickConstruction rcc) = Stages(
      Ingredient("game:plate-*", 1, "metal", "alloy"),
      Ingredient("game:ingot-*", 1, "metal", "alloy")
    );
    Assert.Equal(
      ["game:plate-steel x 1", "game:ingot-steel x 1"],
      Codes(
        ConstructionWalk.Supply(
          world.World,
          rcc,
          1,
          new Dictionary<string, string>()
        )
      )
    );
    Assert.Equal(
      ["game:plate-iron x 1", "game:ingot-iron x 1"],
      Codes(
        ConstructionWalk.Supply(
          world.World,
          rcc,
          1,
          new Dictionary<string, string> { ["alloy"] = "iron" }
        )
      )
    );
  }

  /// <summary>Fails when an ingredient nothing supplies is skipped (S50), or its failure drops the
  /// code asked for (S51).</summary>
  [Fact]
  public void An_ingredient_no_collectible_supplies_fails_naming_it() {
    (TestWorld world, ExRightClickConstruction rcc) = Stages(
      Ingredient("game:ingot-*", 1, "metal")
    );
    var e = Assert.Throws<StepFailure>(() =>
      ConstructionWalk.Supply(
        world.World,
        rcc,
        1,
        new Dictionary<string, string> { ["metal"] = "gold" }
      )
    );
    Assert.Equal(
      "stage 1 asks for game:ingot-*, which no registered item supplies in metal gold.",
      e.Message
    );
  }

  /// <summary>Fails when a construction is walked without the scenario player (S52).</summary>
  [Fact]
  public void A_construction_walk_without_the_scenario_player_fails_the_step() {
    var fixture = new LiveFixture();
    var block = TestBlocks.Configure(new Block(), "stub:rccblock", 4999);
    var entity = new StubBlockEntity {
      Block = block,
      Pos = new BlockPos(0, 0, 0, 0),
    };
    entity.Initialize(fixture.Test.Api);
    var behavior = new ExRightClickConstructable(entity);
    behavior.Initialize(
      fixture.Test.Api,
      new JsonObject(
        new JObject {
          ["stages"] = new JArray { new JObject(), new JObject() },
        }
      )
    );
    var e = Assert.Throws<StepFailure>(() =>
      ConstructionWalk
        .Walk(
          fixture.Context,
          new BlockPos(0, 0, 0),
          behavior,
          null,
          null,
          new StepReport()
        )
        .ToList()
    );
    Assert.Equal(
      "\"complete\" of a construction needs the scenario player.",
      e.Message
    );
  }

  /// <summary>Fails when a stage is paid at a cell with no selection box at the stage it stands at, which no
  /// player can click.</summary>
  [Fact]
  public void A_construction_walk_fails_a_payment_on_a_cell_with_no_selection_box() {
    var fixture = new LiveFixture();
    var block = TestBlocks.Configure(new Block(), "stub:unselectable", 5103);
    block.SelectionBoxes = [];
    fixture.Test.Place(new BlockPos(100, 50, 100), block);
    fixture.Context.Player = (ScenarioPlayer)
      System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
        typeof(ScenarioPlayer)
      );
    var entity = new StubBlockEntity {
      Block = block,
      Pos = new BlockPos(100, 50, 100, 0),
    };
    entity.Initialize(fixture.Test.Api);
    var behavior = new ExRightClickConstructable(entity);
    behavior.Initialize(
      fixture.Test.Api,
      new JsonObject(
        new JObject {
          ["stages"] = new JArray { new JObject(), new JObject() },
        }
      )
    );

    var e = Assert.Throws<StepFailure>(() =>
      ConstructionWalk
        .Walk(
          fixture.Context,
          new BlockPos(0, 0, 0),
          behavior,
          null,
          null,
          new StepReport()
        )
        .ToList()
    );

    Assert.Equal(
      "stage 1 of [0, 0, 0] cannot be paid: no cell of it has a selection box at stage 0.",
      e.Message
    );
  }

  // Fails when the walk gates on the principal's own selection box, so a principal that selects
  // nowhere is refused, or when it clicks the principal for a stage a filler cell can be clicked for.
  [Fact]
  public void A_construction_walk_pays_a_stage_through_a_filler_when_the_principal_has_no_selection_box() {
    var fixture = new LiveFixture();
    var principal = TestBlocks.Configure(new StubHost(), "stub:bare", 5104);
    principal.SelectionBoxes = [];
    var filler = TestBlocks.Configure(new Block(), "stub:barecell", 5105);
    fixture.Test.Place(new BlockPos(100, 50, 100), principal);
    fixture.Test.Place(new BlockPos(101, 50, 100), filler);
    fixture.Context.Player = (ScenarioPlayer)
      System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
        typeof(ScenarioPlayer)
      );
    var entity = new StubBlockEntity {
      Block = principal,
      Pos = new BlockPos(100, 50, 100, 0),
    };
    entity.Initialize(fixture.Test.Api);
    var behavior = new ExRightClickConstructable(entity);
    behavior.Initialize(
      fixture.Test.Api,
      new JsonObject(
        new JObject {
          ["stages"] = new JArray { new JObject(), new JObject() },
        }
      )
    );
    var clicked = new List<BlockPos>();

    ConstructionWalk
      .Walk(
        fixture.Context,
        new BlockPos(0, 0, 0),
        behavior,
        null,
        null,
        new StepReport(),
        (
          BlockPos at,
          IReadOnlyList<ItemStack> supply,
          ItemStack? tool,
          ItemStack? offHand,
          out string left,
          out ItemStack? toolLeft
        ) => {
          clicked.Add(at.Copy());
          behavior.Construction.CurrentCompletedStage++;
          left = "";
          toolLeft = null;
          return true;
        }
      )
      .ToList();

    Assert.Equal(1, behavior.Construction.CurrentCompletedStage);
    Assert.Equal([new BlockPos(101, 50, 100)], clicked);
  }

  /// <summary>Fails when the off-hand tool is not passed to the click (null for the off hand in Pay), so a
  /// chisel stage is refused for want of a hammer, or when the paid stage's off hand is not
  /// reported.</summary>
  [Fact]
  public void A_chisel_stage_is_paid_with_one_click_with_the_chisel_and_a_hammer_in_the_off_hand() {
    var fixture = new LiveFixture();
    TestWorld world = fixture.Test;
    Item chisel = world.RegisterItem("test:chisel-iron");
    chisel.Tool = EnumTool.Chisel;
    chisel.Durability = 100;
    Item hammer = world.RegisterItem("game:hammer-iron");
    hammer.Tool = EnumTool.Hammer;
    hammer.Durability = 100;
    hammer.StorageFlags |= EnumItemStorageFlags.Offhand;
    Item rod = world.RegisterItem("test:rod");
    var entity = new StubBlockEntity {
      Block = TestBlocks.Configure(new Block(), "stub:chiseled", 5102),
      Pos = new BlockPos(0, 0, 0, 0),
    };
    entity.Initialize(world.Api);
    var behavior = new ExRightClickConstructable(entity);
    behavior.Initialize(
      world.Api,
      new JsonObject(
        new Definitions.ConstructionStages()
          .Stage(_ => { })
          .Stage(t => t.Tool("test:chisel-*").Require("test:rod", 1))
          .Build()
      )
    );
    TestPlayer payer = world.Player();
    payer.GameMode = EnumGameMode.Survival;
    payer.Entity.AnimManager = Substitute.For<IAnimationManager>();
    var main = new List<string>();
    var off = new List<string>();

    ConstructionWalk.StageClick Click(
      List<ItemStack> supply,
      ItemStack? tool,
      ItemStack? offHand
    ) {
      main.Add(tool!.Collectible.Code.ToString());
      off.Add(offHand!.Collectible.Code.ToString());
      payer.Hold(tool);
      payer.HoldOffHand(offHand);
      payer.Hotbar[1].Itemstack = supply[0];
      EnumHandling handling = EnumHandling.PassThrough;
      var selection = new BlockSelection {
        Position = new BlockPos(0, 0, 0, 0),
      };
      bool answered = behavior.OnBlockInteractStart(
        world.World,
        payer.Player,
        selection,
        ref handling
      );
      return new ConstructionWalk.StageClick(
        answered,
        "",
        payer.ActiveSlot.Itemstack
      );
    }

    ConstructionWalk.StagePayment paid = ConstructionWalk.Pay(
      fixture.Context,
      behavior.Construction,
      1,
      "stage 1",
      [new ItemStack(rod)],
      Click
    );

    Assert.Equal(["test:chisel-iron"], main);
    Assert.Equal(["game:hammer-iron"], off);
    Assert.Equal(1, behavior.Construction.CurrentCompletedStage);
    Assert.Equal(hammer, paid.OffHand!.Collectible);
  }
}
