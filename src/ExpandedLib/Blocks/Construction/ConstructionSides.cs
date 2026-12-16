using System;
using Vintagestory.API.Common;

namespace ExpandedLib.Blocks;

/// <summary>The sides a block is placed by.</summary>
internal static class ConstructionSides {
  /// <summary>The code of the north variant of a block turned by its side or orientation, the same for every
  /// side; null for a block turned by neither.</summary>
  /// <remarks>The state is changed in the code itself: the game's CodeWithVariant drops the words of a code
  /// after the first that are no variant.</remarks>
  internal static AssetLocation? North(Block block) {
    string? side = block.Variant?["side"] ?? block.Variant?["orientation"];
    string[] words = block.Code.Path.Split('-');
    int at = side == null ? -1 : Array.LastIndexOf(words, side);
    if (at < 0)
      return null;
    words[at] = "n";
    return block.Code.CopyWithPath(string.Join('-', words));
  }
}
