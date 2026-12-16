#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Machines;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Bills;

/// <summary>The grid, smithing and clay forming recipes as edges. A grid recipe is a bench craft
/// when it is keyed by a diagram or has a craft sequence, else a hand craft; both are listed under
/// Bench.</summary>
internal sealed class GridBillSource : IBillSource
{
  private const string GameDomain = "game";
  internal const string HandStation = "hand";
  internal const string AnvilStation = "anvil";
  internal const string ClayStation = "clay forming";
  private const string Hammer = "game:hammer-*";
  private const double DefaultIngotVoxels = 42;

  public IEnumerable<BillEdge> Edges(IWorldAccessor world)
  {
    foreach (GridRecipe recipe in world.GridRecipes)
      if (Grid(recipe) is { } edge)
        yield return edge;
    RecipeRegistrySystem? recipes = Recipes(world);
    foreach (SmithingRecipe recipe in recipes?.SmithingRecipes ?? [])
      if (Smithing(recipe) is { } edge)
        yield return edge;
    foreach (ClayFormingRecipe recipe in recipes?.ClayFormingRecipes ?? [])
      if (Forming(recipe) is { } edge)
        yield return edge;
  }

  private static RecipeRegistrySystem? Recipes(IWorldAccessor world) =>
    world.Api.ModLoader?.GetModSystem<RecipeRegistrySystem>();

  /// <summary>The edges of the smithing recipes that make a code, a <c>game:</c> one too.</summary>
  internal static IEnumerable<BillEdge> Forgings(
    IWorldAccessor world,
    string code
  ) =>
    (Recipes(world)?.SmithingRecipes ?? [])
      .Where(r => Made(r.Output)?.Code.ToString() == code)
      .Select(r => Smithing(r, true)!);

  /// <summary>The code an ingredient asks for: the resolved code of an exact ingredient, else the
  /// pattern as the recipe writes it; null for an ingredient naming none.</summary>
  internal static string? CodeOf(CraftingRecipeIngredient ingredient) =>
    (
      ingredient.MatchingType == EnumRecipeMatchType.Exact
        ? ingredient.ResolvedItemStack?.Collectible.Code ?? ingredient.Code
        : ingredient.Code
    )?.ToString();

  /// <summary>The edge of a grid recipe; null when it has no output or makes a <c>game:</c> code.</summary>
  internal static BillEdge? Grid(GridRecipe recipe)
  {
    if (
      recipe.Output?.ResolvedItemStack is not { } made
      || made.Collectible.Code.Domain == GameDomain
    )
      return null;
    CraftSequence? sequence = CraftSequenceRegistry.Shared.Sequence(
      recipe.Name?.ToString()
    );
    var inputs = Inputs(recipe.ResolvedIngredients ?? []);
    if (RecipeDiagram.Of(recipe) is { } diagram)
      inputs.Add(
        new BillInput(
          diagram,
          1,
          RecipeDiagram.Consumes(recipe) ? BillUse.Consumed : BillUse.Kept
        )
      );
    if (CraftBills.Liquid(recipe) is { } liquid)
      inputs.Add(new BillInput(liquid.Content.ToString(), liquid.Litres));
    foreach (CraftStep step in sequence?.Steps ?? [])
    foreach (string? tool in new[] { step.Tool, step.Offhand })
      if (!string.IsNullOrEmpty(tool))
        inputs.Add(new BillInput(tool, 1, BillUse.Kept));
    return new BillEdge(
      made.Collectible.Code.ToString(),
      made.StackSize,
      BillDepartment.Bench,
      Distinct(inputs),
      [
        .. (sequence?.Byproducts ?? []).Select(b => new BillInput(
          new AssetLocation(b.Code).ToString(),
          b.Quantity
        )),
      ],
      sequence == null ? HandStation : MachineOf(recipe),
      "grid",
      Grid: recipe,
      Sequence: sequence
    );
  }

  /// <summary>What a grid edge that keeps a diagram shares with one that differs from it in the diagram alone:
  /// the output and its count, the station, what is spent and what else is kept. Null for any other edge.</summary>
  internal static string? DiagramTwin(BillEdge edge) =>
    edge.Grid is { } recipe
    && RecipeDiagram.Of(recipe) is { } diagram
    && !RecipeDiagram.Consumes(recipe)
      ? $"{edge.Output}|{edge.Yield}|{edge.Station}|"
        + string.Join(
          ",",
          edge
            .Inputs.Where(i => i.Use != BillUse.Kept || i.Code != diagram)
            .Select(i => $"{i.Use} {i.Quantity} {i.Code}")
            .Order(StringComparer.Ordinal)
        )
      : null;

