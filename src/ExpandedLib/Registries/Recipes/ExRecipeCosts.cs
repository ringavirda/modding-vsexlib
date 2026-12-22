using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Registries;

/// <summary>Rewrites the ingredient quantities, returned stack counts and grid output count of grid crafting recipes and
/// right-click-construction blocks to a named cost profile from a catalogue.</summary>
public static class ExRecipeCosts {
  /// <summary>The profile whose numbers mirror the recipes as authored.</summary>
  public const string ProfileNormal = "normal";

  private const string RccBehaviorName = "ExRightClickConstructable";

  /// <summary>Fills the <see cref="ProfileNormal"/> profile of every catalogue entry that lacks it,
  /// from the live recipe's current quantities. A normal profile already there gains each
  /// ingredient, returned stack and stage requirement it lacks and the live recipe has.</summary>
  public static bool EnsureNormalExtracted(
    ICoreAPI api,
    IDictionary<string, RecipeCostEntry> catalogue
  ) {
    bool changed = false;
    foreach (var entry in catalogue.Values) {
      if (string.IsNullOrEmpty(entry.Match))
        continue;

      if (
        entry.Profiles.TryGetValue(ProfileNormal, out var existing)
        && existing.HasContent
      ) {
        changed |= FillMissing(
          existing,
          IsRcc(entry)
            ? ReadRcc(api, new AssetLocation(entry.Match))
            : ReadGrid(api, new AssetLocation(entry.Match))
        );
        continue;
      }

      var normal = IsRcc(entry)
        ? ReadRcc(api, new AssetLocation(entry.Match))
        : ReadGrid(api, new AssetLocation(entry.Match));
      if (normal.HasContent) {
        entry.Profiles[ProfileNormal] = normal;
        changed = true;
      }
    }
    return changed;
  }

  /// <summary>Fills <paramref name="profile"/> for entries lacking costs by scaling their
  /// <see cref="ProfileNormal"/> quantities by <paramref name="factor"/>, rounded half up and floored at 1.</summary>
  /// <remarks>A grid ingredient quantity or stage requirement whose code, or name, <paramref name="scales"/> rejects
  /// is copied at its normal count; null scales every one. Returned stack counts are always scaled. A count already in
  /// the profile is kept; each one normal has and the profile lacks is added.</remarks>
  public static bool EnsureScaledLevel(
    IDictionary<string, RecipeCostEntry> catalogue,
    string profile,
    double factor,
    System.Func<string, bool>? scales = null
  ) {
    scales ??= _ => true;
    bool changed = false;
    foreach (var entry in catalogue.Values) {
      if (!entry.Profiles.TryGetValue(ProfileNormal, out var normal))
        continue;

      entry.Profiles.TryGetValue(profile, out var target);
      bool filled = target == null;
      target ??= new RecipeProfileCost(); // keep any pinned Quantity already here
      filled |= FillMissing(
        target,
        new RecipeProfileCost {
          Ingredients = normal.Ingredients?.ToDictionary(
            kv => kv.Key,
            kv => scales(kv.Key) ? Scale(kv.Value, factor) : kv.Value
          ),
          ReturnedStacks = normal.ReturnedStacks?.ToDictionary(
            kv => kv.Key,
            kv => Scale(kv.Value, factor)
          ),
          Stages = normal.Stages?.ToDictionary(
            s => s.Key,
            s =>
              s.Value.ToDictionary(
                kv => kv.Key,
                kv => scales(kv.Key) ? Scale(kv.Value, factor) : kv.Value
              )
          ),
        }
      );
      if (!filled)
        continue;

      entry.Profiles[profile] = target;
      changed = true;
    }
    return changed;
  }

  private static bool FillMissing(
    RecipeProfileCost target,
    RecipeProfileCost source
  ) {
    bool changed = false;
    if (source.Ingredients is { Count: > 0 })
      changed |= AddMissing(
        target.Ingredients ??= new(),
        source.Ingredients
      );
    if (source.ReturnedStacks is { Count: > 0 })
      changed |= AddMissing(
        target.ReturnedStacks ??= new(),
        source.ReturnedStacks
      );
    if (source.Stages is { Count: > 0 }) {
      target.Stages ??= new();
      foreach (var (stage, counts) in source.Stages) {
        if (!target.Stages.TryGetValue(stage, out var kept))
          target.Stages[stage] = kept = new();
        changed |= AddMissing(kept, counts);
      }
    }
    return changed;
  }

  private static bool AddMissing(
    Dictionary<string, int> target,
    Dictionary<string, int> source
  ) {
    bool changed = false;
    foreach (var (code, count) in source)
      changed |= target.TryAdd(code, count);
    return changed;
  }

