#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>What each exlib source reads into an edge, and the line the edge prints.</summary>
public sealed class ProcessTextSourcesTests
{
  private static readonly Dictionary<string, string> Names = new()
  {
    ["t:casting"] = "Saddle casting",
    ["t:saddle"] = "Lathe saddle",
    ["t:plank"] = "Plank",
    ["t:pulley"] = "Pulley blank",
    ["t:diagram-saddle"] = "Lathe diagram",
    ["t:diagram-bin"] = "Bin diagram",
    ["t:lathe"] = "Lathe",
    ["t:plate"] = "Plate",
    ["t:bolt"] = "Bolt",
    ["t:nail"] = "Nail",
    ["t:strip"] = "Strip",
  };

  private static GridRecipe Recipe(
    string name,
    string output,
    int outputCount,
    string? diagram = null,
    bool consume = false,
    params (string Code, int Quantity)[] inputs
  )
  {
    var attributes = new JObject();
    if (diagram != null)
      attributes["diagram"] = diagram;
    if (consume)
      attributes["consumeDiagram"] = true;
    return new GridRecipe
    {
      Name = new AssetLocation(name),
      Output = new CraftingRecipeIngredient
      {
        Type = EnumItemClass.Item,
        Code = new AssetLocation(output),
        Quantity = outputCount,
      },
      Ingredients = inputs.ToDictionary(
        i => i.Code,
        i => new CraftingRecipeIngredient
        {
          Type = EnumItemClass.Item,
          Code = new AssetLocation(i.Code),
          Quantity = i.Quantity,
        }
      ),
      Attributes = new JsonObject(attributes),
    };
  }

  private static CraftSequenceRegistry Sequences(
    string machine,
    string recipe,
    int steps
  )
  {
    var registry = new CraftSequenceRegistry();
    registry.Contribute(
      new CraftSequenceSet(
        CraftSequenceSet.CurrentSchema,
        machine,
        [
          new CraftSequence(
            recipe,
            [
              .. Enumerable
                .Range(0, steps)
                .Select(_ => new CraftStep(
                  "game:file-*",
                  null,
                  1f,
                  null,
                  null,
                  null
                )),
            ],
            []
          ),
        ]
      )
    );
    return registry;
  }

  private static ProcessText Built(IProcessTextSource source, TestWorld world)
  {
    var text = new ProcessText();
    text.Register(source);
    text.Build(world.World);
    return text;
  }

  // Fails when the step count is off by one: the sequence's own count is Steps.Length.
  [Fact]
  public void Vice_route_reads_its_step_count()
  {
    using var world = new TestWorld();
    world.World.GridRecipes.Add(
      Recipe("t:saddle (vice)", "t:saddle", 1, inputs: [("t:casting", 1)])
    );
    ProcessText text = Built(
      new CraftSequenceTextSource(
        Sequences("workbench-vice", "t:saddle (vice)", 4)
      ),
      world
    );

    string line = text.MadeFrom("t:saddle", ProcessTextWords.Of(Names))!;

    Assert.Equal(
      "Made from: a saddle casting, worked at the vice bench in 4 steps",
      line
    );
  }

  // Fails when the job's count is read from its input count: a 3-piece input yielding 2 then reads 3.
  [Fact]
  public void Job_count_is_the_output_count()
  {
    using var world = new TestWorld();
    var jobs = new ProcessJobRegistry();
    jobs.Contribute(
      new ProcessJobSet(
        ProcessJobSet.CurrentSchema,
        "shear",
        [new ProcessJob("t:strip", "t:nail", 2, null, null, 0f, InputCount: 3)]
      )
    );
    ProcessText text = Built(new ProcessJobTextSource(jobs), world);

    string line = text.UsedFor("t:strip", ProcessTextWords.Of(Names))!;

    Assert.Equal("Used for: cut at the shear, into 2x nail", line);
  }

