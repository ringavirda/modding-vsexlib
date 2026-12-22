using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Config;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// The recipe-cost adjuster: a catalogue entry carries a self-contained <see cref="RecipeProfileCost"/>
/// per profile. Covers extraction, scale-filling, applying a profile to grid and RCC recipes, and
/// reconciling a hand-edited file.
/// </summary>
public class ExRecipeCostsTests {
  // 1.22 resolves grid ingredients into a CraftingRecipeIngredient[] property; 1.20/1.21 use a
  // GridRecipeIngredient[] field of the subclass GridRecipeIngredient.
#if GAME_GE_1_22
  private static CraftingRecipeIngredient Ing(string code, int qty) =>
    new() { Code = new AssetLocation(code), Quantity = qty };
#else
  private static CraftingRecipeIngredient Ing(string code, int qty) =>
    new GridRecipeIngredient { Code = new AssetLocation(code), Quantity = qty };
#endif

  private static CraftingRecipeIngredient IngReturning(
    string code,
    int qty,
    int returned
  ) {
    var ing = Ing(code, qty);
    ing.ReturnedStack = new JsonItemStack {
      Code = new AssetLocation(code),
      Quantity = returned,
      ResolvedItemstack = new ItemStack { StackSize = returned },
    };
    return ing;
  }

  private static RecipeProfileCost Returning(
    params (string code, int qty)[] ings
  ) => new() { ReturnedStacks = ings.ToDictionary(i => i.code, i => i.qty) };

  private static GridRecipe GridRecipe(
    string output,
    params CraftingRecipeIngredient[] ings
  ) {
    var recipe = new GridRecipe {
      Output = new CraftingRecipeIngredient {
        Code = new AssetLocation(output),
      },
    };
    SetResolvedIngredients(recipe, ings);
    return recipe;
  }

  /// <summary>Stores the resolved ingredients into whichever member this game version exposes.</summary>
  private static void SetResolvedIngredients(
    GridRecipe recipe,
    CraftingRecipeIngredient[] ings
  ) =>
#if GAME_GE_1_22
    recipe.ResolvedIngredients = ings;
#else
    recipe.resolvedIngredients = ings.Cast<GridRecipeIngredient>().ToArray();
#endif

  private static Block RccBlock(string code, JObject props) {
    var block = TestBlocks.Configure(new Block(), code, 70);
    block.BlockEntityBehaviors =
    [
      new BlockEntityBehaviorType
      {
        Name = "ExRightClickConstructable",
        properties = new JsonObject(props),
      },
    ];
    return block;
  }

  private static JObject Stage(string ingName, int qty) =>
    new() {
      ["requireStacks"] = new JArray
      {
        new JObject { ["name"] = ingName, ["quantity"] = qty },
      },
    };

  private static JArray Stages(Block block) =>
    (JArray)
      ((JObject)block.BlockEntityBehaviors[0].properties!.Token!)["stages"]!;

  private static RecipeProfileCost Grid(params (string code, int qty)[] ings) =>
    new() { Ingredients = ings.ToDictionary(i => i.code, i => i.qty) };

  #region Following the live recipe

  private sealed class Catalogue : IExVersionedConfig {
    public string? ConfigVersion { get; set; }
    public Dictionary<string, RecipeCostEntry> Recipes { get; set; } =
      new() {
        ["x"] = new() { Type = "grid", Match = "m:x" },
      };
  }

  // One server load over the file as it stands, with the live recipe taking these quantities.
  private static Dictionary<string, RecipeCostEntry> Start(
    JObject[] file,
    params (string code, int qty)[] live
  ) {
    var world = new TestWorld();
    world.World.GridRecipes.Returns(
      new List<GridRecipe>
      {
        GridRecipe("m:x", [.. live.Select(i => Ing(i.code, i.qty))]),
      }
    );
    var api = Substitute.For<ICoreAPI>();
    api.Side.Returns(EnumAppSide.Server);
    api.Logger.Returns(new RecordingLogger());
    api.World.Returns(world.World);
    api.LoadModConfig<JObject>(Arg.Any<string>())
      .Returns(_ => (JObject?)file[0]?.DeepClone());
    api.When(a => a.StoreModConfig(Arg.Any<JObject>(), Arg.Any<string>()))
      .Do(ci => file[0] = (JObject)ci.Arg<JObject>().DeepClone());

    var store = new ExConfigRegister<Catalogue>("recipes.json", "m");
    store.Load(api);
    ExRecipeCosts.EnsureNormalExtracted(api, store.Config.Recipes);
    ExRecipeCosts.EnsureScaledLevel(store.Config.Recipes, "cheap", 0.5);
    store.Save();
    return store.Config.Recipes;
  }

