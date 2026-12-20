#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace ExpandedLib.Testing;

/// <summary>The texture source every draw-layer tesselation reads: it answers each key with a
/// rectangle of its own on its atlas, in the order the keys are first asked, and records the keys asked.</summary>
internal sealed class DrawTextures : ITexPositionSource
{
  /// <summary>The texture id of the stand-in block atlas, the only atlas a chunk's pools take.</summary>
  internal const int BlockAtlasId = 1;

  /// <summary>The texture id of the stand-in item atlas.</summary>
  internal const int ItemAtlasId = 2;

  private readonly List<string> _keys;
  private readonly Dictionary<string, int> _slots;
  private readonly int _atlasId;

  internal DrawTextures(
    int atlasId = BlockAtlasId,
    List<string>? keys = null,
    Dictionary<string, int>? slots = null
  )
  {
    _atlasId = atlasId;
    _keys = keys ?? [];
    _slots = slots ?? [];
  }

  public Size2i AtlasSize { get; } = new(256, 256);

  internal IReadOnlyList<string> Keys => _keys;

  internal void Clear() => _keys.Clear();

  internal void Record(string key) => _keys.Add(key);

  /// <summary>An item-atlas source recording into this source's keys.</summary>
  internal DrawTextures OnItemAtlas() => new(ItemAtlasId, _keys, _slots);

  public TextureAtlasPosition this[string textureCode]
  {
    get
    {
      Record(textureCode);
      if (!_slots.TryGetValue(textureCode, out int slot))
        _slots[textureCode] = slot = _slots.Count;
      return new TextureAtlasPosition
      {
        x1 = slot / 256f,
        y1 = 0,
        x2 = slot / 256f + 1f / 16,
        y2 = 1f / 16,
        atlasNumber = 0,
        atlasTextureId = _atlasId,
      };
    }
  }
}

/// <summary>A collectible's texture source in the draw layer: answers like the <see cref="DrawTextures"/> it
/// wraps, and records a key the collectible does not declare, which the game draws as a white face and logs as a
/// missing mapping. A collectible declares the keys of its own textures, of the textures of its own shape (the game
/// adds those to the collectible when it loads) and <c>all</c>; an <c>all</c> among its own textures stands for every
/// key of an item, and of a block for every key its own shape's faces use. One declaring no textures at all is not
/// checked, as a fixture that never loaded them.</summary>
internal sealed class DeclaredTextures(
  DrawTextures inner,
  AssetLocation owner,
  System.Func<string, bool>? declares,
  List<string> undeclared
) : ITexPositionSource
{
  public Size2i AtlasSize => inner.AtlasSize;

  public TextureAtlasPosition this[string textureCode]
  {
    get
    {
      if (declares != null && !declares(textureCode))
        undeclared.Add($"{owner} draws texture key '{textureCode}'");
      return inner[textureCode];
    }
  }
}

/// <summary>The game's own <see cref="ShapeTesselator"/>, built with no client, behind the
/// <see cref="ITesselatorAPI"/> a block entity's <c>OnTesselation</c> receives. A call that would
/// build the game's texture source or voxelize a texture is answered with the draw layer's texture
/// source or refused with <see cref="NotSupportedException"/>. An item's own textures answer on the
/// item atlas, as the game's item texture source does.</summary>
internal sealed class DrawTesselator : ITesselatorAPI
{
  private readonly ShapeTesselator _inner = new(null!, new(), new(), new());
  private readonly System.Func<AssetLocation, UnloadableShape?> _shapeOf;

  internal DrawTesselator(
    System.Func<AssetLocation, UnloadableShape?> shapeOf
  ) => _shapeOf = shapeOf;

  /// <summary>A tesselator that answers every shape the blocks name with the one shape in
  /// <paramref name="shapeJson"/>, read from the text.</summary>
  internal static ITesselatorAPI OfShapeJson(string shapeJson)
  {
    var shape = Newtonsoft.Json.JsonConvert.DeserializeObject<UnloadableShape>(
      shapeJson
    )!;
    shape.ResolveReferences(new RecordingLogger(), "draw tesselator shape");
    shape.Loaded = true;
    return new DrawTesselator(_ => shape);
  }

  internal DrawTextures Textures { get; } = new();