  // Fails when the line says the kept diagram is spent: a recipe that does not consume its diagram is kept.
  [Fact]
  public void Diagram_is_kept_on_the_line()
  {
    using var world = new TestWorld();
    world.World.GridRecipes.Add(
      Recipe(
        "t:carve",
        "t:saddle",
        1,
        "t:diagram-saddle",
        false,
        ("t:plank", 2)
      )
    );
    world.World.GridRecipes.Add(
      Recipe("t:spend", "t:plate", 1, "t:diagram-bin", true, ("t:plank", 1))
    );
    ProcessText text = Built(new RecipeDiagramTextSource(), world);
    ProcessWords words = ProcessTextWords.Of(Names);

    Assert.Equal(
      "Made from: 2x plank, carved with the lathe diagram; the diagram is kept",
      text.MadeFrom("t:saddle", words)
    );
    Assert.Equal(
      "Made from: a plank, carved with the bin diagram, which it spends",
      text.MadeFrom("t:plate", words)
    );
  }

  // Fails when a product two diagrams make is described by the first alone (mutant: the recipe's own diagram in
  // place of its twins').
  [Fact]
  public void Two_kept_diagrams_of_one_recipe_are_both_named()
  {
    using var world = new TestWorld();
    foreach (string diagram in new[] { "t:diagram-saddle", "t:diagram-bin" })
    {
      GridRecipe recipe = Recipe(
        diagram,
        "t:saddle",
        1,
        diagram,
        false,
        ("t:plank", 2)
      );
      recipe.Output.ResolvedItemStack = new ItemStack(
        world.RegisterItem("t:saddle")
      );
      recipe.ResolvedIngredients = [.. recipe.Ingredients.Values];
      world.World.GridRecipes.Add(recipe);
    }
    ProcessText text = Built(new RecipeDiagramTextSource(), world);

    Assert.Equal(
      "Made from: 2x plank, carved with the lathe diagram or bin diagram; the diagram is kept",
      text.MadeFrom("t:saddle", ProcessTextWords.Of(Names))
    );
  }

  // Fails when a recipe of several ingredients reads as carved rather than assembled.
  [Fact]
  public void Several_ingredients_are_assembled()
  {
    using var world = new TestWorld();
    world.World.GridRecipes.Add(
      Recipe(
        "t:assemble",
        "t:saddle",
        1,
        "t:diagram-saddle",
        false,
        ("t:plate", 2),
        ("t:bolt", 4)
      )
    );
    ProcessText text = Built(new RecipeDiagramTextSource(), world);

    Assert.Equal(
      "Made from: 2x plate, assembled with 4x bolt with the lathe diagram; the diagram is kept",
      text.MadeFrom("t:saddle", ProcessTextWords.Of(Names))
    );
  }

  // Fails when the line names the stage that takes the material instead of the structure it builds.
  [Fact]
  public void Bill_names_its_structure()
  {
    using var world = new TestWorld();
    var properties = new Definitions.ConstructionStages()
      .Stage(_ => { })
      .Stage(s => s.Require("t:casting", 1))
      .Stage(s => s.Require("t:casting", 1).Require("t:bolt", 4))
      .Build();
    Block block = TestBlocks.Configure(new Block(), "t:lathe", 7001);
    block.BlockEntityBehaviors =
    [
      new BlockEntityBehaviorType
      {
        Name = "ExRightClickConstructable",
        properties = new JsonObject(properties),
      },
    ];
    world.Register(block);
    ProcessText text = Built(new ConstructionTextSource(), world);
    ProcessWords words = ProcessTextWords.Of(Names);

    Assert.Equal(
      "Used for: building the lathe",
      text.UsedFor("t:casting", words)
    );
    Assert.Equal(2, text.EdgesFor("t:casting").Single().InputCount);
    Assert.Null(text.MadeFrom("t:lathe", words));
  }

  // Fails when the source reads a recipe that a diagram key owns: the vice line then names it twice.
  [Fact]
  public void A_diagram_recipe_is_left_to_the_diagram_source()
  {
    using var world = new TestWorld();
    world.World.GridRecipes.Add(
      Recipe("t:both", "t:saddle", 1, "t:diagram-saddle", false, ("t:plank", 2))
    );

    var edges = new CraftSequenceTextSource(
      Sequences("workbench-vice", "t:both", 2)
    ).Edges(world.World);

    Assert.Empty(edges);
  }

