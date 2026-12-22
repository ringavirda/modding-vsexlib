using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing.Live;

/// <summary>The names a world can hold of the loaded mods: <c>block &lt;code&gt;</c> and
/// <c>item &lt;code&gt;</c> for every code outside the <c>game</c> domain, and
/// <c>blockentity &lt;name&gt;</c> for the class name each of their block entities is saved under.</summary>
internal static class CodeList {
  private static readonly string[] GameAssemblies =
  [
    "VintagestoryAPI",
    "VintagestoryLib",
    "VSSurvivalMod",
    "VSEssentials",
    "VSCreativeMod",
  ];

  /// <returns>One line a name, ordinally sorted. A missing placeholder is left out.</returns>
  public static IReadOnlyList<string> Of(
    IWorldAccessor world,
    IClassRegistryAPI classes
  ) {
    var lines = new SortedSet<string>(StringComparer.Ordinal);
    foreach (Block block in world.Blocks) {
      if (!Listed(block))
        continue;
      lines.Add($"block {block.Code}");
      if (
        block.EntityClass is { } declared
        && classes.GetBlockEntity(declared) is { } type
        && !GameAssemblies.Contains(type.Assembly.GetName().Name)
      )
        lines.Add($"blockentity {classes.GetBlockEntityClass(type)}");
    }
    foreach (Item item in world.Items)
      if (Listed(item))
        lines.Add($"item {item.Code}");
    return [.. lines];
  }

  private static bool Listed(CollectibleObject? held) =>
    held is { Code: { } code, IsMissing: false } && code.Domain != "game";
}
