#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ExpandedLib.Machines;

/// <summary>What the craft step's runners share: which orders make a product, the stack a
/// slot is laid with and the stack a sequence step's hand holds.</summary>
internal static class CraftBills
{
  /// <summary>Whether <paramref name="order"/> makes <paramref name="wanted"/>, by the recipe
  /// named <paramref name="recipe"/> when that is not null.</summary>
  public static bool Makes(
    CraftOrder order,
    AssetLocation wanted,
    string? recipe
  ) =>
    order.Product.Collectible.Code.Equals(wanted)
    && (recipe == null || order.Recipe == recipe);

  /// <summary>What <paramref name="times"/> crafts of <paramref name="order"/> make: its product and
  /// the byproducts of <paramref name="sequence"/>, each code counted once.</summary>
  /// <param name="order">The order crafted.</param>
  /// <param name="sequence">The order's craft sequence, or null for none.</param>
  /// <param name="times">How many crafts; at least 1.</param>
  /// <returns>The count of each collectible code, the product first.</returns>
  public static Dictionary<string, int> Yield(
    CraftOrder order,
    CraftSequence? sequence,
    int times
  )
  {
    var wanted = new Dictionary<string, int>
    {
      [order.Product.Collectible.Code.ToString()] =
        order.Product.StackSize * times,
    };
    foreach (CraftByproduct by in sequence?.Byproducts ?? [])
    {
      string code = new AssetLocation(by.Code).ToString();
      wanted[code] = wanted.GetValueOrDefault(code) + (by.Quantity * times);
    }
    return wanted;
  }

  /// <summary>Whether <paramref name="made"/> holds exactly the codes and counts of
  /// <paramref name="wanted"/>.</summary>
  /// <param name="made">The stacks a craft took out.</param>
  /// <param name="wanted">What <see cref="Yield"/> answered.</param>
  public static bool Yielded(
    IEnumerable<ItemStack> made,
    IReadOnlyDictionary<string, int> wanted
  )
  {
    Dictionary<string, int> got = made.GroupBy(s =>
        s.Collectible.Code.ToString()
      )
      .ToDictionary(g => g.Key, g => g.Sum(s => s.StackSize));
    return got.Count == wanted.Count
      && wanted.All(w => got.GetValueOrDefault(w.Key) == w.Value);
  }

  /// <summary>The liquid a grid recipe's bill takes from its vessel: the recipe's
  /// <c>liquidContainerProps</c> attribute.</summary>
  /// <param name="Content">The liquid item's code.</param>
  /// <param name="Litres">The litres one craft drains; above 0.</param>
  public sealed record LiquidBill(AssetLocation Content, float Litres);

  /// <summary>The liquid <paramref name="recipe"/> takes from a vessel in its bill.</summary>
  /// <param name="recipe">The grid recipe behind an order; null for none.</param>
  /// <returns>The liquid and litres, or null when the recipe carries no <c>liquidContainerProps</c>
  /// naming a <c>requiresContent</c> code.</returns>
  public static LiquidBill? Liquid(GridRecipe? recipe)
  {
    JsonObject? props = recipe?.Attributes?["liquidContainerProps"];
    return
      props?.Exists == true
      && props["requiresContent"]["code"].AsString() is { } code
      ? new LiquidBill(
        new AssetLocation(code),
        props["requiresLitres"].AsFloat()
      )
      : null;
  }

  /// <summary>Whether <paramref name="stack"/> is a liquid container laid under a bill of
  /// <paramref name="order"/> that pays a liquid, so the craft drains it and leaves it in its
  /// slot.</summary>
  public static bool Vessel(CraftOrder order, ItemStack? stack) =>
    stack?.Collectible is BlockLiquidContainerBase
    && Liquid(order.Grid) != null;

