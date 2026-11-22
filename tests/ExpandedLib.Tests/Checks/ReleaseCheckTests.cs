using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Checks;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The checks of a shipped world follow what <see cref="ExDefinitions.BuildRecipeAssets"/>
/// withheld and dropped, and behave as before when it dropped nothing.</summary>
[Collection("ExDefinitions")]
public sealed class ReleaseCheckTests : IDisposable {
  private const string Domain = "relchk";
  private const string Rule = "CollectibleCollections";
  private readonly ReleaseScope _scope = new();

  public ReleaseCheckTests() => ExlibChecks.ClearDeclarations();

  public void Dispose() {
    ExlibChecks.ClearDeclarations();
    _scope.Dispose();
  }

  private static ExRecipeDef Fixture() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(ExItemDef.Create(Domain, "kept"));
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "held").Release("later")
    );
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "held2").Release("later")
    );
    ExRecipeDef def = ExRecipeDef.Create(Domain, "grid", "g");
    foreach (
      (string name, string output, string ingredient) in new[] {
        ("first", $"{Domain}:kept", "game:stick"),
        ("second", $"{Domain}:held", "game:plantedingredient"),
        ("third", $"{Domain}:kept", "game:flint"),
      }
    )
      def.Grid(g =>
        g.Name(name)
          .Pattern("A")
          .Size(1, 1)
          .Ingredient("A", i => i.Item(ingredient))
          .OutputItem(output)
      );
    ExDefinitions.RegisterRecipe(def);
    ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin());
    return def;
  }

  private static string[] Positions(JToken file, string at) =>
    [
      .. GridRecipeShapeCheck
        .Recipes(
          new RecipeStubSource().RecipeFile(at, (JArray)file),
          Domain
        )
        .Select(e => e.At),
    ];

  private static LoadedStubGame Game() =>
    new LoadedStubGame(new RecipeStubSource().Covering(Domain));

  private static CheckResult? ExemptOf(LoadedStubGame game) =>
    ExlibChecks
      .LoadedFor(game, Domain)
      .SingleOrDefault(r => r.Check == "Exempt");

  // Fails when PositionBeforeDrops returns the position it is given, or when it maps the positions
  // of a source that was not filtered.
  [Fact]
  public void A_recipe_keeps_its_position_from_before_the_drops() {
    ExRecipeDef def = Fixture();
    string file = def.Location.ToShortString();
    JToken shipped = JToken.Parse(
      Encoding.UTF8.GetString(
        ExDefinitions
          .BuildRecipeAssets(new ExDefinitionOrigin())
          .Single()
          .asset.Data
      )
    );

    Assert.Equal([$"{file}#0", $"{file}#2"], Positions(shipped, file));
    Assert.Equal(
      [$"{file}#0", $"{file}#1", $"{file}#2"],
      Positions(def.ToJson(), file)
    );
  }

  // Fails when Obtainability reports a Produces or a Gathered declaration naming only withheld
  // codes, or the snapshot of a ship-all build still holds the shipped build's.
  [Fact]
  public void A_declaration_naming_only_withheld_codes_is_not_reported_in_the_shipped_world() {
    Fixture();
    ExlibChecks.Produces(Domain, $"{Domain}:held2", "src");
    ExlibChecks.Produces(Domain, $"{Domain}:typo", "src");
    ExlibChecks.Gathered(Domain, $"{Domain}:held2", "how");
    ExlibChecks.Gathered(Domain, $"{Domain}:typo2", "how");

    Assert.Equal(
      [
        $"{Domain}:typo (made by src): matches no loaded block or item",
        $"{Domain}:typo2 (gathered: how): matches no loaded block or item",
      ],
      ObtainabilityCheck.Run(Game(), Domain).Errors
    );

    ExReleases.Override = "*";
    ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin());

    Assert.Equal(
      [
        $"{Domain}:held2 (made by src): matches no loaded block or item",
        $"{Domain}:typo (made by src): matches no loaded block or item",
        $"{Domain}:held2 (gathered: how): matches no loaded block or item",
        $"{Domain}:typo2 (gathered: how): matches no loaded block or item",
      ],
      ObtainabilityCheck.Run(Game(), Domain).Errors
    );
  }

  // Fails when an exemption naming a withheld code, a dropped recipe id or a code only a dropped
  // recipe names is reported unused, or one naming shipped content is not.
  [Fact]
  public void An_exemption_naming_withheld_content_is_not_reported_in_the_shipped_world() {
    ExRecipeDef def = Fixture();
    string file = def.Location.ToShortString();
    ExlibChecks.Exempt(Domain, Rule, $"{Domain}:held2", "withheld");
    ExlibChecks.Exempt(
      Domain,
      Rule,
      [$"{file}#1", "recipes/grid/other.json#0"],
      "dropped id"
    );
    ExlibChecks.Exempt(Domain, Rule, "game:plantedingredient", "dropped code");
    ExlibChecks.Exempt(Domain, Rule, $"{Domain}:kept", "shipped");

    CheckResult? shipped = ExemptOf(Game());

    Assert.Single(shipped!.Errors);
    Assert.Contains($"{Domain}:kept", shipped.Errors[0]);

    ExReleases.Override = "*";
    ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin());

    CheckResult? all = ExemptOf(Game());

    Assert.Equal(4, all!.Errors.Count);
  }

  // Fails when a duplicate exemption of withheld content is dropped with the unused ones.
  [Fact]
  public void A_duplicate_exemption_of_withheld_content_is_still_reported() {
    Fixture();
    ExlibChecks.Exempt(Domain, Rule, $"{Domain}:held2", "first");
    ExlibChecks.Exempt(
      Domain,
      Rule,
      [$"{Domain}:held2", "CreativeInventoryTabs"],
      "second"
    );
    LoadedStubGame game = Game()
      .Item($"{Domain}:held2", item => item.CreativeInventoryTabs = null!);

    CheckResult? result = ExemptOf(game);

    Assert.Equal(
      [
        $"{Rule} exemption of {Domain}:held2 + CreativeInventoryTabs duplicates the "
          + $"{Rule} exemption of {Domain}:held2 (second)",
      ],
      result!.Errors
    );
  }
}
