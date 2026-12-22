using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Checks;

/// <summary>
/// Checks every grid recipe in a domain against the pattern the game reads: each ingredient key
/// is placed by <c>ingredientPattern</c>, each pattern letter has an ingredient, the pattern
/// fills its declared width and height, and the grid fits the domain's largest crafting grid.
/// </summary>
/// <remarks>A key the pattern never places is never consumed and never shown, so two recipes
/// differing only in it take the same input. A letter with no key or a pattern of another length
/// than width times height fails the recipe at load (<c>GridRecipe.Resolve</c>), and a grid wider
/// or taller than the largest crafting grid, 3x3 unless
/// <see cref="ExlibChecks.CraftingGrid"/> declares more, never matches (<c>GridRecipe.Matches</c>). A recipe
/// with a <c>diagram</c> attribute is crafted at the workbench and fits its 5x5 grid in every domain. A grid recipe is one under <c>recipes/grid/</c>; its properties
/// are read case-insensitively, as the game's loader reads them.</remarks>
public static class GridRecipeShapeCheck {
  /// <summary>The hand crafting grid's width and height, in slots, and a recipe's grid size when
  /// it declares none.</summary>
  internal const int GridSize = 3;

  /// <summary>Every key, letter, pattern length or grid size in <paramref name="domain"/>'s grid
  /// recipes the game cannot place.</summary>
  /// <param name="source">The recipes to read.</param>
  /// <param name="domain">The domain whose grid recipes are checked.</param>
  /// <returns>The check's <see cref="CheckResult"/>, named <c>GridRecipeShape</c>, one error per
  /// unplaced key, keyless letter, pattern not filling its grid and oversized grid; no errors when
  /// none. The size bound is the largest grid declared for <paramref name="domain"/> with
  /// <see cref="ExlibChecks.CraftingGrid"/>, 3x3 when none, and at least 5x5 for a recipe with a
  /// <c>diagram</c> attribute.</returns>
  public static CheckResult Run(ICheckSource source, string domain) =>
    Run(source, domain, ExlibChecks.Grids(domain));

  /// <summary>Runs the check with <paramref name="grids"/> as the grids held: the hand grid, then the
  /// larger ones smallest first, as <see cref="ExlibChecks.Ordered"/> returns them.</summary>
  internal static CheckResult Run(
    ICheckSource source,
    string domain,
    IReadOnlyList<ExlibChecks.Grid> grids
  ) {
    var errors = new List<string>();
    ExlibChecks.Grid largest = grids.MaxBy(g => g.Size)!;
    ExlibChecks.Grid forDiagrams =
      largest.Size < ExlibChecks.DiagramGrid.Size
        ? ExlibChecks.DiagramGrid
        : largest;
    foreach (GridEntry recipe in Recipes(source, domain)) {
      foreach (
        string key in recipe.Ingredients.Keys.Where(k =>
          !recipe.Cells.Contains(k)
        )
      )
        errors.Add(
          $"{recipe.Where}: key {key} is not in the pattern {recipe.RawPattern}"
        );
      foreach (string letter in recipe.Cells.Where(IsLetter).Distinct())
        if (!recipe.Ingredients.ContainsKey(letter))
          errors.Add($"{recipe.Where}: letter {letter} has no key");
      if (recipe.Width * recipe.Height != recipe.Cells.Count)
        errors.Add(
          $"{recipe.Where}: pattern {recipe.RawPattern} has {recipe.Cells.Count} slots, "
            + $"not {recipe.Width}x{recipe.Height}"
        );
      ExlibChecks.Grid bound = NamesDiagram(recipe) ? forDiagrams : largest;
      if (recipe.Width > bound.Size || recipe.Height > bound.Size)
        errors.Add(
          $"{recipe.Where}: grid {recipe.Width}x{recipe.Height} is larger than "
            + (
              bound == ExlibChecks.Hand
                ? $"{bound.Size}x{bound.Size}"
                : $"the {bound.Size}x{bound.Size} grid of {bound.Station}"
            )
        );
    }
    return new CheckResult("GridRecipeShape", domain, errors);
  }

  private static bool NamesDiagram(GridEntry recipe) =>
    Prop(recipe.Json, "attributes") is JObject attributes
    && Prop(attributes, "diagram") != null;

  /// <summary>One grid recipe as the game resolves it.</summary>
  /// <param name="Where">The recipe's file, its position among the file's recipes from 0, counted before the shipped release's drops, and its
  /// name, or its output code when it has none: <c>mod:recipes/grid/a.json#1 (Crate)</c>.</param>
  /// <param name="At">The recipe's file and position alone, counted as in <paramref name="Where"/>:
  /// <c>mod:recipes/grid/a.json#1</c>.</param>
  /// <param name="Json">The recipe object.</param>
  /// <param name="RawPattern">The pattern as written, or an empty string.</param>
  /// <param name="Cells">The pattern with row separators removed, one entry per slot, row by
  /// row.</param>
  /// <param name="Width">The declared width in slots; 3 when not declared.</param>
  /// <param name="Height">The declared height in slots; 3 when not declared.</param>
  /// <param name="Ingredients">Every key of <c>ingredients</c>, to its ingredient.</param>
  internal sealed record GridEntry(
    string Where,
    string At,
    JObject Json,
    string RawPattern,
    IReadOnlyList<string> Cells,
    int Width,
    int Height,
    IReadOnlyDictionary<string, JObject> Ingredients
  );

  /// <summary>Every grid recipe <paramref name="domain"/> ships, in source order.</summary>
  internal static IEnumerable<GridEntry> Recipes(
    ICheckSource source,
    string domain
  ) {
    var positions = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach ((AssetLocation file, JObject json) in source.Recipes(domain)) {
      string at = file.ToShortString();
      // The position is the entry's place in its file before withheld entries were dropped.
      int position = json.Parent is JArray siblings
        ? ExDefinitions.PositionBeforeDrops(
          at,
          siblings.Take(siblings.IndexOf(json)).Count(t => t is JObject),
          siblings.Count(t => t is JObject)
        )
        : positions[at] = positions.GetValueOrDefault(at, -1) + 1;
      if (!file.Path.StartsWith("recipes/grid/", StringComparison.Ordinal))
        continue;
      string pattern = (string?)Prop(json, "ingredientPattern") ?? "";
      var keys = new Dictionary<string, JObject>(StringComparer.Ordinal);
      if (Prop(json, "ingredients") is JObject ingredients)
        foreach (JProperty key in ingredients.Properties())
          keys[key.Name] = key.Value as JObject ?? [];
      string label =
        (string?)Prop(json, "name")
        ?? (string?)(Prop(json, "output") as JObject)?["code"]
        ?? "(unnamed)";
      yield return new GridEntry(
        $"{at}#{position} ({label})",
        $"{at}#{position}",
        json,
        pattern,
        [
          .. pattern
            .Where(c => c is not (',' or '\t' or '\r' or '\n'))
            .Select(c => c.ToString()),
        ],
        (int?)Prop(json, "width") ?? GridSize,
        (int?)Prop(json, "height") ?? GridSize,
        keys
      );
    }
  }

  /// <summary>Whether a pattern slot names an ingredient: anything but <c>_</c> and a
  /// space.</summary>
  internal static bool IsLetter(string cell) => cell is not ("_" or " ");

  /// <summary><paramref name="name"/>'s value on <paramref name="json"/>, matched
  /// case-insensitively; null when absent.</summary>
  internal static JToken? Prop(JObject json, string name) =>
    json.GetValue(name, StringComparison.OrdinalIgnoreCase);
}