  // Fails when the job's action is not the machine's job key.
  [Fact]
  public void A_job_acts_by_its_machine_key()
  {
    using var world = new TestWorld();
    var jobs = new ProcessJobRegistry();
    jobs.Contribute(
      new ProcessJobSet(
        ProcessJobSet.CurrentSchema,
        "shear",
        [new ProcessJob("t:strip", "t:nail", 2, null, null, 0f)]
      )
    );

    ProcessEdge edge = new ProcessJobTextSource(jobs)
      .Edges(world.World)
      .Single();

    Assert.Equal("exlib:processtext-action-job-shear", edge.Action);
  }

  // Fails when a staged job, which takes a piece at a gauge, is an action line of its input's tooltip (mutant:
  // HandbookOnly left false).
  [Fact]
  public void A_staged_job_is_for_the_handbook_only()
  {
    using var world = new TestWorld();
    var jobs = new ProcessJobRegistry();
    jobs.Contribute(
      new ProcessJobSet(
        ProcessJobSet.CurrentSchema,
        "shear",
        [
          new ProcessJob("t:pile", "t:bar", 4, 1.0f, "grooved", 0f),
          new ProcessJob("t:bar", "t:half", 2, null, null, 0f),
        ]
      )
    );

    ProcessEdge[] edges =
    [
      .. new ProcessJobTextSource(jobs).Edges(world.World),
    ];

    Assert.True(edges.Single(e => e.Input == "t:pile").HandbookOnly);
    Assert.False(edges.Single(e => e.Input == "t:bar").HandbookOnly);
  }

  // Fails when the vice route's action drops its step count or names another station.
  [Fact]
  public void A_sequence_acts_with_its_step_count()
  {
    using var world = new TestWorld();
    world.World.GridRecipes.Add(
      Recipe("t:saddle (vice)", "t:saddle", 1, inputs: [("t:casting", 1)])
    );

    ProcessEdge edge = new CraftSequenceTextSource(
      Sequences("workbench-vice", "t:saddle (vice)", 4)
    )
      .Edges(world.World)
      .Single();

    Assert.Equal("exlib:processtext-action-craft-workbench-vice", edge.Action);
    Assert.Equal([4], edge.ActionArgs);
  }

  // Fails when a diagram has no edge of its own, the handbook list reads it, or the product prints by a part of its name
  // (mutant: FullName dropped from the diagram edge).
  [Fact]
  public void A_diagram_takes_the_product_with_no_process_text()
  {
    using var world = new TestWorld();
    world.World.GridRecipes.Add(
      Recipe(
        "t:carve",
        "t:saddle",
        1,
        "t:diagram-saddle",
        false,
        ("t:plank", 2)
      )
    );

    ProcessEdge edge = new RecipeDiagramTextSource()
      .Edges(world.World)
      .Single(e => e.Input == "t:diagram-saddle");

    Assert.Equal("t:saddle", edge.Output);
    Assert.Equal("", edge.Process);
    Assert.Equal("exlib:processtext-action-diagram", edge.Action);
    Assert.True(edge.FullName);
  }

  // Fails when what only an optional stage takes is told as a part the block needs, or is counted with the rest
  // (mutants: the optional detail left out; the Optional test dropped from the sum).
  [Fact]
  public void A_material_of_an_optional_stage_alone_is_told_as_one()
  {
    using var world = new TestWorld();
    var properties = new Definitions.ConstructionStages()
      .Stage(_ => { })
      .Stage(s => s.Require("t:casting", 1))
      .Stage(s => s.Require("t:casting", 2).Require("t:vice", 1).Optional())
      .Build();
    Block block = TestBlocks.Configure(new Block(), "t:bench", 7001);
    block.BlockEntityBehaviors =
    [
      new BlockEntityBehaviorType
      {
        Name = "ExRightClickConstructable",
        properties = new JsonObject(properties),
      },
    ];
    world.Register(block);

    Assert.Equal(
      [
        ("t:casting", 1, ""),
        ("t:vice", 1, "exlib:processtext-building-optional"),
      ],
      new ConstructionTextSource()
        .Edges(world.World)
        .Select(e =>
          (
            e.Input,
            e.InputCount,
            string.Join(",", e.Details.Select(d => d.Key))
          )
        )
    );
  }

