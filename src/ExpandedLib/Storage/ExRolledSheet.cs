using ExpandedLib.Registries;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Storage;

/// <summary>
/// Draws a sheet item rolled while it lies in a vanilla scroll rack, as vanilla's paper does, and
/// as itself everywhere else. Property <c>rolledShape</c> names the rolled shape, default
/// <see cref="DefaultShape"/>; <see cref="ExStorage.ScrollRack"/> adds it with the rack's flag and
/// transform.
/// </summary>
[CollectibleBehaviorRegister]
public class ExRolledSheet(CollectibleObject collObj)
  : CollectibleBehavior(collObj),
    IContainedMeshSource {
  /// <summary>Vanilla's rolled scroll.</summary>
  public const string DefaultShape = "game:item/lore/scroll-unbound";

  private string _shape = DefaultShape;
  private ICoreAPI? _api;

  /// <inheritdoc/>
  public override void Initialize(JsonObject properties) {
    base.Initialize(properties);
    _shape = properties["rolledShape"].AsString(DefaultShape);
  }

  /// <inheritdoc/>
  public override void OnLoaded(ICoreAPI api) {
    base.OnLoaded(api);
    _api = api;
  }

  /// <summary>The rolled shape's mesh when <paramref name="atBlockPos"/> holds a scroll rack on a
  /// client; null otherwise, so the container draws the item's own mesh.</summary>
  public MeshData? GenMesh(
    ItemSlot slot,
    ITextureAtlasAPI targetAtlas,
    BlockPos? atBlockPos = null
  ) {
    if (
      atBlockPos == null
      || _api is not ICoreClientAPI capi
      || capi.World.BlockAccessor.GetBlockEntity(atBlockPos)
        is not BlockEntityScrollRack
    )
      return null;
    AssetLocation location = AssetLocation
      .Create(_shape, collObj.Code.Domain)
      .WithPathPrefixOnce("shapes/")
      .WithPathAppendixOnce(".json");
    Shape? shape = capi.Assets.TryGet(location)?.ToObject<Shape>();
    if (shape == null)
      return null;
    var textures = new ContainedTextureSource(
      capi,
      targetAtlas,
      shape.Textures,
      $"For rolled item {collObj.Code}"
    );
    capi.Tesselator.TesselateShape(
      new TesselationMetaData { TexSource = textures },
      shape,
      out MeshData mesh
    );
    return mesh;
  }

  /// <summary>The item's code and the rolled shape; a container caches one mesh a key.</summary>
  public string GetMeshCacheKey(ItemSlot slot) =>
    slot.Itemstack.Collectible.Code + "-" + _shape;
}
