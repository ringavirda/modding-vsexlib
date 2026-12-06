#if GAME_GE_1_22
using System;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Machines;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Scenarios;

/// <summary>The stacks a setup's craft steps lay and hold.</summary>
internal static class SetupTools
{
  /// <summary>Fills a vessel laid for a bill that pays a liquid with the litres the bill asks for; any
  /// other stack is returned as it is.</summary>
  /// <param name="world">The world that resolves the liquid item.</param>
  /// <param name="order">The order whose bill is laid.</param>
  /// <param name="laid">The stack laid for one of the order's inputs.</param>
  /// <returns><paramref name="laid"/>.</returns>
  /// <exception cref="InvalidOperationException">The vessel refuses the liquid or takes less than
  /// the litres.</exception>
  public static ItemStack Filled(
    IWorldAccessor world,
    CraftOrder order,
    ItemStack laid
  )
  {
    if (
      CraftBills.Vessel(order, laid)
      && CraftBills.Liquid(order.Grid) is { } bill
    )
      if (
        HeldContent.Fill(world, laid, bill.Content.ToString(), bill.Litres) is
        { } refusal
      )
        throw new InvalidOperationException(refusal);
    return laid;
  }

  /// <summary>The one-item stack a sequence step's hand holds for the tool pattern
  /// <paramref name="pattern"/>: an item the pack holds that matches it, or, with no pack, the
  /// first loaded item that does.</summary>
  /// <param name="world">The world whose registered items are searched.</param>
  /// <param name="pattern">A code with <c>*</c> wildcards, as a sequence step's <c>tool</c>.</param>
  /// <param name="pack">The case's pack, or null for none.</param>
  /// <param name="drawn">The pack key the stack stands for, which the caller draws; null with no
  /// pack.</param>
  /// <returns>A stack of one at full durability.</returns>
  /// <exception cref="InvalidOperationException">The pack holds nothing that matches, or, with no
  /// pack, nothing loaded does.</exception>
  public static ItemStack Held(
    IWorldAccessor world,
    string pattern,
    SetupPack? pack,
    out string? drawn
  )
  {
    drawn = null;
    if (pack == null)
      return new ItemStack(
        world.Items.FirstOrDefault(i =>
          i?.Code != null && WildcardUtil.Match(pattern, i.Code.ToString())
        )
          ?? throw new InvalidOperationException(
            $"no loaded item matches {pattern}."
          ),
        1
      );
    drawn =
      pack.HeldKeys.FirstOrDefault(k => WildcardUtil.Match(pattern, k))
      ?? throw new InvalidOperationException($"the pack holds no {pattern}.");
    var code = new AssetLocation(drawn);
    return new ItemStack(
      (CollectibleObject?)world.GetItem(code)
        ?? world.GetBlock(code)
        ?? throw new InvalidOperationException(
          $"the pack holds {drawn}, which the load did not register."
        ),
      1
    );
  }

  /// <summary>The one-item stack a construction stage's off hand holds: the stack its
  /// <see cref="ExConstructionStage.OffHandTool"/> names, or any hammer when the stage has none and
  /// <paramref name="mainHand"/> is a chisel.</summary>
  /// <param name="world">The world whose registered items are searched.</param>
  /// <param name="stage">The stage being paid.</param>
  /// <param name="mainHand">The stack the main hand holds, or null for an empty hand.</param>
  /// <param name="pack">The case's pack, or null for none.</param>
  /// <param name="drawn">The pack key the stack stands for, which the caller draws; null with no pack
  /// or no stack.</param>
  /// <returns>A stack of one at full durability, or null when the stage wants nothing in the off
  /// hand.</returns>
  /// <exception cref="InvalidOperationException">The pack holds, or with no pack the world loads,
  /// nothing that fits.</exception>
  public static ItemStack? OffHand(
    IWorldAccessor world,
    ExConstructionStage stage,
    ItemStack? mainHand,
    SetupPack? pack,
    out string? drawn
  )
  {
    drawn = null;
    if (stage.OffHandTool is { } pattern)
      return Held(world, pattern, pack, out drawn);
    if (mainHand?.Collectible.Tool != EnumTool.Chisel)
      return null;
    if (pack == null)
      return new ItemStack(
        world.Items.FirstOrDefault(i => i?.Tool == EnumTool.Hammer)
          ?? throw new InvalidOperationException("no loaded item is a hammer."),
        1
      );
    drawn =
      pack.HeldKeys.FirstOrDefault(k =>
        world.GetItem(new AssetLocation(k))?.Tool == EnumTool.Hammer
      ) ?? throw new InvalidOperationException("the pack holds no hammer.");
    return new ItemStack(world.GetItem(new AssetLocation(drawn)), 1);
  }
}
#endif
