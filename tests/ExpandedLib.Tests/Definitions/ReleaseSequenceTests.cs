using System;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A craft sequence filed under a recipe the shipped release left out is skipped by
/// <see cref="CraftSequenceLoader"/> without an error.</summary>
[Collection("ExDefinitions")]
public class ReleaseSequenceTests : IDisposable {
  private const string Domain = "relseq";
  private readonly ReleaseScope _scope = new();

  public void Dispose() => _scope.Dispose();

  private static string Sequences(params string[] recipes) =>
    $$"""
    { "schema": 1, "machine": "workbench", "sequences": [ {{string.Join(
      ",",
      recipes.Select(r => $$"""{ "recipe": "{{r}}", "steps": [ { "seconds": 1 } ] }""")
    )}} ] }
    """;

  [Fact]
  public void A_sequence_of_a_dropped_recipe_is_skipped_and_the_rest_load() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "held").Release("later")
    );
    ExDefinitions.RegisterRecipe(
      ExRecipeDef
        .Create(Domain, "grid", "g")
        .Grid(g =>
          g.Name("held thing")
            .Pattern("A")
            .Size(1, 1)
            .Ingredient("A", i => i.Item("game:stick"))
            .OutputItem($"{Domain}:held")
        )
    );
    _ = ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin()).ToList();
    var registry = new CraftSequenceRegistry();

    var errors = CraftSequenceLoader.Load(
      [
        (
          $"{Domain}:config/craftsequences/w.json",
          Sequences($"{Domain}:held thing", $"{Domain}:kept thing")
        ),
      ],
      registry
    );

    Assert.Empty(errors);
    Assert.Equal(
      [$"{Domain}:kept thing"],
      registry.Sequences("workbench").Select(s => s.Recipe)
    );
  }

  [Fact]
  public void A_sequence_loads_when_no_recipe_was_dropped() {
    var registry = new CraftSequenceRegistry();

    CraftSequenceLoader.Load(
      [
        (
          $"{Domain}:config/craftsequences/w.json",
          Sequences($"{Domain}:held thing")
        ),
      ],
      registry
    );

    Assert.Single(registry.Sequences("workbench"));
  }
}