  /// <summary>The items of the liquid <paramref name="bill"/> drains over
  /// <paramref name="times"/> crafts, at the liquid's <c>ItemsPerLitre</c>.</summary>
  /// <param name="world">The world that resolves the liquid item.</param>
  /// <param name="bill">The bill from <see cref="Liquid"/>.</param>
  /// <param name="times">The crafts; above 0.</param>
  /// <returns>The items, rounded up; 0 when the liquid is not registered or no container takes
  /// it.</returns>
  public static int Portions(IWorldAccessor world, LiquidBill bill, int times)
  {
    Item? liquid = world.GetItem(bill.Content);
    float? perLitre =
      liquid == null
        ? null
        : BlockLiquidContainerBase
          .GetContainableProps(new ItemStack(liquid))
          ?.ItemsPerLitre;
    return perLitre is { } items
      ? (int)Math.Ceiling(items * bill.Litres * times)
      : 0;
  }

  /// <summary>Whether <paramref name="stack"/> pays <paramref name="input"/> of <paramref name="order"/>:
  /// the ingredient takes it in the quantity asked, and a vessel under a liquid bill holds its liquid
  /// in at least the litres.</summary>
  public static bool Pays(
    CraftOrder order,
    CraftInput input,
    ItemStack stack
  ) =>
    stack.StackSize >= input.Ingredient.Quantity
    && input.Ingredient.SatisfiesAsIngredient(stack)
    && (
      !Vessel(order, stack)
      || stack.Collectible.MatchesForCrafting(
        stack,
        order.Grid,
        input.Ingredient
      )
    );

  /// <summary>Takes the bill's share of <paramref name="input"/> out of <paramref name="slot"/>: the
  /// ingredient's quantity of stack, or, for a vessel under a liquid bill, the litres, the vessel
  /// staying in the slot.</summary>
  public static void Take(CraftOrder order, CraftInput input, ItemSlot slot)
  {
    if (Vessel(order, slot.Itemstack))
      slot.Itemstack.Collectible.OnConsumedByCrafting(
        [slot],
        slot,
        order.Grid,
        input.Ingredient,
        null!,
        input.Ingredient.Quantity
      );
    else
      slot.TakeOut(input.Ingredient.Quantity);
    slot.MarkDirty();
  }

  /// <summary>How long a runner holds <paramref name="step"/> with <paramref name="tool"/> in hand.</summary>
  /// <param name="step">The step held.</param>
  /// <param name="tool">The stack in the active hand; null for bare hands.</param>
  /// <returns>Seconds: the step's own, or its hits as swings of the tool's stroke.</returns>
  public static float Duration(CraftStep step, ItemStack? tool) =>
    step.Duration(
      CraftSequenceRegistry
        .Shared.ToolDefault(tool?.Collectible.Code.ToString())
        ?.Stroke
        ?? CraftToolDefault.DefaultStroke
    );

  /// <summary>What <paramref name="slots"/> hold now, for <see cref="HandedOver"/> to compare against
  /// after a press.</summary>
  /// <param name="slots">The player's slots: the hotbar, the active slot and the backpack.</param>
  /// <returns>Each slot's collectible and stack size; the collectible is null for an empty slot.</returns>
  public static Dictionary<
    ItemSlot,
    (CollectibleObject? Collectible, int Size)
  > Carried(IEnumerable<ItemSlot> slots) =>
    slots
      .Distinct()
      .ToDictionary(s => s, s => (s.Itemstack?.Collectible, s.StackSize));

  /// <summary>Takes out of <paramref name="slots"/> what a station handed the player since
  /// <paramref name="before"/>, so a product that does not wait in an output slot is counted as made.
  /// Each slot's growth leaves the slot; a slot that holds another collectible than before counts whole.</summary>
  /// <param name="before">What <see cref="Carried"/> answered before the press.</param>
  /// <param name="slots">The same slots.</param>
  /// <returns>The stacks handed over, one per grown slot; empty when nothing grew.</returns>
  public static List<ItemStack> HandedOver(
    Dictionary<ItemSlot, (CollectibleObject? Collectible, int Size)> before,
    IEnumerable<ItemSlot> slots
  )
  {
    var got = new List<ItemStack>();
    foreach (ItemSlot slot in slots.Distinct())
    {
      if (slot.Empty)
        continue;
      (CollectibleObject? was, int size) = before.GetValueOrDefault(slot);
      int grew =
        slot.StackSize - (was == slot.Itemstack.Collectible ? size : 0);
      if (grew <= 0)
        continue;
      ItemStack stack = slot.Itemstack.Clone();
      stack.StackSize = grew;
      got.Add(stack);
      slot.Itemstack.StackSize -= grew;
      if (slot.Itemstack.StackSize <= 0)
        slot.Itemstack = null;
    }
    return got;
  }