  private static string MachineOf(GridRecipe recipe) =>
    CraftSequenceRegistry.Shared.Machines.FirstOrDefault(m =>
      CraftSequenceRegistry.Shared.Sequence(m, recipe.Name?.ToString()) != null
    ) ?? HandStation;

  /// <summary>The inputs of a recipe's ingredients: one for each code, quantities summed over the
  /// grid's cells; a tool, or an ingredient handed back as itself, is kept.</summary>
  internal static List<BillInput> Inputs(
    IEnumerable<CraftingRecipeIngredient?> ingredients
  )
  {
    var inputs = new List<BillInput>();
    foreach (
      CraftingRecipeIngredient ingredient in ingredients.OfType<CraftingRecipeIngredient>()
    )
    {
      if (CodeOf(ingredient) is not { } code)
        continue;
      inputs.Add(
        new BillInput(
          code,
          ingredient.Quantity,
          RecipeDiagram.IsKept(ingredient) ? BillUse.Kept : BillUse.Consumed,
          ingredient
        )
      );
    }
    return inputs;
  }

  private static List<BillInput> Distinct(List<BillInput> inputs) =>
    [
      .. inputs
        .GroupBy(i => (i.Code, i.Use))
        .Select(g => g.First() with { Quantity = g.Sum(i => i.Quantity) }),
    ];

  /// <summary>The edge of a smithing recipe: the ingots of its ingredient are
  /// <c>ceil(voxels / VoxelCountForHandbook)</c>, as the game's handbook reckons them. Null when
  /// the recipe has no output, or makes a <c>game:</c> code and <paramref name="game"/> is false.</summary>
  internal static BillEdge? Smithing(SmithingRecipe recipe, bool game = false)
  {
    if ((game ? Made(recipe.Output) : OutputOf(recipe.Output)) is not { } made)
      return null;
    int voxels = recipe.Voxels.Cast<bool>().Count(v => v);
    var inputs = new List<BillInput>();
    foreach (CraftingRecipeIngredient ingredient in recipe.Ingredients ?? [])
    {
      if (CodeOf(ingredient) is not { } code)
        continue;
      ItemStack? stack = ingredient.ResolvedItemStack;
      double per =
        stack
          ?.Collectible.GetCollectibleInterface<IAnvilWorkable>()
          ?.VoxelCountForHandbook(stack)
        ?? DefaultIngotVoxels;
      inputs.Add(
        new BillInput(
          code,
          Math.Ceiling(voxels / Math.Max(1, per)),
          BillUse.Consumed,
          ingredient
        )
      );
    }
    inputs.Add(new BillInput(Hammer, 1, BillUse.Kept));
    return new BillEdge(
      made.Code.ToString(),
      made.Count,
      BillDepartment.Smithy,
      Distinct(inputs),
      [],
      AnvilStation,
      "smithing"
    );
  }

  /// <summary>The edge of a clay forming recipe, listed under Bench. Null when the recipe has no
  /// output or makes a <c>game:</c> code.</summary>
  internal static BillEdge? Forming(ClayFormingRecipe recipe)
  {
    if (OutputOf(recipe.Output) is not { } made)
      return null;
    return new BillEdge(
      made.Code.ToString(),
      made.Count,
      BillDepartment.Bench,
      Distinct(Inputs(recipe.Ingredients ?? [])),
      [],
      ClayStation,
      "clay forming"
    );
  }

  private static (AssetLocation Code, int Count)? OutputOf(
    JsonItemStack? stack
  ) => Made(stack) is { Code.Domain: not GameDomain } made ? made : null;

  private static (AssetLocation Code, int Count)? Made(JsonItemStack? stack)
  {
    AssetLocation? code =
      stack?.ResolvedItemStack?.Collectible.Code ?? stack?.Code;
    return code == null
      ? null
      : (
        code,
        Math.Max(1, stack!.ResolvedItemStack?.StackSize ?? stack.Quantity)
      );
  }
}
#endif
