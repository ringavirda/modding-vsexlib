#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Machines;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>What a grid recipe consumes and makes, read for <see cref="ProcessEdge"/>s.</summary>
internal static class RecipeInputs
{
  /// <summary>The consumed ingredients, each code once with its summed quantity, in grid order; tools and
  /// wildcard ingredients left out.</summary>
  public static List<(string Code, int Count)> Consumed(GridRecipe recipe)
  {
    IEnumerable<CraftingRecipeIngredient?> cells =
      recipe.ResolvedIngredients
      ?? (IEnumerable<CraftingRecipeIngredient?>?)recipe.Ingredients?.Values
      ?? [];
    var consumed = new List<(string Code, int Count)>();
    foreach (CraftingRecipeIngredient? cell in cells)
    {
      if (cell == null || RecipeDiagram.IsKept(cell))
        continue;
      string? code =
        cell.ResolvedItemStack?.Collectible.Code.ToString()
        ?? cell.Code?.ToString();
      if (code == null || code.Contains('*'))
        continue;
      int at = consumed.FindIndex(c => c.Code == code);
      if (at < 0)
        consumed.Add((code, cell.Quantity));
      else
        consumed[at] = (code, consumed[at].Count + cell.Quantity);
    }
    return consumed;
  }

  /// <summary>The product's full code and count, or null when the recipe makes nothing named.</summary>
  public static (string Code, int Count)? Product(GridRecipe recipe)
  {
    CraftingRecipeIngredient? output = recipe.Output;
    string? code =
      output?.ResolvedItemStack?.Collectible.Code.ToString()
      ?? output?.Code?.ToString();
    return code == null || output == null ? null : (code, output.Quantity);
  }

  /// <summary>The ingredients after the first as <c>with</c> details.</summary>
  public static IEnumerable<ProcessDetail> Extras(
    List<(string Code, int Count)> consumed
  ) =>
    consumed
      .Skip(1)
      .Select(c =>
        c.Count > 1
          ? new ProcessDetail(
            ExlibLang.ProcesstextWithCount,
            c.Count.ToString(),
            "item:" + c.Code
          )
          : new ProcessDetail(ExlibLang.ProcesstextWith, "item:" + c.Code)
      );
}
#endif