  /// <summary>One line per texture key a draw asked of a collectible that does not declare it.</summary>
  internal List<string> Undeclared { get; } = [];

  internal DrawTextures ItemTextures =>
    _itemTextures ??= Textures.OnItemAtlas();

  private DrawTextures? _itemTextures;

  public void TesselateBlock(Block block, out MeshData modeldata) =>
    Composite("block", block.Code, block.Shape, out modeldata, Declared(block));

  public void TesselateItem(Item item, out MeshData modeldata) =>
    Composite("item", item.Code, item.Shape, out modeldata, Declared(item));

  public void TesselateItem(
    Item item,
    CompositeShape forShape,
    out MeshData modeldata
  ) => Composite("item", item.Code, forShape, out modeldata, Declared(item));

  public void TesselateItem(
    Item item,
    out MeshData modeldata,
    ITexPositionSource texSource
  ) => Composite("item", item.Code, item.Shape, out modeldata, texSource);

  public void TesselateShape(
    string type,
    AssetLocation sourceName,
    CompositeShape compositeShape,
    out MeshData modeldata,
    ITexPositionSource texSource,
    int generalGlowLevel = 0,
    byte climateColorMapIndex = 0,
    byte seasonColorMapIndex = 0,
    int? quantityElements = null,
    string[]? selectiveElements = null
  )
  {
    RefuseNonJson(compositeShape);
    Stock(compositeShape.Base);
    foreach (CompositeShape overlay in compositeShape.Overlays ?? [])
      Stock(overlay.Base);
    _inner.TesselateShape(
      type,
      sourceName,
      compositeShape,
      out modeldata,
      texSource,
      generalGlowLevel,
      climateColorMapIndex,
      seasonColorMapIndex,
      quantityElements,
      selectiveElements
    );
  }

  public void TesselateShape(
    CollectibleObject textureSourceCollectible,
    Shape shape,
    out MeshData modeldata,
    Vec3f? meshRotationDeg = null,
    int? quantityElements = null,
    string[]? selectiveElements = null
  ) =>
    _inner.TesselateShape(
      "collectible shape",
      shape,
      out modeldata,
      Declared(textureSourceCollectible),
      meshRotationDeg,
      0,
      0,
      0,
      quantityElements,
      selectiveElements
    );

  public void TesselateShape(
    string typeForLogging,
    Shape shapeBase,
    out MeshData modeldata,
    ITexPositionSource texSource,
    Vec3f? meshRotationDeg = null,
    int generalGlowLevel = 0,
    byte climateColorMapId = 0,
    byte seasonColorMapId = 0,
    int? quantityElements = null,
    string[]? selectiveElements = null
  ) =>
    _inner.TesselateShape(
      typeForLogging,
      shapeBase,
      out modeldata,
      texSource,
      meshRotationDeg,
      generalGlowLevel,
      climateColorMapId,
      seasonColorMapId,
      quantityElements,
      selectiveElements
    );

  public void TesselateShapeWithJointIds(
    string typeForLogging,
    Shape shapeBase,
    out MeshData modeldata,
    ITexPositionSource texSource,
    Vec3f rotation,
    int? quantityElements = null,
    string[]? selectiveElements = null
  ) =>
    _inner.TesselateShapeWithJointIds(
      typeForLogging,
      shapeBase,
      out modeldata,
      texSource,
      rotation,
      quantityElements,
      selectiveElements
    );

  public void TesselateShape(
    TesselationMetaData meta,
    Shape shapeBase,
    out MeshData modeldata
  ) => _inner.TesselateShape(meta, shapeBase, out modeldata);

  public MeshData VoxelizeTexture(
    CompositeTexture texture,
    Size2i atlasSize,
    TextureAtlasPosition atlasPos
  ) => throw Refused("VoxelizeTexture(CompositeTexture, ...)");

  public MeshData VoxelizeTexture(
    int[] texturePixels,
    int width,
    int height,
    Size2i atlasSize,
    TextureAtlasPosition pos
  ) => throw Refused("VoxelizeTexture(int[], ...)");

  public ITexPositionSource GetTextureSource(
    Block block,
    int altTextureNumber = 0,
    bool returnNullWhenMissing = false
  ) => Declared(block);

