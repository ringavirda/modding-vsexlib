using System;
using System.Linq;
using System.Text;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>An entry of a recipe file whose output or an ingredient names only withheld codes is
/// left out of <see cref="ExDefinitions.BuildRecipeAssets"/>, and its grid name is recorded.</summary>
[Collection("ExDefinitions")]
public class ReleaseRecipeTests : IDisposable {
  private const string Domain = "relrec";
  private readonly ReleaseScope _scope = new();

  public ReleaseRecipeTests() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(ExItemDef.Create(Domain, "kept"));
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "held").Release("later")
    );
    ExDefinitions.RegisterItem(
      ExItemDef
        .Create(Domain, "rod")
        .VariantGroup("metal", "a", "b")
        .Release("later")
    );
    ExDefinitions.RegisterItem(
      ExItemDef
        .Create(Domain, "plate")
        .VariantGroup("metal", "iron", "steel")
        .ReleaseVariants("later", "plate-steel")
    );
    ExDefinitions.RegisterItem(
      ExItemDef
        .Create(Domain, "ingot")
        .VariantGroupFromProperties("metal", "game:worldproperties/metal")
        .Release("later")
    );
  }

  public void Dispose() => _scope.Dispose();

  private static JToken Emitted(string file) {
    var asset = ExDefinitions
      .BuildRecipeAssets(new ExDefinitionOrigin())
      .Single(a => a.location.Path.EndsWith("/" + file + ".json"))
      .asset;
    return JToken.Parse(Encoding.UTF8.GetString(asset.Data));
  }

  private static ExRecipeDef Grid(
    string file,
    params (string name, string output, string ingredient)[] entries
  ) {
    ExRecipeDef def = ExRecipeDef.Create(Domain, "grid", file);
    foreach (var (name, output, ingredient) in entries)
      def.Grid(g =>
        g.Name(name)
          .Pattern("A")
          .Size(1, 1)
          .Ingredient("A", i => i.Item(ingredient))
          .OutputItem(output)
      );
    ExDefinitions.RegisterRecipe(def);
    return def;
  }

  private static string[] Names(JToken file) =>
    [.. file.Select(e => (string)e["name"]!)];

  [Fact]
  public void An_exact_output_or_ingredient_code_of_a_withheld_def_drops_the_entry() {
    Grid(
      "g",
      ("keeps", $"{Domain}:kept", "game:stick"),
      ("dropsout", $"{Domain}:held", "game:stick"),
      ("dropsin", "game:stick", $"{Domain}:held")
    );

    Assert.Equal(["keeps"], Names(Emitted("g")));
    Assert.Equal(2, ExDefinitions.DroppedRecipes);
  }

  [Fact]
  public void A_wildcard_whose_every_match_is_withheld_drops_and_a_mixed_one_stays() {
    Grid(
      "g",
      ("allheld", "game:stick", $"{Domain}:rod-*"),
      ("placeholder", "game:stick", $"{Domain}:rod-{{metal}}"),
      ("mixed", "game:stick", $"{Domain}:plate-*"),
      ("unknown", "game:stick", "game:ingot-*")
    );

    Assert.Equal(["mixed", "unknown"], Names(Emitted("g")));
  }

  [Fact]
  public void A_wildcard_ingredient_loses_the_allowedVariants_whose_code_is_withheld() {
    ExRecipeDef def = ExRecipeDef.Create(Domain, "grid", "g");
    def.Grid(g =>
      g.Name("some")
        .Pattern("A")
        .Size(1, 1)
        .Ingredient(
          "A",
          i => i.Item($"{Domain}:plate-*").Named("metal", "iron", "steel")
        )
        .OutputItem("game:stick")
    );
    def.Grid(g =>
      g.Name("none")
        .Pattern("A")
        .Size(1, 1)
        .Ingredient(
          "A",
          i => i.Item($"{Domain}:plate-*").Named("metal", "steel")
        )
        .OutputItem("game:stick")
    );
    ExDefinitions.RegisterRecipe(def);

    JToken file = Emitted("g");

    Assert.Equal(["some"], Names(file));
    Assert.Equal(
      ["iron"],
      file[0]!["ingredients"]!["A"]!["allowedVariants"]!.Select(v => (string)v!)
    );
  }

  [Fact]
  public void A_file_the_drops_empty_is_not_emitted_and_a_single_object_drops_whole() {
    Grid("array", ("a", $"{Domain}:held", "game:stick"));
    ExDefinitions.RegisterRecipe(
      ExRecipeDef
        .Create(Domain, "smithing", "single")
        .Body(
          JObject.Parse(
            $$"""{ "ingredient": { "type": "item", "code": "{{Domain}}:held" }, "output": { "type": "item", "code": "game:stick" } }"""
          )
        )
    );
    Grid("other", ("b", $"{Domain}:kept", "game:stick"));

    string[] emitted =
    [
      .. ExDefinitions
        .BuildRecipeAssets(new ExDefinitionOrigin())
        .Select(a => a.location.Path),
    ];

    Assert.Equal(["recipes/grid/other.json"], emitted);
  }

  [Fact]
  public void Each_dropped_grid_name_is_recorded_as_written_and_qualified() {
    Grid("g", ("held one", $"{Domain}:held", "game:stick"));
    ExDefinitions.RegisterRecipe(
      ExRecipeDef
        .Create(Domain, "smithing", "s")
        .Add(
          JObject.Parse(
            $$"""{ "name": "smith held", "ingredient": { "code": "{{Domain}}:held" }, "output": { "code": "game:stick" } }"""
          )
        )
    );

    _ = ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin()).ToList();

    Assert.Equal(
      ["held one", $"{Domain}:held one"],
      ExDefinitions.DroppedRecipeNames.Order()
    );
  }

  [Fact]
  public void A_withheld_def_with_a_worldproperty_group_drops_entries_naming_its_codes_by_prefix() {
    Grid(
      "g",
      ("prefixed", $"{Domain}:ingot-a-b", "game:stick"),
      ("unrelated", $"{Domain}:ingots-a", "game:stick")
    );

    Assert.Equal(["unrelated"], Names(Emitted("g")));
  }

  [Fact]
  public void A_shipped_def_with_a_longer_code_keeps_its_own_codes_from_the_prefix() {
    ExDefinitions.RegisterItem(ExItemDef.Create(Domain, "ingot-x"));
    Grid(
      "g",
      ("shipped", $"{Domain}:ingot-x-y", "game:stick"),
      ("withheld", $"{Domain}:ingot-z-y", "game:stick")
    );

    Assert.Equal(["shipped"], Names(Emitted("g")));
  }

  [Fact]
  public void Nothing_is_dropped_when_the_release_ships_everything() {
    ExReleases.Override = "*";
    Grid("g", ("a", $"{Domain}:held", "game:stick"));

    Assert.Equal(["a"], Names(Emitted("g")));
    Assert.Empty(ExDefinitions.DroppedRecipeNames);
  }
}
