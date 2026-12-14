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
}
#endif
