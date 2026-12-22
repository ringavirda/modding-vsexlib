using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Machines;

/// <summary>
/// One seat a machine takes its tooling in (a cutter, a die, a blade set, a roll set): the inventory slot and what
/// fits it. It is the one answer to whether tooling is fitted, read alike by the machine's logic, its block info and
/// its drawing, so the drawn tooling can never disagree with the tooling the machine works with.
/// </summary>
/// <remarks>
/// A stack that sits in the slot but does not fit (a die for another machine, a tool whose attributes no longer
/// parse after an update) counts as no tooling everywhere: nothing works with it and nothing draws it. It is still
/// in the slot, so a player can take it out; <see cref="Holds"/> answers for that.
/// </remarks>
/// <param name="slot">The inventory slot the tooling sits in.</param>
/// <param name="fits">Whether a stack is tooling this seat works with; never called with null.</param>
public sealed class ToolMount(int slot, System.Func<ItemStack, bool> fits) {
  /// <summary>The inventory slot the tooling sits in.</summary>
  public int Slot { get; } = slot;

  /// <summary>Whether <paramref name="stack"/> is tooling this seat works with; false for null.</summary>
  public bool Fits(ItemStack? stack) =>
    stack?.Collectible is not null && fits(stack);

  /// <summary>The fitted tooling: the slot's stack when it fits, else null.</summary>
  public ItemStack? Fitted(IInventory inventory) =>
    Raw(inventory) is { } stack && Fits(stack) ? stack : null;

  /// <summary>Whether tooling that fits sits in the slot.</summary>
  public bool IsFitted(IInventory inventory) => Fitted(inventory) is not null;

  /// <summary>Whether anything sits in the slot, fitting or not: what a player can take out.</summary>
  public bool Holds(IInventory inventory) => Raw(inventory) is not null;

  /// <summary>Whether something sits in the slot that does not fit: a stack the machine treats as no tooling.</summary>
  public bool HoldsMisfit(IInventory inventory) =>
    Holds(inventory) && !IsFitted(inventory);

  /// <summary>What the machine draws for its tooling: <paramref name="draw"/> of the fitted stack, nothing when none
  /// fits.</summary>
  /// <param name="inventory">The machine's inventory.</param>
  /// <param name="draw">The groups, elements or meshes drawn for a fitted stack.</param>
  public IReadOnlyList<T> Drawn<T>(
    IInventory inventory,
    System.Func<ItemStack, IEnumerable<T>> draw
  ) => Fitted(inventory) is { } stack ? [.. draw(stack)] : [];

  /// <summary>The tooling's elements to leave out of the drawing: all of <paramref name="elements"/> while none fits,
  /// none once it fits.</summary>
  /// <param name="inventory">The machine's inventory.</param>
  /// <param name="elements">The shape elements that draw the tooling.</param>
  public IEnumerable<string> HiddenUnlessFitted(
    IInventory inventory,
    IEnumerable<string> elements
  ) => IsFitted(inventory) ? Enumerable.Empty<string>() : elements;

  private ItemStack? Raw(IInventory inventory) =>
    Slot >= 0 && Slot < inventory.Count ? inventory[Slot]?.Itemstack : null;
}