  /// <summary>Repairs an edited catalogue against the code <paramref name="defaults"/>: restores
  /// deleted entries and removed pins, and clamps every quantity to at least 1.</summary>
  public static bool Reconcile(
    IDictionary<string, RecipeCostEntry> live,
    IReadOnlyDictionary<string, RecipeCostEntry> defaults
  ) {
    bool changed = false;

    foreach (var (key, def) in defaults) {
      if (!live.TryGetValue(key, out var cur) || cur == null) {
        live[key] = def; // fresh defaults instance, safe to adopt wholesale
        changed = true;
        continue;
      }

      if (cur.Type != def.Type) {
        cur.Type = def.Type;
        changed = true;
      }
      if (cur.Match != def.Match) {
        cur.Match = def.Match;
        changed = true;
      }
      cur.Profiles ??= new();

      foreach (var (name, defProfile) in def.Profiles) {
        if (!defProfile.HasContent)
          continue;

        if (
          !cur.Profiles.TryGetValue(name, out var curProfile)
          || curProfile == null
        ) {
          // A pinned default profile was removed in full.
          cur.Profiles[name] = defProfile;
          changed = true;
        } else {
          if (defProfile.Quantity.HasValue && !curProfile.Quantity.HasValue) {
            // Only the pinned output quantity was removed.
            curProfile.Quantity = defProfile.Quantity;
            changed = true;
          }
          if (
            defProfile.ReturnedStacks is { Count: > 0 }
            && curProfile.ReturnedStacks is not { Count: > 0 }
          ) {
            // Only the pinned returned stacks were removed.
            curProfile.ReturnedStacks = new(defProfile.ReturnedStacks);
            changed = true;
          }
        }
      }
    }

    foreach (var entry in live.Values) {
      if (entry?.Profiles == null)
        continue;
      foreach (var profile in entry.Profiles.Values)
        changed |= ClampProfile(profile);
    }

    return changed;
  }

  private static bool ClampProfile(RecipeProfileCost profile) {
    bool changed = false;
    if (profile.Ingredients != null)
      foreach (var k in profile.Ingredients.Keys.ToList())
        if (profile.Ingredients[k] < 1) {
          profile.Ingredients[k] = 1;
          changed = true;
        }
    if (profile.ReturnedStacks != null)
      foreach (var k in profile.ReturnedStacks.Keys.ToList())
        if (profile.ReturnedStacks[k] < 1) {
          profile.ReturnedStacks[k] = 1;
          changed = true;
        }
    if (profile.Stages != null)
      foreach (var stage in profile.Stages.Values)
        foreach (var k in stage.Keys.ToList())
          if (stage[k] < 1) {
            stage[k] = 1;
            changed = true;
          }
    if (profile.Quantity is < 1) {
      profile.Quantity = 1;
      changed = true;
    }
    return changed;
  }

  /// <summary>Applies the named cost <paramref name="profile"/> to every recipe in the catalogue,
  /// skipping entries with a missing or empty profile.</summary>
  public static void Apply(
    ICoreAPI api,
    IDictionary<string, RecipeCostEntry> catalogue,
    string profile
  ) {
    foreach (var entry in catalogue.Values) {
      if (
        string.IsNullOrEmpty(entry.Match)
        || !entry.Profiles.TryGetValue(profile, out var costs)
        || costs == null
      )
        continue;

      var code = new AssetLocation(entry.Match);
      if (IsRcc(entry))
        ApplyRcc(api, code, costs.Stages);
      else
        ApplyGrid(
          api,
          code,
          costs.Ingredients,
          costs.Quantity,
          costs.ReturnedStacks
        );
    }
  }

  private static int Scale(int value, double factor) =>
    Math.Max(1, (int)Math.Round(value * factor, MidpointRounding.AwayFromZero));

  private static bool IsRcc(RecipeCostEntry entry) =>
    string.Equals(entry.Type, "rcc", StringComparison.OrdinalIgnoreCase);

  #region Grid recipes

  private static IEnumerable<GridRecipe> GridRecipesFor(
    ICoreAPI api,
    AssetLocation outputWildcard
  ) =>
    api.World.GridRecipes.Where(r =>
      r.Output?.Code is { } c && WildcardUtil.Match(outputWildcard, c)
    );

  private static RecipeProfileCost ReadGrid(ICoreAPI api, AssetLocation output) {
    var map = new Dictionary<string, int>();
    var returned = new Dictionary<string, int>();

    foreach (var recipe in GridRecipesFor(api, output)) {
      if (recipe.Ingredients != null)
        foreach (var ing in recipe.Ingredients.Values)
          ReadIngredient(ing, map, returned);

      if (recipe.ResolvedIngredients != null)
        foreach (var ing in recipe.ResolvedIngredients)
          ReadIngredient(ing, map, returned);
    }

    return new RecipeProfileCost {
      Ingredients = map,
      ReturnedStacks = returned.Count > 0 ? returned : null,
    };
  }

  private static void ReadIngredient(
    CraftingRecipeIngredient? ing,
    Dictionary<string, int> quantities,
    Dictionary<string, int> returned
  ) {
    if (ing?.Code == null || ing.IsTool)
      return;
    string code = ing.Code.ToString();
    quantities[code] = ing.Quantity;
    if (ing.ReturnedStack != null)
      returned[code] = ing.ReturnedStack.Quantity;
  }

