using System;
using Vintagestory.API.Common;

namespace ExpandedLib.Migrations;

/// <summary>
/// Implemented by a block-entity behavior that stores item codes outside any inventory: stacks it
/// holds in fields, or code strings it keeps as state. <see cref="BlockMigrationModSystem"/> offers
/// each such behavior the declared item and block remaps as chunks load.
/// </summary>
internal interface IStoredCodeHolder {
  /// <summary>Rewrites every stored code or stack the remaps name.</summary>
  /// <param name="code">The replacement of a stored full code such as <c>iiex:old-item</c>, or null
  /// when it is not a remapped code (a value like <c>oak</c> never is).</param>
  /// <param name="stack">The replacement of a stored stack, or null when its collectible is not
  /// remapped.</param>
  /// <returns>How many stored codes or stacks changed.</returns>
  int RelocateStored(
    System.Func<string, string?> code,
    System.Func<ItemStack, ItemStack?> stack
  );
}
