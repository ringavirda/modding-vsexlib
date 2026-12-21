using System;
using System.Collections.Generic;
using ExpandedLib.Helpers;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ExpandedLib.Migrations;

/// <summary>
/// Builds remaps for a block that kept its shape but changed identity: a domain move, a rename, or
/// both, pairing a literal historical base code with a live one and carrying every variant suffix
/// across unchanged. Only <c>exlib</c>, <c>ppex</c> and <c>siex</c> were ever released, so a legacy
/// code names only those domains.
/// </summary>
public static class CodeRelocation {
  /// <summary>Pairs every live <c>{newDomain}:{newBase}[-variants]</c> block with its historical
  /// <c>{oldDomain}:{oldBase}[-variants]</c> code, matching <c>slag</c> and <c>slag-x</c> but never
  /// <c>slagpath</c> against a base of <c>slag</c>.</summary>
  /// <param name="legacySideWords">Set when the released code spelled its <c>side</c> variant as a
  /// full word where the live group renders a letter.</param>
  public static IEnumerable<(
    AssetLocation oldCode,
    AssetLocation newCode
  )> Remap(
    ICoreServerAPI api,
    string oldDomain,
    string oldBase,
    string newDomain,
    string newBase,
    bool legacySideWords = false
  ) {
    foreach (Block block in api.World.Blocks) {
      if (block?.Code is not { } code || code.Domain != newDomain)
        continue;

      string path = code.Path;
      string suffix;
      if (path == newBase)
        suffix = "";
      else if (path.StartsWith(newBase + "-", StringComparison.Ordinal))
        suffix = path[newBase.Length..];
      else
        continue;

      if (legacySideWords)
        suffix = WithSideSpeltOut(block, suffix);

      yield return (
        new AssetLocation(oldDomain, oldBase + suffix),
        code.Clone()
      );
    }
  }

  /// <summary>The item counterpart of
  /// <see cref="Remap(ICoreServerAPI, string, string, string, string, bool)"/>: pairs every live
  /// <c>{newDomain}:{newBase}[-variants]</c> item with its historical
  /// <c>{oldDomain}:{oldBase}[-variants]</c> code, for <see cref="IItemCodeMigration"/>.</summary>
  public static IEnumerable<(
    AssetLocation oldCode,
    AssetLocation newCode
  )> RemapItems(
    ICoreServerAPI api,
    string oldDomain,
    string oldBase,
    string newDomain,
    string newBase
  ) {
    foreach (Item item in api.World.Items) {
      if (item?.Code is not { } code || code.Domain != newDomain)
        continue;

      string path = code.Path;
      if (path == newBase)
        yield return (new AssetLocation(oldDomain, oldBase), code.Clone());
      else if (path.StartsWith(newBase + "-", StringComparison.Ordinal))
        yield return (
          new AssetLocation(oldDomain, oldBase + path[newBase.Length..]),
          code.Clone()
        );
    }
  }

  /// <summary>The block's code suffix with its <c>side</c> letter written back out as the full word
  /// the old code carried; anything else is returned untouched.</summary>
  private static string WithSideSpeltOut(Block block, string suffix) {
    if (
      block.Variant is not { } variants
      || !variants.TryGetValue("side", out string? side)
    )
      return suffix;
    if (side is not { Length: 1 } || !ExOrientation.IsHorizontalSideWord(side))
      return suffix;
    // The side group renders last: the letter is the final segment.
    if (!suffix.EndsWith("-" + side, StringComparison.Ordinal))
      return suffix;

    string word = ExOrientation.SideFromAngle(
      ExOrientation.AngleFromSide(side),
      asLetter: false
    );
    return suffix[..^side.Length] + word;
  }

  /// <summary><see cref="Remap(ICoreServerAPI, string, string, string, string, bool)"/> for a base code
  /// that did not change name, only domain.</summary>
  public static IEnumerable<(
    AssetLocation oldCode,
    AssetLocation newCode
  )> Remap(
    ICoreServerAPI api,
    string oldDomain,
    string newDomain,
    string sharedBase,
    bool legacySideWords = false
  ) =>
    Remap(api, oldDomain, sharedBase, newDomain, sharedBase, legacySideWords);

  /// <summary>Maps a historical block that carried no variants onto a live one that does; the caller
  /// names the full new code explicitly.</summary>
  public static IEnumerable<(
    AssetLocation oldCode,
    AssetLocation newCode
  )> RemapToDefault(
    ICoreServerAPI api,
    string oldDomain,
    string oldCode,
    string newFullCode
  ) {
    var target = new AssetLocation(newFullCode);
    if (api.World.GetBlock(target) != null)
      yield return (new AssetLocation(oldDomain, oldCode), target);
  }
}