  private static JObject Profile(JObject file, string level) =>
    (JObject)file["m"]!["Recipes"]!["x"]!["Profiles"]![level]!["Ingredients"]!;

  private static int Count(
    Dictionary<string, RecipeCostEntry> cat,
    string level,
    string code
  ) => cat["x"].Profiles[level].Ingredients![code];

  [Fact]
  public void Untouched_counts_follow_a_changed_recipe_and_tuned_ones_stay() {
    JObject[] file = [null!];
    Start(file, ("game:a", 4), ("game:b", 8));
    Profile(file[0], "normal")["game:a"] = 9;

    var cat = Start(file, ("game:a", 6), ("game:b", 10));

    Assert.Equal(9, Count(cat, "normal", "game:a"));
    Assert.Equal(10, Count(cat, "normal", "game:b"));
    Assert.Equal(5, Count(cat, "cheap", "game:a"));
    Assert.Equal(5, Count(cat, "cheap", "game:b"));
  }

  [Fact]
  public void A_count_tuned_back_after_a_save_follows() {
    JObject[] file = [null!];
    Start(file, ("game:a", 4));
    Profile(file[0], "normal")["game:a"] = 9;
    Start(file, ("game:a", 4));
    Profile(file[0], "normal")["game:a"] = 4;

    Assert.Equal(6, Count(Start(file, ("game:a", 6)), "normal", "game:a"));
  }

  [Fact]
  public void A_catalogue_without_a_record_keeps_its_counts_on_every_later_load() {
    JObject[] file = [null!];
    Start(file, ("game:a", 4));
    ((JObject)file[0]["m"]!).Remove("$defaults");

    Start(file, ("game:a", 6));

    Assert.Equal(4, Count(Start(file, ("game:a", 6)), "normal", "game:a"));
  }