  /// <summary>The place of <paramref name="input"/> among the inputs of <paramref name="order"/> that share its
  /// name, in slot order.</summary>
  /// <param name="order">The order laid; null when the caller has none, which reads as the first.</param>
  /// <param name="input">An input of the order.</param>
  /// <returns>The index from 0.</returns>
  public static int Ordinal(CraftOrder? order, CraftInput input) =>
    order == null
      ? 0
      : Math.Max(
        0,
        order.Inputs.Where(i => i.Name == input.Name).ToList().IndexOf(input)
      );

  /// <summary>The pick <paramref name="with"/> makes for <paramref name="input"/>: the entry of its name, or
  /// when that is an array the one at <paramref name="ordinal"/>.</summary>
  /// <param name="with">The step's <c>with</c> picks; null for none.</param>
  /// <param name="input">The slot being laid.</param>
  /// <param name="ordinal">The input's place among those of its name, from 0.</param>
  /// <returns>The pick, or null when the input has none.</returns>
  /// <exception cref="InvalidOperationException">The pick is an array with no entry at the ordinal.</exception>
  public static JToken? Pick(JObject? with, CraftInput input, int ordinal) =>
    with?[input.Name] is JArray list
      ? ordinal < list.Count
        ? list[ordinal]
        : throw new InvalidOperationException(
          $"with {input.Name}: lists {list.Count} picks, and the order has an input {input.Name} number {ordinal + 1}."
        )
      : with?[input.Name];

  /// <summary>The stack that fills <paramref name="input"/>: the collectible
  /// <paramref name="with"/> names under the input's name, else the ingredient's own item when it
  /// is exact, else the first loaded collectible the ingredient takes.</summary>
  /// <param name="world">The world whose registered items and blocks are searched.</param>
  /// <param name="input">The slot to fill.</param>
  /// <param name="with">The step's <c>with</c> picks, by input name; null for none. A pick is a code or an
  /// object whose <c>code</c> is one, or an array of those, one for each input of the name; the other keys of
  /// an object are the caller's to apply.</param>
  /// <param name="ordinal">The input's place among the order's inputs of its name, from 0; see
  /// <see cref="Ordinal"/>.</param>
  /// <returns>A stack of the ingredient's quantity.</returns>
  /// <exception cref="InvalidOperationException">A pick names nothing registered or an item the
  /// slot does not take.</exception>
  public static ItemStack Laid(
    IWorldAccessor world,
    CraftInput input,
    JObject? with,
    int ordinal = 0
  )
  {
    CraftingRecipeIngredient ingredient = input.Ingredient;
    ItemStack stack;
    if (
      Pick(with, input, ordinal) is { } pick
      && (
        pick is JValue { Value: string } ? (string?)pick : (string?)pick["code"]
      )
        is { } picked
    )
    {
      var code = new AssetLocation(picked);
      CollectibleObject chosen =
        (CollectibleObject?)world.GetItem(code)
        ?? world.GetBlock(code)
        ?? throw new InvalidOperationException(
          $"with {input.Name}: \"{picked}\" is not registered by the load."
        );
      stack = new ItemStack(chosen, ingredient.Quantity);
      if (!ingredient.SatisfiesAsIngredient(stack))
        throw new InvalidOperationException(
          $"with {input.Name}: {picked} is not an ingredient the slot takes."
        );
      return stack;
    }
    if (ingredient.MatchingType == EnumRecipeMatchType.Exact)
    {
      stack = ingredient.ResolvedItemStack!.Clone();
      stack.StackSize = ingredient.Quantity;
      return stack;
    }
    IEnumerable<CollectibleObject> pool =
      ingredient.Type == EnumItemClass.Item
        ? world.Items.Where(i => i?.Code != null)
        : world.Blocks.Where(b => b?.Code != null && b.Id != 0);
    return pool.Select(c => new ItemStack(c, ingredient.Quantity))
      .First(s => ingredient.SatisfiesAsIngredient(s));
  }
}
#endif
