#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Bills;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Machines;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Testing;

/// <summary>Where a recipe is crafted.</summary>
internal enum CraftWalkClass
{
  /// <summary>The 3 x 3 hand grid.</summary>
  HandGrid,

  /// <summary>A station whose orders hold the recipe: wider or taller than the hand grid.</summary>
  GridStation,

  /// <summary>Smithing, clay forming, a process or a construction: followed, not crafted.</summary>
  Followed,
}

/// <summary>One thing an edge asks for: the loaded codes that satisfy it.</summary>
/// <param name="Label">The ingredient's code as the recipe writes it.</param>
/// <param name="Codes">Every loaded code that satisfies it.</param>
internal sealed record WalkNeed(string Label, IReadOnlyList<string> Codes);

/// <summary>One recipe of the walk's graph.</summary>
/// <param name="Kind">The registry: <c>grid</c>, <c>smithing</c> or <c>clay forming</c>.</param>
/// <param name="Name">The recipe's name, or its output when it has none.</param>
/// <param name="Class">Where the recipe is crafted.</param>
/// <param name="Needs">What the recipe asks for, one entry for each distinct ingredient.</param>
/// <param name="Output">The code the recipe makes.</param>
/// <param name="OnTrust">Whether an ingredient carries attributes the walk takes on trust.</param>
/// <param name="Grid">The grid recipe behind a grid edge; null for the others.</param>
/// <param name="Sequence">The craft sequence a grid edge's recipe has; null for none.</param>
internal sealed record WalkEdge(
  string Kind,
  string Name,
  CraftWalkClass Class,
  IReadOnlyList<WalkNeed> Needs,
  string Output,
  bool OnTrust,
  GridRecipe? Grid = null,
  CraftSequence? Sequence = null
);

internal static class CraftWalkEdges
{
  private static readonly char[] Wild = ['*', '@', '{', '('];

  /// <summary>Where <paramref name="recipe"/> is crafted: the hand grid when it fits 3 x 3 and has no
  /// craft sequence and no diagram, else a grid station.</summary>
  internal static CraftWalkClass ClassOf(
    GridRecipe recipe,
    bool sequenced = false
  ) =>
    sequenced || recipe.Width > HandGrid.Size || recipe.Height > HandGrid.Size
      ? CraftWalkClass.GridStation
      : CraftWalkClass.HandGrid;

  /// <summary>The walk's edges for every recipe, stage, job, route stop and declared product of
  /// <paramref name="domain"/> that the bill's readers offer: the edges <see cref="Bill"/> expands, so
  /// a bill the engine can read is one the walk has proved can fire. A structure that has no
  /// construction stages is reached by its own recipe, a laid block by its recipe or declaration, and a
  /// product declared with no block and no inputs by none; none of them has an edge here.</summary>
  internal static List<WalkEdge> Read(
    TestWorld world,
    string domain,
    IReadOnlyList<CollectibleObject> all
  )
  {
    BillSources.RegisterCore();
    BillSources.Register("exlib:machining", new MachiningBillSource());
    var cache = new Dictionary<string, WalkNeed>(StringComparer.Ordinal);
    List<BillEdge> read =
    [
      .. Bill.Edges(world.World)
        .Where(e => new AssetLocation(e.Output).Domain == domain),
    ];
    HashSet<string> built =
    [
      .. read.Where(e => e.Source == "construction").Select(e => e.Output),
    ];
    var edges = new List<WalkEdge>();
    foreach (BillEdge edge in read)
      if (Walk(edge, all, cache, built) is { } walk)
        edges.Add(walk);
    return edges;
  }

