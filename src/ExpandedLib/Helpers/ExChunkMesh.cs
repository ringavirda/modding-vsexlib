using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Helpers;

/// <summary>Meshes a collectible for a chunk's terrain mesh pool. The chunk tesselator draws a face only when its
/// texture lies on the block atlas: a face on the item atlas matches none of its pools, and the whole chunk is
/// requeued and never drawn. These meshes take the collectible's textures onto the block atlas, as vanilla's display
/// blocks do with what they hold.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ExChunkMesh {
  /// <summary>The item's own shape, or its voxelized texture, with every texture on the block atlas.</summary>
  /// <param name="capi">The client whose block atlas takes the textures.</param>
  /// <param name="tesselator">The tesselator: the one <c>OnTesselation</c> receives, or <c>capi.Tesselator</c> on the
  /// main thread.</param>
  /// <param name="item">The item to mesh.</param>
  /// <returns>A mesh in the item's own frame, in blocks, or null when the tesselator gives none. The caller owns it.</returns>
  /// <remarks>A texture the block atlas does not hold yet is inserted into it.</remarks>
  public static MeshData? OfItem(
    ICoreClientAPI capi,
    ITesselatorAPI tesselator,
    Item item
  ) {
    Shape? shape =
      item.Shape?.Base == null
        ? null
        : capi.TesselatorManager.GetCachedShape(item.Shape.Base);
    tesselator.TesselateItem(
      item,
      out MeshData? mesh,
      Textures(capi, item, shape)
    );
    return mesh;
  }

  /// <summary>A texture source that answers a texture code of <paramref name="collectible"/> with its place on the block
  /// atlas, for a shape tesselated into a chunk's pool. A code resolves through the collectible's textures, then its
  /// <c>all</c> texture, then <paramref name="shape"/>'s textures, then as a texture path itself.</summary>
  /// <param name="capi">The client whose block atlas takes the textures.</param>
  /// <param name="collectible">The item or block whose textures the shape names.</param>
  /// <param name="shape">The shape being tesselated, or null to skip its textures.</param>
  /// <returns>The source; a code found nowhere answers the atlas's unknown-texture place.</returns>
  public static ITexPositionSource Textures(
    ICoreClientAPI capi,
    CollectibleObject collectible,
    Shape? shape = null
  ) => new BlockAtlasTextures(capi, collectible, shape);

  private sealed class BlockAtlasTextures(
    ICoreClientAPI capi,
    CollectibleObject collectible,
    Shape? shape
  ) : ITexPositionSource {
    public Size2i AtlasSize => capi.BlockTextureAtlas.Size;

    public TextureAtlasPosition this[string textureCode] {
      get {
        IDictionary<string, CompositeTexture>? textures = collectible
          is Item item
          ? item.Textures
          : (collectible as Block)?.Textures;
        AssetLocation? path = null;
        if (
          textures?.TryGetValue(textureCode, out CompositeTexture? tex) == true
        )
          path = tex.Baked?.BakedName ?? tex.Base;
        if (path == null && textures?.TryGetValue("all", out tex) == true)
          path = tex.Baked?.BakedName ?? tex.Base;
        if (path == null)
          shape?.Textures?.TryGetValue(textureCode, out path);
        path ??= new AssetLocation(textureCode);

        IBlockTextureAtlasAPI atlas = capi.BlockTextureAtlas;
        if (atlas[path] is { } known)
          return known;
        return
          atlas.GetOrInsertTexture(path, out _, out TextureAtlasPosition? pos)
          && pos != null
          ? pos
          : atlas.UnknownTexturePosition;
      }
    }
  }
}
