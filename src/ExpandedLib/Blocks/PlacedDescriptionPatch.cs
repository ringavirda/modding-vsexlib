using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Blocks;

/// <summary>Removes the description text vanilla appends to the placed-block info of an exlib block
/// and of a block of a mod that lists exlib among its dependencies; the item tooltip alone carries
/// it.</summary>
[HarmonyPatch]
internal static class PlacedDescriptionPatch {
  private const string ExlibDomain = "exlib";

  private static HashSet<string> _domains = [ExlibDomain];

  /// <summary>Sets the domains the patch applies to: exlib's and every enabled mod's whose
  /// <c>modinfo.json</c> lists exlib as a dependency. Run once at <c>AssetsFinalize</c>.</summary>
  internal static void Resolve(IModLoader loader) =>
    _domains =
    [
      ExlibDomain,
      .. loader
        .Mods.Where(m =>
          m.Info.Dependencies.Any(d => d.ModID == ExlibDomain)
        )
        .Select(m => m.Info.ModID),
    ];

  [HarmonyPatch(typeof(Block), nameof(Block.GetPlacedBlockInfo))]
  [HarmonyPostfix]
  public static void WithoutDescription(Block __instance, ref string __result) {
    if (__instance.Code?.Domain is not { } domain || !_domains.Contains(domain))
      return;
    __result = Without(__result, Description(__instance));
  }

  /// <summary>The description vanilla appends to the placed info of <paramref name="block"/>; empty when the block has none.</summary>
  internal static string Description(Block block) {
    string key =
      $"{block.Code.Domain}:{block.ItemClass.ToString().ToLowerInvariant()}desc-{block.Code.Path}";
    string text = Lang.GetMatching(key);
    return text == key ? "" : text;
  }

  /// <summary><paramref name="info"/> with the first occurrence of <paramref name="description"/> cut out and the end trimmed as vanilla trims it; a description whose trailing whitespace vanilla trimmed is matched without it.</summary>
  internal static string Without(string info, string description) {
    if (description.Length == 0)
      return info;
    int at = info.IndexOf(description, StringComparison.Ordinal);
    if (at < 0) {
      description = description.TrimEnd();
      at =
        description.Length == 0
          ? -1
          : info.IndexOf(description, StringComparison.Ordinal);
    }
    return at < 0 ? info : info.Remove(at, description.Length).TrimEnd();
  }
}
