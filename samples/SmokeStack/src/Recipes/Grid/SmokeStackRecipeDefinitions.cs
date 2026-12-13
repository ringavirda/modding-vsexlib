using System;
using System.Collections.Generic;
using ExpandedLib.Definitions;
using static ExpandedLib.Definitions.ExIngredients;

namespace SmokeStack.Recipes.Grid;

/// <summary>Grid recipes of the smoke stack: the intake, the anchor the stack column is built up from, and the
/// pair of iron ingots drawn into a rod, which the setups use to read a crafted stack's grade.</summary>
public class SmokeStackRecipeDefinitions : IExRecipeDefProvider {
  /// <summary>Refractory brick of any tier, capturing the tier as <c>{tier}</c> for the output variant.</summary>
  private static Func<IngredientBuilder, IngredientBuilder> RefractoryTier(
    int qty
  ) =>
    i =>
      i.Item("game:refractorybrick-fired-*")
        .Named("tier", "tier1", "tier2", "tier3")
        .Quantity(qty);

  public static IEnumerable<ExRecipeDef> Definitions(string domain) =>
    [
      ExRecipeDef
        .Create(domain, "grid", "smokestack")
        .GridObject(r =>
          r.Name("Smoke Stack Intake")
            .Pattern("BHB,_P_,BNB")
            .Size(3, 3)
            .Ingredient("B", RefractoryTier(4))
            .Ingredient("N", Nails(2))
            .Ingredient("H", Hammer)
            .Ingredient("P", i => i.Item("game:ingot-iron").Quantity(2))
            .OutputBlock($"{domain}:smokestack-intake-{{tier}}-n")
        ),
      ExRecipeDef
        .Create(domain, "grid", "ingotpair")
        .GridObject(r =>
          r.Name("Smoke Stack Ingot Pair")
            .Pattern("AB")
            .Size(2, 1)
            .Ingredient("A", i => i.Item("game:ingot-iron"))
            .Ingredient("B", i => i.Item("game:ingot-iron"))
            .OutputItem("game:rod-iron")
        ),
    ];
}
