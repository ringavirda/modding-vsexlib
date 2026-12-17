#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Checks;
using ExpandedLib.Helpers;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Bills;

/// <summary>The laid blocks of a world: the game's blocks a grid recipe makes of items alone, and the
/// blocks a mod declares worked on one of them (<see cref="BillSources.RegisterWorkedBlock"/>), each
/// with what laying it takes.</summary>
internal sealed class Masonry
{
  /// <summary>The <see cref="BillEdge.Source"/> of the edges this reader makes.</summary>
  internal const string Laying = "laying";

  /// <summary>What a cell of a structure is laid with.</summary>
  /// <param name="Code">The block, or the pattern of the blocks, laid in the cell.</param>
  /// <param name="Fitting">The item one of which finishes the laid course; null for none.</param>
  internal sealed record Lay(string Code, string? Fitting);

  private sealed record Recipe(
    string Output,
    int Yield,
    IReadOnlyList<BillInput> Inputs
  )
  {
    public double Each =>
      Inputs.Where(i => i.Use == BillUse.Consumed).Sum(i => i.Quantity) / Yield;
  }

  private sealed record Candidate(
    AssetLocation Code,
    string Laid,
    Recipe? Recipe,
    string? Fitting
  );

  private readonly Dictionary<string, Recipe> _recipes = new(
    StringComparer.Ordinal
  );
  private readonly List<Candidate> _candidates = [];
  private readonly List<BillEdge> _fitted = [];
  private readonly Dictionary<string, Lay?> _lays = new(StringComparer.Ordinal);
  private readonly Dictionary<string, BillEdge> _edges = new(
    StringComparer.Ordinal
  );

  internal Masonry(IWorldAccessor world)
  {
    foreach (GridRecipe recipe in world.GridRecipes)
      if (ItemsOnly(recipe) is { } laid)
      {
        string key = Turned(laid.Output);
        if (
          !_recipes.TryGetValue(key, out Recipe? known)
          || laid.Each < known.Each
        )
          _recipes[key] = laid;
      }
    foreach (Block block in world.Blocks)
      if (
        block?.Code is { } code
        && code.Domain == GlobalConstants.DefaultDomain
        && _recipes.TryGetValue(Turned(code.ToString()), out Recipe? recipe)
      )
        _candidates.Add(new Candidate(code, recipe.Output, recipe, null));
    foreach (ExlibChecks.Declaration declared in ExlibChecks.Produced())
    {
      if (
        declared.At is not { } at
        || declared.From.Length == 0
        || !BillSources.IsWorkedBlock(at)
      )
        continue;
      Recipe? under = _recipes.GetValueOrDefault(Turned(at));
      if (under != null)
        Edge([under]);
      System.Func<AssetLocation, bool> matches = BillText.Matcher(
        Regex.Replace(declared.Code, @"\{[^}]*\}", "*")
      );
      foreach (
        CollectibleObject made in world.Collectibles.Where(c =>
          c?.Code != null && matches(c.Code)
        )
      )
      {
        _candidates.Add(
          new Candidate(made.Code, under?.Output ?? at, under, declared.From[0])
        );
        _fitted.Add(
          new BillEdge(
            made.Code.ToString(),
            1,
            BillDepartment.Erecting,
            [
              new BillInput(under?.Output ?? at, 1),
              .. declared.From.Select(f => new BillInput(f, 1)),
            ],
            [],
            "",
            Laying
          )
        );
      }
    }
  }

  /// <summary>The edges of the blocks asked for with <see cref="Of"/> so far, of every worked block and
  /// of each block worked on one alone.</summary>
  internal IEnumerable<BillEdge> Edges => _fitted.Concat(_edges.Values);

