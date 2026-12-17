using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Blocks;

/// <summary>The one-material rule of a construction stage: every ingredient that stores a wildcard
/// key is paid in one variant of it, an any-of ingredient in one code.</summary>
internal static class ConstructionPayment {
  /// <summary>The slots of <paramref name="hotbar"/> in the order a payment takes from them: the held slot
  /// first, then the others as they lie.</summary>
  /// <param name="hotbar">The slots a stage is paid from.</param>
  /// <param name="held">The main-hand slot; one outside <paramref name="hotbar"/>, or null, changes nothing.</param>
  internal static IEnumerable<ItemSlot> PayingOrder(
    IEnumerable<ItemSlot> hotbar,
    ItemSlot? held
  ) => hotbar.OrderBy(slot => slot == held ? 0 : 1);

  /// <summary>The first stored key <paramref name="hotbar"/> would be paid in two variants, walking
  /// the non-empty slots in order and allocating each slot to the ingredients in turn from what it
  /// has left, as the construction's payment does.</summary>
  /// <param name="ingredients">The stage's ingredients, placeholders filled and their matching
  /// type resolved, each with the variant group it reads and the key it stores the variant under,
  /// or null for both when it stores none. An any-of ingredient has a null group and is paid in
  /// the collectible code itself.</param>
  /// <param name="hotbar">The slots the stage is paid from, in <see cref="PayingOrder"/>.</param>
  /// <returns>The stored key and its two variants in the order taken, or null when no key is paid in two
  /// variants.</returns>
  internal static (string Key, string First, string Second)? MixedVariant(
    IEnumerable<(
      ExConstructionIngredient Ingredient,
      string? Group,
      string? Key
    )> ingredients,
    IEnumerable<ItemSlot> hotbar
  ) {
    List<ItemSlot> slots = [.. hotbar.Where(s => !s.Empty)];
    var bills = ingredients.ToList();
    int[] left = [.. bills.Select(b => b.Ingredient.Quantity)];
    var taken = new Dictionary<string, string>();
    foreach (ItemSlot slot in slots) {
      int given = 0;
      for (int k = 0; k < bills.Count; k++) {
        (ExConstructionIngredient ingredient, string? group, string? key) =
          bills[k];
        if (left[k] <= 0 || !ingredient.Accepts(slot.Itemstack, false))
          continue;
        int num = System.Math.Min(left[k], slot.Itemstack.StackSize - given);
        if (num <= 0)
          continue;
        given += num;
        left[k] -= num;
        if (key == null || (group == null && !ingredient.IsAnyOf))
          continue;
        string? variant = null;
        if (group == null)
          variant = slot.Itemstack.Collectible.Code.ToString();
        else if (
          !slot.Itemstack.Collectible.Variant.TryGetValue(group, out variant)
          || variant == null
        )
          continue;
        if (!taken.TryGetValue(key, out string? first))
          taken[key] = variant;
        else if (first != variant)
          return (key, first, variant);
      }
    }
    return null;
  }

  /// <summary>Tells the player on <paramref name="api"/>'s client why the stage was refused;
  /// nothing on the server.</summary>
  internal static void Refuse(
    ICoreAPI api,
    object sender,
    (string Key, string First, string Second) mixed
  ) {
    if (api is ICoreClientAPI capi)
      capi.TriggerIngameError(
        sender,
        "onematerial",
        Lang.Get(
          "exlib:ingameerror-construction-onematerial",
          MaterialName(api.World, mixed.First),
          MaterialName(api.World, mixed.Second)
        )
      );
  }

  private static string MaterialName(IWorldAccessor world, string variant) {
    if (variant.Contains(':')) {
      var code = new AssetLocation(variant);
      CollectibleObject? paid =
        (CollectibleObject?)world.GetItem(code) ?? world.GetBlock(code);
      return paid == null ? variant : new ItemStack(paid).GetName();
    }
    string key = "game:material-" + variant;
    return Lang.Get(key);
  }
}