  // Fails when a block is listed once a side or by a side no player holds, or two blocks of one first word as one.
  [Theory]
  [InlineData("side")]
  [InlineData("orientation")]
  public void A_turned_block_is_listed_once_by_the_side_a_player_holds(
    string group
  )
  {
    using var world = new TestWorld();
    var properties = new Definitions.ConstructionStages()
      .Stage(s => s.Require("t:casting", 1))
      .Build();
    int id = 7001;
    foreach (string path in new[] { "lathe", "press" })
    foreach (string side in new[] { "n", "e", "s" })
    {
      Block block = TestBlocks.Configure(
        new Block(),
        $"t:forming-{path}-{side}",
        id++
      );
      block.Variant = new(new Dictionary<string, string> { [group] = side });
      block.CreativeInventoryTabs = side == "e" ? ["t"] : [];
      block.BlockEntityBehaviors =
      [
        new BlockEntityBehaviorType
        {
          Name = "ExRightClickConstructable",
          properties = new JsonObject(properties),
        },
      ];
      world.Register(block);
    }

    Assert.Equal(
      ["t:forming-lathe-e", "t:forming-press-e"],
      new ConstructionTextSource().Edges(world.World).Select(e => e.Output)
    );
  }

  // Fails when an item of another domain is told it is built into the structure, or the structure prints by a part of its
  // name (mutant: FullName dropped from the construction edge).
  [Fact]
  public void Only_an_item_of_the_blocks_domain_has_a_build_action()
  {
    using var world = new TestWorld();
    var properties = new Definitions.ConstructionStages()
      .Stage(s => s.Require("t:casting", 1).Require("game:brick", 4))
      .Build();
    Block block = TestBlocks.Configure(new Block(), "t:lathe", 7001);
    block.BlockEntityBehaviors =
    [
      new BlockEntityBehaviorType
      {
        Name = "ExRightClickConstructable",
        properties = new JsonObject(properties),
      },
    ];
    world.Register(block);

    ProcessEdge[] edges = [.. new ConstructionTextSource().Edges(world.World)];

    Assert.Equal(
      "exlib:processtext-action-built",
      edges.Single(e => e.Input == "t:casting").Action
    );
    Assert.True(edges.Single(e => e.Input == "t:casting").FullName);
    Assert.Null(edges.Single(e => e.Input == "game:brick").Action);
  }

  // Fails when a client's tool, Consume false and no IsTool, is read as a part of the product.
  [Fact]
  public void A_clients_recipe_consumes_no_tool()
  {
    using var world = new TestWorld();
    Item plank = world.RegisterItem("t:plank");
    Item chisel = world.RegisterItem("t:chisel");
    Item box = world.RegisterItem("t:box");
    CraftingRecipeIngredient Cell(Item item, int quantity, bool tool) =>
      new()
      {
        Type = EnumItemClass.Item,
        Code = item.Code,
        Quantity = quantity,
        IsTool = tool,
        Consume = !tool,
        ResolvedItemStack = new ItemStack(item, quantity),
      };
    GridRecipe recipe = world.Received(
      new GridRecipe
      {
        Name = new AssetLocation("t:box"),
        Width = 2,
        Height = 1,
        Output = Cell(box, 1, false),
        Ingredients = [],
        IngredientPattern = "",
        ResolvedIngredients = [Cell(plank, 2, false), Cell(chisel, 1, true)],
        Attributes = new JsonObject(new JObject()),
      }
    );

    Assert.Equal([("t:plank", 2)], RecipeInputs.Consumed(recipe));
  }
}
#endif