  [Obsolete("Use GetTextureSource instead")]
  public ITexPositionSource GetTexSource(
    Block block,
    int altTextureNumber = 0,
    bool returnNullWhenMissing = false
  ) => Declared(block);

  public ITexPositionSource GetTextureSource(
    Item item,
    bool returnNullWhenMissing = false
  ) => Declared(item);

  public ITexPositionSource GetTextureSource(
    Entity entity,
    Dictionary<string, CompositeTexture>? extraTextures = null,
    int altTextureNumber = 0,
    bool returnNullWhenMissing = false
  ) => Textures;

  private ITexPositionSource Declared(CollectibleObject collectible)
  {
    (IDictionary<string, CompositeTexture>? own, AssetLocation code) =
      collectible switch
      {
        Item item => (item.Textures, item.Code),
        Block block => (block.Textures, block.Code),
        _ => (null, collectible.Code),
      };
    DrawTextures atlas = collectible is Item ? ItemTextures : Textures;
    if (own is not { Count: > 0 })
      return new DeclaredTextures(atlas, code, null, Undeclared);
    var shapes = new List<AssetLocation>();
    foreach (
      CompositeShape? shape in new[]
      {
        (collectible as Block)?.Shape ?? (collectible as Item)?.Shape,
        (collectible as Block)?.ShapeInventory,
      }
    )
      if (shape?.Base != null)
      {
        shapes.Add(shape.Base);
        shapes.AddRange(shape.Overlays?.Select(o => o.Base) ?? []);
      }
    return new DeclaredTextures(
      atlas,
      code,
      key =>
        key == "all"
        || own.ContainsKey(key)
        || shapes.Any(s => ShapeDeclares(s, key))
        || FaceGroups.Any(g =>
          own.ContainsKey(g.Group) && g.Faces.Contains(key)
        )
        || (own.ContainsKey("all") && AllStandsFor(collectible, key)),
      Undeclared
    );
  }

  /// <summary>The texture keys the game spreads over a block's faces when it loads, and the faces.</summary>
  private static readonly (string Group, string[] Faces)[] FaceGroups =
  [
    ("sides", ["north", "east", "south", "west", "up", "down"]),
    ("horizontals", ["north", "east", "south", "west"]),
    ("verticals", ["up", "down"]),
    ("westeast", ["west", "east"]),
    ("northsouth", ["north", "south"]),
  ];

  private bool AllStandsFor(CollectibleObject collectible, string key) =>
    collectible is not Block block
    || (block.Shape?.Base is { } shape && ShapeUses(shape, key));

  private bool ShapeUses(AssetLocation shape, string key)
  {
    static bool Uses(ShapeElement element, string key) =>
      element.FacesResolved?.Any(face => face?.Texture == key) == true
      || element.Children?.Any(child => Uses(child, key)) == true;
    try
    {
      return _shapeOf(shape)?.Elements?.Any(e => Uses(e, key)) == true;
    }
    catch (FileNotFoundException)
    {
      return false;
    }
  }

  private bool ShapeDeclares(AssetLocation shape, string key)
  {
    try
    {
      return _shapeOf(shape)?.Textures?.ContainsKey(key) == true;
    }
    catch (FileNotFoundException)
    {
      return false;
    }
  }

  private void Composite(
    string type,
    AssetLocation name,
    CompositeShape? shape,
    out MeshData modeldata,
    ITexPositionSource texSource
  )
  {
    if (shape?.Base == null)
    {
      modeldata = new MeshData();
      return;
    }
    TesselateShape(type, name, shape, out modeldata, texSource);
  }

  private void Stock(AssetLocation shape)
  {
    if (_inner.shapes.ContainsKey(shape))
      return;
    _inner.shapes[shape] =
      _shapeOf(shape)
      ?? throw new FileNotFoundException(
        $"Could not find shape file {shape} among the client shapes of the world."
      );
  }

  private static void RefuseNonJson(CompositeShape shape)
  {
    if (shape.Format != EnumShapeFormat.VintageStory)
      throw Refused($"TesselateShape of a {shape.Format} shape ({shape.Base})");
  }

  private static NotSupportedException Refused(string call) =>
    new($"The draw layer does not support {call}.");
}
#endif