  /// <summary>The cheapest way to lay a cell of <paramref name="selector"/>, by items a block: every
  /// block that passes and is laid by a recipe of the same quantities is in its pattern.</summary>
  /// <returns>Null when no laid block passes.</returns>
  internal Lay? Of(string selector)
  {
    if (_lays.TryGetValue(selector, out Lay? known))
      return known;
    System.Func<AssetLocation, bool> matches = BillText.Matcher(selector);
    List<Candidate> passing =
    [
      .. _candidates
        .Where(c => matches(c.Code))
        .OrderBy(c => c.Recipe?.Each ?? double.MaxValue)
        .ThenBy(c => c.Fitting == null ? 0 : 1),
    ];
    if (passing.Count == 0)
      return _lays[selector] = null;
    Candidate best = passing[0];
    List<Candidate> group =
    [
      .. passing
        .Where(c => c.Fitting == best.Fitting && Alike(c.Recipe, best.Recipe))
        .DistinctBy(c => c.Laid),
    ];
    string code = AnyOf(group.Select(c => c.Laid));
    if (best.Recipe != null)
      Edge([.. group.Select(c => c.Recipe!)]);
    return _lays[selector] = new Lay(code, best.Fitting);
  }

  /// <summary>The one code, or the pattern that passes each of several exact codes and no other.</summary>
  internal static string AnyOf(IEnumerable<string> codes)
  {
    string[] all = [.. codes.Distinct().Order(StringComparer.Ordinal)];
    return all.Length == 1
      ? all[0]
      : "@(" + string.Join("|", all.Select(Regex.Escape)) + ")";
  }

  /// <summary>Whether two lists of inputs differ in nothing but exact <c>game:</c> codes.</summary>
  internal static bool Alike(
    IReadOnlyList<BillInput> a,
    IReadOnlyList<BillInput> b
  ) =>
    a.Count == b.Count
    && a.Zip(b)
      .All(p =>
        p.First.Use == p.Second.Use
        && p.First.Quantity == p.Second.Quantity
        && (
          p.First.Code == p.Second.Code
          || (IsExactVanilla(p.First.Code) && IsExactVanilla(p.Second.Code))
        )
      );

  /// <summary>The inputs of several alike lists as one: each input takes any of the codes the lists
  /// have in its place.</summary>
  internal static IReadOnlyList<BillInput> Merge(
    IReadOnlyList<IReadOnlyList<BillInput>> lists
  ) =>
    [
      .. lists[0]
        .Select(
          (input, i) =>
            lists.All(l => l[i].Code == input.Code)
              ? input
              : new BillInput(
                AnyOf(lists.Select(l => l[i].Code)),
                input.Quantity,
                input.Use
              )
        ),
    ];

  private static bool IsExactVanilla(string code) =>
    code.StartsWith(GlobalConstants.DefaultDomain + ":")
    && code.IndexOfAny(['*', '{', '(']) < 0;

  private static bool Alike(Recipe? a, Recipe? b) =>
    a == null || b == null
      ? a == b
      : a.Yield == b.Yield && Alike(a.Inputs, b.Inputs);

  private void Edge(IReadOnlyList<Recipe> group)
  {
    string code = AnyOf(group.Select(r => r.Output));
    _edges.TryAdd(
      code,
      new BillEdge(
        code,
        group[0].Yield,
        BillDepartment.Bench,
        Merge([.. group.Select(r => r.Inputs)]),
        [],
        GridBillSource.HandStation,
        Laying
      )
    );
  }

  private static Recipe? ItemsOnly(GridRecipe recipe)
  {
    if (
      recipe.Output?.ResolvedItemStack
        is not { Class: EnumItemClass.Block } made
      || made.Collectible.Code.Domain != GlobalConstants.DefaultDomain
      || recipe.ResolvedIngredients is not { } ingredients
      || ingredients.Any(i => i is { Type: not EnumItemClass.Item })
    )
      return null;
    List<BillInput> inputs =
    [
      .. GridBillSource
        .Inputs(ingredients)
        .GroupBy(i => (i.Code, i.Use))
        .Select(g => g.First() with { Quantity = g.Sum(i => i.Quantity) })
        .OrderBy(i => i.Use)
        .ThenByDescending(i => i.Quantity)
        .ThenBy(i => i.Code, StringComparer.Ordinal),
    ];
    return inputs.Count == 0
      ? null
      : new Recipe(
        made.Collectible.Code.ToString(),
        Math.Max(1, made.StackSize),
        inputs
      );
  }

  // A recipe makes one of a block's orientations; placing turns it.
  private static string Turned(string code) =>
    string.Join(
      "-",
      code.Split('-')
        .Select(s => ExOrientation.FacingFromSide(s) == null ? s : "*")
    );
}
#endif