  private static void ApplyGrid(
    ICoreAPI api,
    AssetLocation output,
    IReadOnlyDictionary<string, int>? ingredients,
    int? quantity,
    IReadOnlyDictionary<string, int>? returnedStacks
  ) {
    bool hasIngredients = ingredients is { Count: > 0 };
    bool hasReturned = returnedStacks is { Count: > 0 };
    if (!hasIngredients && !hasReturned && quantity is not > 0)
      return;

    foreach (var recipe in GridRecipesFor(api, output)) {
      if (hasIngredients) {
        SetGridIngredients(recipe.ResolvedIngredients, ingredients!);
        if (recipe.Ingredients != null)
          SetGridIngredients(recipe.Ingredients.Values, ingredients!);
      }
      if (hasReturned) {
        SetGridReturnedStacks(recipe.ResolvedIngredients, returnedStacks!);
        if (recipe.Ingredients != null)
          SetGridReturnedStacks(recipe.Ingredients.Values, returnedStacks!);
      }
      if (quantity is > 0)
        SetGridOutput(recipe, quantity.Value);
    }
  }

  /// <summary>Sets a grid recipe's crafted output count: both <c>Quantity</c> and the resolved
  /// stack's <c>StackSize</c>.</summary>
  private static void SetGridOutput(GridRecipe recipe, int qty) {
    if (recipe.Output == null)
      return;
    recipe.Output.Quantity = qty;
    if (recipe.Output.ResolvedItemStack != null)
      recipe.Output.ResolvedItemStack.StackSize = qty;
  }

  private static void SetGridIngredients(
    IEnumerable<CraftingRecipeIngredient?>? ingredients,
    IReadOnlyDictionary<string, int> costs
  ) {
    if (ingredients == null)
      return;

    foreach (var ing in ingredients) {
      if (
        ing?.Code != null
        && costs.TryGetValue(ing.Code.ToString(), out int q)
      ) {
        ing.Quantity = q;
        ing.ResolvedItemStack?.StackSize = q;
      }
    }
  }

  /// <summary>Sets each ingredient's returned stack count: both <c>Quantity</c> and the resolved
  /// stack's <c>StackSize</c>. Ingredients without a returned stack are left alone.</summary>
  private static void SetGridReturnedStacks(
    IEnumerable<CraftingRecipeIngredient?>? ingredients,
    IReadOnlyDictionary<string, int> returnedStacks
  ) {
    if (ingredients == null)
      return;

    foreach (var ing in ingredients) {
      if (
        ing?.ReturnedStack is { } returned
        && ing.Code != null
        && returnedStacks.TryGetValue(ing.Code.ToString(), out int q)
      ) {
        returned.Quantity = q;
        returned.ResolvedItemstack?.StackSize = q;
      }
    }
  }

  #endregion

  #region RCC blocks

  private static IEnumerable<Block> RccBlocksFor(
    ICoreAPI api,
    AssetLocation blockWildcard
  ) =>
    api.World.Blocks.Where(b =>
      b?.Code is { } c
      && WildcardUtil.Match(blockWildcard, c)
      && RccStages(b) != null
    );

  private static JArray? RccStages(Block block) =>
    block
      .BlockEntityBehaviors?.FirstOrDefault(b => b.Name == RccBehaviorName)
      ?.properties?.Token?["stages"] as JArray;

  private static RecipeProfileCost ReadRcc(
    ICoreAPI api,
    AssetLocation blockCode
  ) {
    var stages = new Dictionary<string, Dictionary<string, int>>();
    foreach (var block in RccBlocksFor(api, blockCode)) {
      var jstages = RccStages(block)!;
      for (int i = 0; i < jstages.Count; i++) {
        if (jstages[i]["requireStacks"] is not JArray reqs)
          continue;
        foreach (var req in reqs) {
          string? name =
            req["name"]?.Value<string>() ?? req["code"]?.Value<string>();
          var qty = req["quantity"];
          if (name == null || qty == null)
            continue;
          if (!stages.TryGetValue(i.ToString(), out var map))
            stages[i.ToString()] = map = new();
          map.TryAdd(name, qty.Value<int>());
        }
      }
    }
    return new RecipeProfileCost { Stages = stages };
  }

  private static void ApplyRcc(
    ICoreAPI api,
    AssetLocation blockCode,
    IReadOnlyDictionary<string, Dictionary<string, int>>? stages
  ) {
    if (stages is not { Count: > 0 })
      return;

    foreach (var block in RccBlocksFor(api, blockCode)) {
      var jstages = RccStages(block)!;
      foreach (var (stageKey, names) in stages) {
        if (
          !int.TryParse(stageKey, out int i)
          || i < 0
          || i >= jstages.Count
          || jstages[i]["requireStacks"] is not JArray reqs
        )
          continue;

        foreach (var req in reqs) {
          string? name =
            req["name"]?.Value<string>() ?? req["code"]?.Value<string>();
          if (
            name != null
            && req["quantity"] is { } qty
            && names.TryGetValue(name, out int q)
          )
            Set(qty, q);
        }
      }
    }
  }

  private static void Set(JToken quantityToken, int value) =>
    ((JValue)quantityToken).Value = (long)value;

  #endregion
}