  [Fact]
  public void A_filled_profile_gains_the_returned_stacks_and_stage_requirements_it_lacks() {
    var normal = new RecipeProfileCost {
      ReturnedStacks = new() { ["a"] = 4, ["b"] = 4 },
      Stages = new() {
        ["0"] = new() { ["a"] = 4, ["b"] = 4 },
        ["1"] = new() { ["a"] = 4 },
      },
    };
    var cheap = new RecipeProfileCost {
      ReturnedStacks = new() { ["a"] = 9 },
      Stages = new() { ["0"] = new() { ["a"] = 9 } },
    };
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "rcc",
        Match = "m:x",
        Profiles = new() { ["normal"] = normal, ["cheap"] = cheap },
      },
    };

    Assert.True(ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5));

    Assert.Equal(9, cheap.ReturnedStacks["a"]);
    Assert.Equal(2, cheap.ReturnedStacks["b"]);
    Assert.Equal(9, cheap.Stages["0"]["a"]);
    Assert.Equal(2, cheap.Stages["0"]["b"]);
    Assert.Equal(2, cheap.Stages["1"]["a"]);
    Assert.False(ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5));
  }

  #endregion

  #region Scale + extract

  [Fact]
  public void A_scaled_profile_reduces_normal_and_floors_each_at_one() {
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() { ["normal"] = Grid(("a", 10), ("b", 1)) },
      },
    };

    Assert.True(ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5));

    Assert.Equal(5, cat["x"].Profiles["cheap"].Ingredients!["a"]); // 10 * 0.5
    Assert.Equal(1, cat["x"].Profiles["cheap"].Ingredients!["b"]); // 0.5 -> floored to 1
  }

  [Fact]
  public void A_scaled_profile_rounds_a_half_up() {
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() { ["normal"] = Grid(("a", 5), ("b", 7), ("c", 9)) },
      },
    };

    ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5);

    var cheap = cat["x"].Profiles["cheap"].Ingredients!;
    Assert.Equal(3, cheap["a"]);
    Assert.Equal(4, cheap["b"]);
    Assert.Equal(5, cheap["c"]);
  }

  [Fact]
  public void A_scaled_profile_copies_a_rejected_code_at_its_normal_count_but_scales_returned_stacks() {
    var normal = Grid(("part", 5), ("plate", 5));
    normal.ReturnedStacks = new() { ["part"] = 3, ["plate"] = 3 };
    normal.Stages = new() {
      ["0"] = new() { ["part"] = 5, ["plate"] = 5 },
    };
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() { ["normal"] = normal },
      },
    };

    ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5, key => key != "part");

    var cheap = cat["x"].Profiles["cheap"];
    Assert.Equal(5, cheap.Ingredients!["part"]);
    Assert.Equal(3, cheap.Ingredients["plate"]);
    Assert.Equal(2, cheap.ReturnedStacks!["part"]);
    Assert.Equal(2, cheap.ReturnedStacks["plate"]);
    Assert.Equal(5, cheap.Stages!["0"]["part"]);
    Assert.Equal(3, cheap.Stages["0"]["plate"]);
  }

  [Fact]
  public void A_scaled_profile_never_overwrites_filled_costs() {
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() {
          ["normal"] = Grid(("a", 10)),
          ["cheap"] = Grid(("a", 2)), // intentional edit
        },
      },
    };

    ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5);

    Assert.Equal(2, cat["x"].Profiles["cheap"].Ingredients!["a"]);
  }

  [Fact]
  public void A_scaled_profile_fills_ingredients_but_keeps_a_pinned_quantity() {
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["pipe"] = new() {
        Type = "grid",
        Match = "m:pipe",
        Profiles = new() {
          ["normal"] = Grid(("a", 4)),
          ["cheap"] = new() { Quantity = 4 }, // only a pinned output, no ingredients yet
        },
      },
    };

    ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5);

    Assert.Equal(2, cat["pipe"].Profiles["cheap"].Ingredients!["a"]); // filled from normal
    Assert.Equal(4, cat["pipe"].Profiles["cheap"].Quantity); // pin preserved
  }

  [Fact]
  public void A_scaled_profile_scales_returned_stacks_and_floors_each_at_one() {
    var normal = Grid(("a", 10));
    normal.ReturnedStacks = new() { ["a"] = 2, ["b"] = 1 };
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() { ["normal"] = normal },
      },
    };

    Assert.True(ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5));

    var cheap = cat["x"].Profiles["cheap"];
    Assert.Equal(1, cheap.ReturnedStacks!["a"]); // 2 * 0.5
    Assert.Equal(1, cheap.ReturnedStacks["b"]); // 0.5 -> floored to 1
  }

  [Fact]
  public void A_scaled_profile_keeps_a_pinned_returned_count() {
    var normal = Grid(("a", 10));
    normal.ReturnedStacks = new() { ["a"] = 4 };
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() {
          ["normal"] = normal,
          ["cheap"] = Returning(("a", 3)), // pinned
        },
      },
    };

    ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5);

    Assert.Equal(3, cat["x"].Profiles["cheap"].ReturnedStacks!["a"]);
    Assert.Equal(5, cat["x"].Profiles["cheap"].Ingredients!["a"]); // ingredients still filled
  }

  [Fact]
  public void A_scaled_profile_with_filled_ingredients_gains_returned_stacks() {
    var normal = Grid(("a", 10));
    normal.ReturnedStacks = new() { ["a"] = 2 };
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["x"] = new() {
        Type = "grid",
        Match = "m:x",
        Profiles = new() {
          ["normal"] = normal,
          ["cheap"] = Grid(("a", 2)), // saved before returned stacks existed
        },
      },
    };

    Assert.True(ExRecipeCosts.EnsureScaledLevel(cat, "cheap", 0.5));

    Assert.Equal(2, cat["x"].Profiles["cheap"].Ingredients!["a"]); // edit kept
    Assert.Equal(1, cat["x"].Profiles["cheap"].ReturnedStacks!["a"]);
  }

  [Fact]
  public void Normal_is_extracted_with_returned_stack_counts() {
    var world = new TestWorld();
    world.World.GridRecipes.Returns(
      new List<GridRecipe>
      {
        GridRecipe("iiex:split-n", IngReturning("iiex:casing", 1, 2)),
      }
    );
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["split"] = new() { Type = "grid", Match = "iiex:split-*" },
    };

    Assert.True(ExRecipeCosts.EnsureNormalExtracted(world.Api, cat));

    Assert.Equal(
      2,
      cat["split"].Profiles["normal"].ReturnedStacks!["iiex:casing"]
    );
  }

  [Fact]
  public void An_extracted_normal_without_returned_stacks_gains_them() {
    var world = new TestWorld();
    world.World.GridRecipes.Returns(
      new List<GridRecipe>
      {
        GridRecipe("iiex:split-n", IngReturning("iiex:casing", 1, 2)),
      }
    );
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["split"] = new() {
        Type = "grid",
        Match = "iiex:split-*",
        Profiles = new() { ["normal"] = Grid(("iiex:casing", 1)) },
      },
    };

    Assert.True(ExRecipeCosts.EnsureNormalExtracted(world.Api, cat));

    Assert.Equal(
      2,
      cat["split"].Profiles["normal"].ReturnedStacks!["iiex:casing"]
    );
  }

  [Fact]
  public void Normal_is_extracted_from_the_live_grid_recipe() {
    var world = new TestWorld();
    world.World.GridRecipes.Returns(
      new List<GridRecipe>
      {
        GridRecipe("iiex:enginewatt-n", Ing("game:rod-iron", 8)),
      }
    );

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() { Type = "grid", Match = "iiex:enginewatt-*" },
    };

    Assert.True(ExRecipeCosts.EnsureNormalExtracted(world.Api, cat));
    Assert.Equal(
      8,
      cat["watt-grid"].Profiles["normal"].Ingredients!["game:rod-iron"]
    );
  }

  [Fact]
  public void Normal_is_extracted_per_stage_from_an_rcc_block() {
    var world = new TestWorld();
    // The same ingredient in two stages stays two separate, per-stage entries.
    var props = new JObject {
      ["stages"] = new JArray { Stage("plate", 4), Stage("plate", 2) },
    };
    world.World.Blocks.Returns(
      new List<Block> { RccBlock("iiex:enginewatt-n", props) }
    );

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["watt-rcc"] = new() { Type = "rcc", Match = "iiex:enginewatt-*" },
    };

    Assert.True(ExRecipeCosts.EnsureNormalExtracted(world.Api, cat));
    var stages = cat["watt-rcc"].Profiles["normal"].Stages!;
    Assert.Equal(4, stages["0"]["plate"]);
    Assert.Equal(2, stages["1"]["plate"]);
  }

  [Fact]
  public void Normal_is_extracted_from_every_block_an_rcc_row_matches() {
    var world = new TestWorld();
    var brick = new JObject { ["stages"] = new JArray { Stage("brick", 4) } };
    var plank = new JObject { ["stages"] = new JArray { Stage("plank", 8) } };
    world.World.Blocks.Returns(
      new List<Block>
      {
        RccBlock("iiex:floor-brick-n", brick),
        RccBlock("iiex:floor-plank-n", plank),
      }
    );

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["floor-rcc"] = new() { Type = "rcc", Match = "iiex:floor-*" },
    };

    ExRecipeCosts.EnsureNormalExtracted(world.Api, cat);

    var stage = cat["floor-rcc"].Profiles["normal"].Stages!["0"];
    Assert.Equal(4, stage["brick"]);
    Assert.Equal(8, stage["plank"]);
  }

  #endregion

  #region Reconcile (robustness against bad edits)

  private static Dictionary<string, RecipeCostEntry> DefaultCat() =>
    new() {
      ["watt-rcc"] = new() {
        Type = "rcc",
        Match = "iiex:enginewatt-*",
        Profiles = new() {
          ["cheap"] = new() {
            Stages = new() { ["1"] = new() { ["plate"] = 2 } },
          },
        },
      },
      ["watt-grid"] = new() { Type = "grid", Match = "iiex:enginewatt-*" },
      ["pipe-grid"] = new() {
        Type = "grid",
        Match = "iiex:pipe-straight-*",
        Profiles = new() { ["cheap"] = new() { Quantity = 4 } },
      },
    };

  [Fact]
  public void Reconcile_restores_a_deleted_entry() {
    var live = new Dictionary<string, RecipeCostEntry>(); // player wiped everything

    Assert.True(ExRecipeCosts.Reconcile(live, DefaultCat()));

    Assert.True(live.ContainsKey("watt-rcc"));
    Assert.Equal("iiex:enginewatt-*", live["watt-rcc"].Match);
    Assert.Equal(2, live["watt-rcc"].Profiles["cheap"].Stages!["1"]["plate"]);
  }

  [Fact]
  public void Reconcile_repairs_structural_fields_and_restores_a_deleted_pinned_profile() {
    var live = new Dictionary<string, RecipeCostEntry> {
      // Player blanked the match/type and deleted the pinned cheap profile.
      ["watt-rcc"] = new() {
        Type = "grid",
        Match = "",
        Profiles = new(),
      },
    };

    Assert.True(ExRecipeCosts.Reconcile(live, DefaultCat()));

    Assert.Equal("rcc", live["watt-rcc"].Type); // restored
    Assert.Equal("iiex:enginewatt-*", live["watt-rcc"].Match); // restored
    Assert.Equal(2, live["watt-rcc"].Profiles["cheap"].Stages!["1"]["plate"]);
  }

  [Fact]
  public void Reconcile_restores_a_deleted_pinned_output_quantity() {
    var live = new Dictionary<string, RecipeCostEntry> {
      // Player kept the entry but dropped the pinned doubled output.
      ["pipe-grid"] = new() {
        Type = "grid",
        Match = "iiex:pipe-straight-*",
        Profiles = new() { ["cheap"] = Grid(("a", 1)) },
      },
    };

    ExRecipeCosts.Reconcile(live, DefaultCat());

    Assert.Equal(4, live["pipe-grid"].Profiles["cheap"].Quantity); // restored
    Assert.Equal(1, live["pipe-grid"].Profiles["cheap"].Ingredients!["a"]); // kept
  }

  [Fact]
  public void Reconcile_restores_a_deleted_pinned_returned_count() {
    var defaults = DefaultCat();
    defaults["pipe-grid"].Profiles["cheap"].ReturnedStacks = new() {
      ["a"] = 3,
    };
    var live = new Dictionary<string, RecipeCostEntry> {
      ["pipe-grid"] = new() {
        Type = "grid",
        Match = "iiex:pipe-straight-*",
        Profiles = new() { ["cheap"] = Grid(("a", 1)) },
      },
    };

    Assert.True(ExRecipeCosts.Reconcile(live, defaults));

    Assert.Equal(3, live["pipe-grid"].Profiles["cheap"].ReturnedStacks!["a"]);
  }

  [Fact]
  public void Reconcile_keeps_an_edited_returned_count() {
    var defaults = DefaultCat();
    defaults["pipe-grid"].Profiles["cheap"].ReturnedStacks = new() {
      ["a"] = 3,
    };
    var live = new Dictionary<string, RecipeCostEntry> {
      ["pipe-grid"] = new() {
        Type = "grid",
        Match = "iiex:pipe-straight-*",
        Profiles = new() {
          ["cheap"] = new() {
            Quantity = 4,
            ReturnedStacks = new() { ["a"] = 7 },
          },
        },
      },
    };

    ExRecipeCosts.Reconcile(live, defaults);

    Assert.Equal(7, live["pipe-grid"].Profiles["cheap"].ReturnedStacks!["a"]);
  }

  [Fact]
  public void Reconcile_clamps_a_nonsense_returned_count_to_one() {
    var live = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() {
        Type = "grid",
        Match = "iiex:enginewatt-*",
        Profiles = new() { ["cheap"] = Returning(("a", 0), ("b", -3)) },
      },
    };

    ExRecipeCosts.Reconcile(live, DefaultCat());

    Assert.Equal(1, live["watt-grid"].Profiles["cheap"].ReturnedStacks!["a"]);
    Assert.Equal(1, live["watt-grid"].Profiles["cheap"].ReturnedStacks!["b"]);
  }

  [Fact]
  public void Reconcile_clamps_nonsense_quantities_to_at_least_one() {
    var live = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() {
        Type = "grid",
        Match = "iiex:enginewatt-*",
        Profiles = new() {
          ["cheap"] = new() {
            Ingredients = new() { ["a"] = 0, ["b"] = -5 },
            Quantity = -2,
          },
        },
      },
    };

    ExRecipeCosts.Reconcile(live, DefaultCat());

    Assert.Equal(1, live["watt-grid"].Profiles["cheap"].Ingredients!["a"]);
    Assert.Equal(1, live["watt-grid"].Profiles["cheap"].Ingredients!["b"]);
    Assert.Equal(1, live["watt-grid"].Profiles["cheap"].Quantity);
  }

  [Fact]
  public void Reconcile_keeps_valid_player_numbers_and_extra_entries() {
    var live = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() {
        Type = "grid",
        Match = "iiex:enginewatt-*",
        Profiles = new() { ["cheap"] = Grid(("a", 3)) }, // intentional edit
      },
      ["my-custom"] = new() {
        Type = "grid",
        Match = "mod:thing",
        Profiles = new() { ["cheap"] = Grid(("x", 7)) },
      },
    };

    ExRecipeCosts.Reconcile(live, DefaultCat());

    Assert.Equal(3, live["watt-grid"].Profiles["cheap"].Ingredients!["a"]); // kept
    Assert.True(live.ContainsKey("my-custom")); // extra entry kept
    Assert.Equal(7, live["my-custom"].Profiles["cheap"].Ingredients!["x"]);
  }

  #endregion

  #region Apply

  [Fact]
  public void Applying_a_grid_profile_sets_the_ingredient_quantities() {
    var world = new TestWorld();
    var plate = Ing("game:metalplate-iron", 4);
    var rod = Ing("game:rod-iron", 8);
    world.World.GridRecipes.Returns(
      new List<GridRecipe> { GridRecipe("iiex:enginewatt-n", plate, rod) }
    );

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() {
        Type = "grid",
        Match = "iiex:enginewatt-*",
        Profiles = new() {
          ["cheap"] = Grid(("game:metalplate-iron", 2), ("game:rod-iron", 4)),
        },
      },
    };

    ExRecipeCosts.Apply(world.Api, cat, "cheap");

    Assert.Equal(2, plate.Quantity);
    Assert.Equal(4, rod.Quantity);
  }

  [Fact]
  public void Applying_a_grid_profile_can_pin_a_doubled_output() {
    var world = new TestWorld();
    var recipe = GridRecipe("iiex:pipe-straight-ns-iron");
    recipe.Output!.Quantity = 2; // authored output
    recipe.Output.ResolvedItemStack = new ItemStack { StackSize = 2 };
    world.World.GridRecipes.Returns(new List<GridRecipe> { recipe });

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["pipe-straight-grid"] = new() {
        Type = "grid",
        Match = "iiex:pipe-straight-*",
        Profiles = new() { ["cheap"] = new() { Quantity = 4 } }, // doubled
      },
    };

    ExRecipeCosts.Apply(world.Api, cat, "cheap");
    Assert.Equal(4, recipe.Output.Quantity);
    Assert.Equal(4, recipe.Output.ResolvedItemStack!.StackSize);

    // A profile with no pinned output leaves the authored count alone.
    recipe.Output.Quantity = 2;
    ExRecipeCosts.Apply(world.Api, cat, "normal");
    Assert.Equal(2, recipe.Output.Quantity);
  }

  [Fact]
  public void Applying_a_grid_profile_also_resizes_the_resolved_stack() {
    // Crafting consumes ResolvedItemStack.StackSize, not Quantity; both need updating.
    var world = new TestWorld();
    var rod = Ing("game:rod-iron", 8);
    rod.ResolvedItemStack = new ItemStack { StackSize = 8 };
    world.World.GridRecipes.Returns(
      new List<GridRecipe> { GridRecipe("iiex:enginewatt-n", rod) }
    );

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() {
        Type = "grid",
        Match = "iiex:enginewatt-*",
        Profiles = new() { ["cheap"] = Grid(("game:rod-iron", 4)) },
      },
    };

    ExRecipeCosts.Apply(world.Api, cat, "cheap");

    Assert.Equal(4, rod.Quantity);
    Assert.Equal(4, rod.ResolvedItemStack!.StackSize);
  }

  [Fact]
  public void Applying_a_cheap_profile_shrinks_a_returned_stack_and_its_resolved_size() {
    var world = new TestWorld();
    var casing = IngReturning("iiex:casing", 2, 2);
    var other = IngReturning("iiex:plate", 2, 2);
    world.World.GridRecipes.Returns(
      new List<GridRecipe> { GridRecipe("iiex:split-n", casing, other) }
    );
    var cat = new Dictionary<string, RecipeCostEntry> {
      ["split"] = new() {
        Type = "grid",
        Match = "iiex:split-*",
        Profiles = new() { ["cheap"] = Returning(("iiex:casing", 1)) },
      },
    };

    ExRecipeCosts.Apply(world.Api, cat, "cheap");

    Assert.Equal(1, casing.ReturnedStack!.Quantity);
    Assert.Equal(1, casing.ReturnedStack.ResolvedItemstack!.StackSize);
    Assert.Equal(2, other.ReturnedStack!.Quantity); // not in the profile
    Assert.Equal(2, casing.Quantity); // ingredients untouched without Ingredients
  }

  [Fact]
  public void Applying_an_rcc_profile_sets_each_stage_independently() {
    var world = new TestWorld();
    // The same ingredient in two stages (4 and 2) is set per stage, not redistributed.
    var props = new JObject {
      ["stages"] = new JArray { Stage("plate", 4), Stage("plate", 2) },
    };
    var block = RccBlock("iiex:enginewatt-n", props);
    world.World.Blocks.Returns(new List<Block> { block });

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["watt-rcc"] = new() {
        Type = "rcc",
        Match = "iiex:enginewatt-*",
        Profiles = new() {
          ["cheap"] = new() {
            Stages = new() {
              ["0"] = new() { ["plate"] = 3 },
              ["1"] = new() { ["plate"] = 1 },
            },
          },
        },
      },
    };

    ExRecipeCosts.Apply(world.Api, cat, "cheap");

    var stages = Stages(block);
    int q0 = (int)stages[0]["requireStacks"]![0]!["quantity"]!;
    int q1 = (int)stages[1]["requireStacks"]![0]!["quantity"]!;
    Assert.Equal(3, q0); // stage 0 set directly
    Assert.Equal(1, q1); // stage 1 set directly - no redistribution from stage 0
  }

  [Fact]
  public void Applying_an_unknown_profile_leaves_recipes_untouched() {
    var world = new TestWorld();
    var rod = Ing("game:rod-iron", 8);
    world.World.GridRecipes.Returns(
      new List<GridRecipe> { GridRecipe("iiex:enginewatt-n", rod) }
    );

    var cat = new Dictionary<string, RecipeCostEntry> {
      ["watt-grid"] = new() {
        Type = "grid",
        Match = "iiex:enginewatt-*",
        Profiles = new() { ["cheap"] = Grid(("game:rod-iron", 4)) },
      },
    };

    ExRecipeCosts.Apply(world.Api, cat, "normal"); // not present -> no-op

    Assert.Equal(8, rod.Quantity);
  }

  #endregion
}