  private static WalkEdge? Walk(
    BillEdge edge,
    IReadOnlyList<CollectibleObject> all,
    Dictionary<string, WalkNeed> cache,
    HashSet<string> built
  )
  {
    string output =
      built.Contains(edge.Output) && edge.Source != "construction"
        ? CoreOf(edge.Output)
        : edge.Output;
    switch (edge.Source)
    {
      case "structure":
      case Masonry.Laying:
        return null;
      case "machine product" when edge.Inputs.Count == 0:
        return null;
      case "construction":
        return new WalkEdge(
          "construction",
          edge.Output,
          CraftWalkClass.Followed,
          Distinct([
            new WalkNeed(CoreOf(edge.Output), [CoreOf(edge.Output)]),
            .. edge
              .Inputs.Where(i => i.Ingredient is ExConstructionIngredient)
              .Select(i => Pattern(all, i.Code, cache)),
          ]),
          edge.Output,
          false
        );
      case "grid":
        GridRecipe grid = edge.Grid!;
        string? diagram = RecipeDiagram.Of(grid);
        return new WalkEdge(
          "grid",
          grid.Name?.ToString() ?? edge.Output,
          ClassOf(grid, edge.Sequence != null || diagram != null),
          Distinct(
            edge.Inputs.Where(i =>
                i.Ingredient != null
                || i.Use == BillUse.Consumed
                || i.Code == diagram
              )
              .Select(i =>
                i.Ingredient is { } ingredient
                  ? Need(ingredient, all, cache)
                  : Pattern(all, i.Code, cache)
              )
          ),
          output,
          edge.Inputs.Any(i => i.Ingredient?.Attributes is { Exists: true }),
          grid,
          edge.Sequence
        );
      case "job":
        return new WalkEdge(
          "job",
          edge.Job ?? edge.Output,
          CraftWalkClass.GridStation,
          Distinct(
            edge.Inputs.Where(i => i.Use == BillUse.Consumed)
              .Select(i =>
                i.Ingredient is { } ingredient
                  ? Need(ingredient, all, cache)
                  : Pattern(all, i.Code, cache)
              )
          ),
          output,
          false,
          Sequence: edge.Sequence
        );
      case "smithing":
      case "clay forming":
        return new WalkEdge(
          edge.Source,
          edge.Output,
          CraftWalkClass.Followed,
          Distinct(
            edge.Inputs.Select(i =>
              i.Ingredient is { } ingredient
                ? Need(ingredient, all, cache)
                : Pattern(all, i.Code, cache)
            )
          ),
          output,
          edge.Inputs.Any(i => i.Ingredient?.Attributes is { Exists: true })
        );
      default:
        return new WalkEdge(
          edge.Source,
          edge.Source == "machine product"
            ? edge.Station
            : $"{edge.Source} on {edge.Inputs[0].Code}",
          CraftWalkClass.Followed,
          Distinct(edge.Inputs.Select(i => Pattern(all, i.Code, cache))),
          edge.Output,
          false
        );
    }
  }

  private static WalkNeed[] Distinct(IEnumerable<WalkNeed> needs) =>
    [
      .. needs.DistinctBy(n =>
        n.Label + "|" + string.Join(",", n.Codes.Take(3))
      ),
    ];

  private static string CoreOf(string structure) => "core:" + structure;

  private static readonly Regex Placeholder = new(@"\{[^}]*\}");

  // The loaded codes a pattern matches; a `{state}` placeholder matches any state.
  private static WalkNeed Pattern(
    IReadOnlyList<CollectibleObject> all,
    string pattern,
    Dictionary<string, WalkNeed> cache
  )
  {
    string key = "pattern|" + pattern;
    if (cache.TryGetValue(key, out WalkNeed? known))
      return known;
    var wanted = new AssetLocation(Placeholder.Replace(pattern, "*"));
    return cache[key] = new WalkNeed(
      pattern,
      [
        .. all.Where(c => WildcardUtil.Match(wanted, c.Code))
          .Select(c => c.Code.ToString()),
      ]
    );
  }

  internal static WalkNeed Need(
    CraftingRecipeIngredient ingredient,
    IReadOnlyList<CollectibleObject> all,
    Dictionary<string, WalkNeed> cache
  )
  {
    string label =
      (
        ingredient.MatchingType == EnumRecipeMatchType.Exact
          ? ingredient.ResolvedItemStack?.Collectible.Code ?? ingredient.Code
          : ingredient.Code
      )?.ToString() ?? "?";
    string key =
      $"{ingredient.Type}|{ingredient.MatchingType}|{label}|{string.Join(",", ingredient.AllowedVariants ?? [])}|{string.Join(",", ingredient.SkipVariants ?? [])}|{ingredient.Tags}";
    if (cache.TryGetValue(key, out WalkNeed? known))
      return known;
    string[] codes;
    if (ingredient.MatchingType == EnumRecipeMatchType.Exact)
      codes = ingredient.ResolvedItemStack is { } stack
        ? [stack.Collectible.Code.ToString()]
        : [];
    else
    {
      string path = ingredient.Code?.Path ?? "*";
      int wild = path.IndexOfAny(Wild);
      string prefix = wild < 0 ? path : path[..wild];
      codes =
      [
        .. all.Where(c =>
            c.ItemClass == ingredient.Type
            && c.Code.Path.StartsWith(prefix, StringComparison.Ordinal)
            && ingredient.SatisfiesAsIngredient(new ItemStack(c), false)
          )
          .Select(c => c.Code.ToString()),
      ];
    }
    return cache[key] = new WalkNeed(label, codes);
  }
}
#endif
