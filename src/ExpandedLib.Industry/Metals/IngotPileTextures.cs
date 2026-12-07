using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Metals;

/// <summary>Gives vanilla's <c>game:ingotpile</c> block a texture for every emitted family ingot that has an
/// anvil tier; an untiered metal is not smithable. The forge draws any <c>ingot-*</c> item with that block's texture keyed by the item's last code part.</summary>
internal static class IngotPileTextures {
  /// <summary>Adds <c>metal.Code</c> -> <see cref="MetalFamilyEmitter.TextureOf"/> to
  /// <paramref name="pile"/>'s textures for each metal
  /// <see cref="MetalFamilyEmitter.ForgeableIngotMetals"/> picks. A key the pile already has is kept. A null <paramref name="pile"/> does nothing.</summary>
  internal static void Apply(Block? pile, IEnumerable<MetalDef> metals) {
    if (pile == null)
      return;
    pile.Textures ??= new Dictionary<string, CompositeTexture>();
    foreach (MetalDef metal in MetalFamilyEmitter.ForgeableIngotMetals(metals))
      if (!pile.Textures.ContainsKey(metal.Code!))
        pile.Textures[metal.Code!] = new CompositeTexture(
          new AssetLocation(MetalFamilyEmitter.TextureOf(metal))
        );
  }
}
