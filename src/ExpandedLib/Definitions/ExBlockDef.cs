using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Registries;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Definitions;

/// <summary>A code-first block definition: a fluent builder producing the <see cref="JObject"/>
/// the vanilla object loader consumes for a <c>blocktypes/</c> asset.</summary>
public sealed class ExBlockDef : IExDef {
  private readonly string _domain;
  private readonly string _code;
  private readonly string _assetName;
  private readonly JObject _root = new();
  private readonly List<ExVariantRelease> _variantReleases = [];

  private ExBlockDef(string domain, string code, string assetName) {
    _domain = domain;
    _code = code;
    _assetName = assetName;
    _root["code"] = code;
  }

  // Of an existing asset file; `root` holds its `code` and becomes the def's own.
  internal ExBlockDef(string domain, string assetName, JObject root) {
    _domain = domain;
    _code = (string)root["code"]!;
    _assetName = assetName;
    _root = root;
  }

  /// <summary>Starts a block definition for <paramref name="code"/> in <paramref name="domain"/>.
  /// The synthetic asset is placed at <c>blocktypes/{code}.json</c>.</summary>
  public static ExBlockDef Create(string domain, string code) =>
    new(domain, code, code);

  /// <summary>Starts a block definition whose asset path differs from its <paramref name="code"/>.
  /// <paramref name="assetName"/> may include sub-folders.</summary>
  public static ExBlockDef Create(
    string domain,
    string code,
    string assetName
  ) => new(domain, code, assetName);

  /// <summary>The mod id / asset domain this block belongs to.</summary>
  public string Domain => _domain;

  /// <summary>The block's <c>code</c> field (may be shared across several defs).</summary>
  public string Code => _code;

  /// <summary>The synthetic asset location the loader keys on, unique per def.</summary>
  public AssetLocation Location =>
    new(_domain, "blocktypes/" + _assetName + ".json");

  #region Rendered codes

  /// <summary>The domain-qualified bare code, no variants: <c>iiex:furnace</c>.</summary>
  public string QualifiedCode => _domain + ":" + _code;

  /// <summary>This def's variant groups in declaration order. <see cref="ExVariantGroup.States"/>
  /// is empty for a worldproperty-sourced group.</summary>
  public IReadOnlyList<ExVariantGroup> VariantGroups {
    get {
      if (_root["variantgroups"] is not JArray groups)
        return [];

      var result = new List<ExVariantGroup>();
      foreach (JToken g in groups) {
        string? props = (string?)g["loadFromProperties"];
        // A codeless worldproperty group is named after the property path's last segment.
        string? name = (string?)g["code"] ?? props?.Split('/').Last();
        if (name == null)
          continue;

        string[] states = g["states"] is JArray arr
          ? [.. arr.Select(s => (string)s!)]
          : [];
        result.Add(new ExVariantGroup(name, states, props));
      }
      return result;
    }
  }

  /// <summary>The wildcard matching every variant of this def: <c>iiex:furnace-irontap-*</c>. A
  /// single-state group is baked in rather than wildcarded.</summary>
  public string Any =>
    QualifiedCode
    + string.Concat(
      VariantGroups.Select(g => g.States.Count == 1 ? "-" + g.States[0] : "-*")
    );

  /// <summary>The code with <paramref name="group"/> pinned to <paramref name="state"/> and every
  /// other varying group wildcarded.</summary>
  /// <exception cref="ArgumentException">The def declares no variant group named
  /// <paramref name="group"/>.</exception>
  public string WithVariant(string group, string state) {
    var groups = VariantGroups;
    if (!groups.Any(g => g.Name == group))
      throw new ArgumentException(
        $"'{QualifiedCode}' has no variant group '{group}' - it declares "
          + (
            groups.Count == 0
              ? "none at all"
              : string.Join(", ", groups.Select(g => g.Name))
          ),
        nameof(group)
      );

    return QualifiedCode
      + string.Concat(
        groups.Select(g =>
          g.Name == group ? "-" + state
          : g.States.Count == 1 ? "-" + g.States[0]
          : "-*"
        )
      );
  }

  #endregion

  #region Class binding (type-safe)

  /// <summary>Sets <c>class</c> to <typeparamref name="T"/>'s registered key (type-safe).</summary>
  public ExBlockDef Class<T>()
    where T : Block => Set("class", EntityRegistry.KeyFor(_domain, typeof(T)));

  /// <summary>Sets <c>class</c> to an explicit registered key (for a vanilla class by name).</summary>
  public ExBlockDef Class(string registeredKey) => Set("class", registeredKey);

  /// <summary>Sets <c>entityClass</c> to <typeparamref name="T"/>'s registered key (type-safe).</summary>
  public ExBlockDef EntityClass<T>()
    where T : BlockEntity =>
    Set("entityClass", EntityRegistry.KeyFor(_domain, typeof(T)));

  /// <summary>Sets <c>entityClass</c> to an explicit registered key.</summary>
  public ExBlockDef EntityClass(string registeredKey) =>
    Set("entityClass", registeredKey);

  #endregion

  #region Scalars

  /// <summary>Sets <c>blockmaterial</c> (e.g. <see cref="EnumBlockMaterial.Metal"/>).</summary>
  public ExBlockDef Material(EnumBlockMaterial material) =>
    Set("blockmaterial", material.ToString());

  /// <summary>Sets <c>resistance</c> (break resistance).</summary>
  public ExBlockDef Resistance(float resistance) =>
    Set("resistance", resistance);

  /// <summary>Sets <c>maxstacksize</c>.</summary>
  public ExBlockDef MaxStackSize(int size) => Set("maxstacksize", size);

  /// <summary>Sets <c>storageFlags</c> (the inventory slots the block's item may be stored in).</summary>
  public ExBlockDef StorageFlags(int flags) => Set("storageFlags", flags);

  /// <summary>Sets <c>replaceable</c>, the replace-priority the world uses when another block is
  /// placed over this one.</summary>
  public ExBlockDef Replaceable(int priority) => Set("replaceable", priority);

  /// <summary>Sets <c>materialDensity</c> (kg/m3-ish, drives float/sink and shove behaviour).</summary>
  public ExBlockDef MaterialDensity(int density) =>
    Set("materialDensity", density);

  /// <summary>Sets <c>heldTpIdleAnimation</c>, the third-person idle animation played while the
  /// block is held.</summary>
  public ExBlockDef HeldTpIdleAnimation(string animation) =>
    Set("heldTpIdleAnimation", animation);

  /// <summary>Sets <c>heldRightReadyAnimation</c>, the first-person ready pose when the held block is raised.</summary>
  public ExBlockDef HeldRightReadyAnimation(string animation) =>
    Set("heldRightReadyAnimation", animation);

  /// <summary>Sets <c>heldTpUseAnimation</c>, the third-person animation played when the held block is used.</summary>
  public ExBlockDef HeldTpUseAnimation(string animation) =>
    Set("heldTpUseAnimation", animation);

  /// <summary>Sets <c>walkspeedmultiplier</c>. Takes a <see cref="double"/> so the emitted number
  /// matches the JSON-parsed value exactly.</summary>
  public ExBlockDef WalkSpeedMultiplier(double multiplier) =>
    Set("walkspeedmultiplier", multiplier);

  /// <summary>Sets <c>requiredMiningTier</c>.</summary>
  public ExBlockDef MiningTier(int tier) => Set("requiredMiningTier", tier);

  /// <summary>Does nothing; <c>mineTool</c> is not a key the vanilla loader reads. Use
  /// <see cref="Material"/> and <see cref="MiningTier"/> instead.</summary>
  [Obsolete(
    "mineTool is not a blocktype key the game reads; use Material and MiningTier instead."
  )]
  public ExBlockDef MineTool(EnumTool tool) => this;

  /// <summary>Sets <c>drops</c> to an empty array.</summary>
  public ExBlockDef NoDrops() => Set("drops", new JArray());

  /// <summary>Appends one <c>drops</c> entry (<c>{ type, code[, quantity] }</c>). Accumulates
  /// across calls.</summary>
  public ExBlockDef Drop(string type, string code, int? quantity = null) {
    var entry = new JObject { ["type"] = type, ["code"] = code };
    if (quantity.HasValue)
      entry["quantity"] = quantity.Value;
    NestedArray("drops").Add(entry);
    return this;
  }

  #endregion

  #region Shape / textures (references to art files)

  /// <summary>Sets the <c>shape</c> base reference (<c>{ "base": "domain:path" }</c>). Order-independent
  /// with <see cref="ShapeRotateYByType"/>/<see cref="ShapeSelectiveElements"/> - all mutate one node.</summary>
  public ExBlockDef Shape(string baseShape) {
    NestedShape()["base"] = baseShape;
    return this;
  }

  /// <summary>Maps a variant wildcard to a Y rotation under the single shape's
  /// <c>rotateYByType</c>.</summary>
  public ExBlockDef ShapeRotateYByType(string wildcard, int degrees) {
    JObject shape = NestedShape();
    if (shape["rotateYByType"] is not JObject map) {
      map = new JObject();
      shape["rotateYByType"] = map;
    }
    map[wildcard] = degrees;
    return this;
  }

  /// <summary>Sets the shape's <c>selectiveElements</c>.</summary>
  public ExBlockDef ShapeSelectiveElements(params string[] elements) {
    NestedShape()["selectiveElements"] = new JArray(elements);
    return this;
  }

  /// <summary>Sets one base shape and spins it for the four horizontal orientations via
  /// <c>rotateYByType</c>. <paramref name="offset"/> is added to every angle.</summary>
  public ExBlockDef ShapeSpunPerOrientation(string baseShape, int offset = 0) {
    Shape(baseShape);
    foreach (string side in HorizontalSides)
      ShapeRotateYByType(
        $"*-{side}",
        (ExOrientation.AngleFromSide(side) + offset + 360) % 360
      );
    return this;
  }

  /// <summary>The <c>shapebytype</c> form of <see cref="ShapeSpunPerOrientation"/>.</summary>
  public ExBlockDef ShapeByTypePerOrientation(string baseShape, int offset = 0) {
    foreach (string side in HorizontalSides)
      ShapeByType(
        $"*-{side}",
        baseShape,
        rotateY: (ExOrientation.AngleFromSide(side) + offset + 360) % 360
      );
    return this;
  }

  /// <summary>The four horizontal facings as single letters, matching the tokens network
  /// <c>orientation</c> groups use.</summary>
  private static readonly string[] HorizontalSides = ["n", "e", "s", "w"];

  /// <summary>Adds a texture mapping <paramref name="key"/> -&gt; <c>{ "base": "domain:path" }</c>
  /// under <c>textures</c> (accumulates across calls).</summary>
  public ExBlockDef Texture(
    string key,
    string baseTexture,
    params string[] overlays
  ) {
    var texture = new JObject { ["base"] = baseTexture };
    if (overlays.Length > 0)
      texture["overlays"] = new JArray(overlays);
    Nested("textures")[key] = texture;
    return this;
  }

  /// <summary>Names the texture key the break particles take their colour from (<c>particlesTextureCode</c>).
  /// Without it the game takes the face's key, else the first of the block's own textures, and a block with
  /// no textures bursts colourless. The key must be one of the block's textures, set by <c>Texture</c> or
  /// <c>TextureByType</c>.</summary>
  /// <param name="key">A key of the block's <c>textures</c>.</param>
  public ExBlockDef ParticleTexture(string key) =>
    Set("particlesTextureCode", key);

  /// <summary>Adds the texture <paramref name="key"/> -&gt; <paramref name="baseTexture"/> to
  /// <c>textures</c> and names it as the particle colour (<see cref="ParticleTexture(string)"/>). Pick a key the
  /// block's shape does not use, so the texture draws nothing.</summary>
  /// <param name="key">A new key of the block's <c>textures</c>.</param>
  /// <param name="baseTexture">The texture, e.g. <c>game:block/metal/ingot/iron</c>.</param>
  public ExBlockDef ParticleTexture(string key, string baseTexture) =>
    Texture(key, baseTexture).ParticleTexture(key);

  /// <summary>Shorthand for <c>Texture("all", baseTexture)</c>.</summary>
  public ExBlockDef TextureAll(string baseTexture) =>
    Texture("all", baseTexture);

  /// <summary>Sets a texture mapping <paramref name="key"/> from a fully-formed POCO/anonymous
  /// object/token. Overwrites any existing entry for the key.</summary>
  public ExBlockDef Texture(string key, object texture) {
    Nested("textures")[key] = texture as JToken ?? JToken.FromObject(texture);
    return this;
  }

  #endregion

  #region Model transforms

  /// <summary>Sets the <c>guiTransform</c> from a POCO/anonymous object/token.</summary>
  public ExBlockDef GuiTransform(object transform) =>
    RootKey("guiTransform", transform);

  /// <summary>Sets the <c>guiTransform</c> from translation, rotation, origin and uniform
  /// scale.</summary>
  public ExBlockDef GuiTransform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double ox,
    double oy,
    double oz,
    double scale
  ) => GuiTransform(Transform(tx, ty, tz, rx, ry, rz, ox, oy, oz, scale));

  /// <summary>Sets the <c>fpHandTransform</c> from a POCO/anonymous object/token. Deprecated;
  /// still read by the loader.</summary>
  public ExBlockDef FpHandTransform(object transform) =>
    RootKey("fpHandTransform", transform);

  /// <summary>Sets the <c>fpHandTransform</c> from translation, rotation, origin and uniform
  /// scale.</summary>
  public ExBlockDef FpHandTransform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double ox,
    double oy,
    double oz,
    double scale
  ) => FpHandTransform(Transform(tx, ty, tz, rx, ry, rz, ox, oy, oz, scale));

  /// <summary>Sets the <c>tpHandTransform</c> from a POCO/anonymous object/token.</summary>
  public ExBlockDef TpHandTransform(object transform) =>
    RootKey("tpHandTransform", transform);

  /// <summary>Sets the <c>tpHandTransform</c> from translation, XYZ rotation in degrees and
  /// uniform scale, with no origin.</summary>
  public ExBlockDef TpHandTransform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double scale
  ) => Set("tpHandTransform", Transform(tx, ty, tz, rx, ry, rz, scale));

  /// <summary>Sets the <c>tpHandTransform</c> from translation, rotation, origin and uniform
  /// scale.</summary>
  public ExBlockDef TpHandTransform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double ox,
    double oy,
    double oz,
    double scale
  ) => TpHandTransform(Transform(tx, ty, tz, rx, ry, rz, ox, oy, oz, scale));

  /// <summary>Sets the <c>groundTransform</c> (dropped on the ground) from a POCO/anonymous object/token.</summary>
  public ExBlockDef GroundTransform(object transform) =>
    RootKey("groundTransform", transform);

  /// <summary>Sets the <c>groundTransform</c> from translation, rotation, origin and uniform
  /// scale.</summary>
  public ExBlockDef GroundTransform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double ox,
    double oy,
    double oz,
    double scale
  ) => GroundTransform(Transform(tx, ty, tz, rx, ry, rz, ox, oy, oz, scale));

  // Emits { translation, rotation, scale }, no origin.
  private static JObject Transform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double scale
  ) =>
    new() {
      ["translation"] = new JObject {
        ["x"] = tx,
        ["y"] = ty,
        ["z"] = tz,
      },
      ["rotation"] = new JObject {
        ["x"] = rx,
        ["y"] = ry,
        ["z"] = rz,
      },
      ["scale"] = scale,
    };

  // The four-key shape every other overload above emits, matching ExItemDef's transform object.
  private static JObject Transform(
    double tx,
    double ty,
    double tz,
    double rx,
    double ry,
    double rz,
    double ox,
    double oy,
    double oz,
    double scale
  ) =>
    new() {
      ["translation"] = new JObject {
        ["x"] = tx,
        ["y"] = ty,
        ["z"] = tz,
      },
      ["rotation"] = new JObject {
        ["x"] = rx,
        ["y"] = ry,
        ["z"] = rz,
      },
      ["origin"] = new JObject {
        ["x"] = ox,
        ["y"] = oy,
        ["z"] = oz,
      },
      ["scale"] = scale,
    };

  #endregion

  #region Sounds / creative tabs

  /// <summary>Adds one <c>sounds.{type}</c> entry (e.g. <c>Sound("place", "game:block/anvil")</c>).</summary>
  public ExBlockDef Sound(string type, string assetPath) {
    Nested("sounds")[type] = assetPath;
    return this;
  }

  /// <summary>Sets the place/break/hit/walk <c>sounds</c> entries at once. Equivalent to four
  /// <see cref="Sound"/> calls.</summary>
  public ExBlockDef Sounds(
    string place,
    string breakSound,
    string hit,
    string walk
  ) =>
    Sound("place", place)
      .Sound("break", breakSound)
      .Sound("hit", hit)
      .Sound("walk", walk);

  /// <summary>The metal machine sound set (anvil place/break/hit, stone walk) shared by the pipes, boilers,
  /// engines and converters.</summary>
  public ExBlockDef MetalSounds() =>
    Sounds(
      "game:block/anvil",
      "game:block/anvil",
      "game:block/anvil",
      "game:walk/stone"
    );

  /// <summary>Fills each of <c>sounds.place</c>, <c>break</c>, <c>hit</c> and <c>walk</c> that the def sets
  /// neither plainly nor by type from its <c>blockmaterial</c>, as vanilla's blocks of that material carry them:
  /// Metal, Ceramic, Stone and Ore (no place), Wood, Gravel, Sand and Soil. Another or no material leaves the def
  /// as it is. The name <c>Brick</c> given to <see cref="SoundsFromMaterial(string)"/> is laid masonry: the pot's
  /// place sound, stone's break, hit and walk.</summary>
  public ExBlockDef SoundsFromMaterial() =>
    (string?)_root["blockmaterial"] is { } material
      ? SoundsFromMaterial(material)
      : this;

  /// <summary>As <see cref="SoundsFromMaterial()"/>, with the sound set of <paramref name="material"/> in place
  /// of the def's <c>blockmaterial</c>: for a block that mines as one material and is made of another.</summary>
  /// <param name="material">An <c>EnumBlockMaterial</c> name: Metal, Ceramic, Stone, Ore, Wood, Gravel, Sand or Soil;
  /// or Brick, which is no <c>EnumBlockMaterial</c>. Another name leaves the def as it is.</param>
  public ExBlockDef SoundsFromMaterial(string material) =>
    SoundsFromMaterial(material, false);

  /// <summary>As <see cref="SoundsFromMaterial(string)"/>; with <paramref name="replaceOtherClasses"/> a plain
  /// sound or <c>sounds.byTool</c> entry of another material's class (metal, ceramic, stone, wood, gravel, sand, soil) is
  /// replaced or removed; by-type sounds and sounds of no class stay, and Ceramic keeps the
  /// rock sounds under <c>byTool.Pickaxe</c>.</summary>
  /// <param name="material">An <c>EnumBlockMaterial</c> name, as in <see cref="SoundsFromMaterial(string)"/>.</param>
  /// <param name="replaceOtherClasses">True to replace and remove sounds of another class, false to only fill
  /// absent ones.</param>
  public ExBlockDef SoundsFromMaterial(
    string material,
    bool replaceOtherClasses
  ) {
    (string? Place, string? Break, string? Hit, string? Walk)? set =
      material switch {
        "Metal" => (
          "game:block/chute",
          "game:block/chute",
          "game:block/chute",
          "game:walk/stone"
        ),
        "Ceramic" => (
          "game:block/ceramicplace",
          "game:block/ceramicbreak",
          "game:block/ceramichit",
          "game:walk/stone"
        ),
        "Brick" => (
          "game:block/ceramicplace",
          "game:block/rock-break-pickaxe",
          "game:block/rock-hit-pickaxe",
          "game:walk/stone"
        ),
        "Stone" or "Ore" => (
          null,
          "game:block/rock-break-pickaxe",
          "game:block/rock-hit-pickaxe",
          "game:walk/stone"
        ),
        "Wood" => (
          "game:block/planks",
          "game:block/planks",
          "game:block/planks",
          "game:walk/wood"
        ),
        "Gravel" => (
          "game:block/gravel",
          "game:block/gravel",
          "game:block/gravel",
          "game:walk/gravel"
        ),
        "Sand" => (
          "game:block/sand",
          "game:block/sand",
          "game:block/sand",
          "game:walk/sand"
        ),
        "Soil" => (
          "game:block/dirt",
          "game:block/dirt",
          "game:block/dirt",
          "game:walk/grass"
        ),
        _ => null,
      };
    if (set is not { } sounds)
      return this;
    if (replaceOtherClasses)
      DropOtherClasses(material);
    SoundIfAbsent("place", sounds.Place);
    SoundIfAbsent("break", sounds.Break);
    SoundIfAbsent("hit", sounds.Hit);
    SoundIfAbsent("walk", sounds.Walk);
    return this;
  }

  // Removes the plain sounds and the byTool entries of another class.
  private void DropOtherClasses(string material) {
    if (_root["sounds"] is not JObject sounds)
      return;
    var allowed = SoundClass(material);
    foreach (string type in new[] { "place", "break", "hit", "walk" })
      if ((string?)sounds[type] is { } own && IsOtherClass(own, allowed, false))
        sounds.Remove(type);
    if (sounds["byTool"] is not JObject tools)
      return;
    foreach (var tool in tools.Properties().ToList())
      if (
        tool.Value is JObject entry
        && (
          IsOtherClass((string?)entry["hit"], allowed, tool.Name == "Pickaxe")
          || IsOtherClass(
            (string?)entry["break"],
            allowed,
            tool.Name == "Pickaxe"
          )
        )
      )
        tool.Remove();
    if (!tools.HasValues)
      sounds.Remove("byTool");
  }

  private static bool IsOtherClass(
    string? assetPath,
    string[] allowed,
    bool pickaxe
  ) {
    if (assetPath == null)
      return false;
    string path = assetPath.StartsWith("game:") ? assetPath[5..] : assetPath;
    if (
      pickaxe
      && allowed.Contains("rock-pickaxe")
      && path.StartsWith("block/rock-")
    )
      return false;
    if (allowed.Any(path.StartsWith))
      return false;
    return AllClasses.Any(path.StartsWith);
  }

  private static readonly string[] AllClasses =
  [
    "block/chute",
    "block/anvil",
    "block/metal",
    "walk/metal",
    "block/ceramic",
    "block/rock-",
    "block/stone",
    "block/loosestone",
    "block/planks",
    "walk/wood",
    "block/gravel",
    "block/loosegravel",
    "block/sand",
    "walk/sand",
    "block/dirt",
    "walk/grass",
    "walk/stone",
    "walk/gravel",
  ];

  private static string[] SoundClass(string material) =>
    material switch {
      "Metal" =>
      [
        "block/chute",
        "block/anvil",
        "block/metal",
        "walk/metal",
        "walk/stone",
      ],
      "Ceramic" => ["block/ceramic", "walk/stone", "rock-pickaxe"],
      "Brick" =>
      [
        "block/ceramicplace",
        "block/rock-",
        "block/stone",
        "block/loosestone",
        "walk/stone",
      ],
      "Stone" or "Ore" =>
      [
        "block/rock-",
        "block/stone",
        "block/loosestone",
        "walk/stone",
      ],
      "Wood" => ["block/planks", "walk/wood"],
      "Gravel" =>
      [
        "block/gravel",
        "block/loosegravel",
        "block/loosestone",
        "walk/gravel",
      ],
      "Sand" => ["block/sand", "walk/sand"],
      "Soil" => ["block/dirt", "walk/grass"],
      _ => [],
    };

  private void SoundIfAbsent(string type, string? assetPath) {
    if (assetPath == null)
      return;
    if (_root["sounds"] is JObject sounds) {
      if (sounds.ContainsKey(type) || sounds.ContainsKey(type + "ByType"))
        return;
    }
    Sound(type, assetPath);
  }

  /// <summary>Adds a per-tool hit/break sound override under <c>sounds.byTool.{tool}</c>.</summary>
  public ExBlockDef SoundByTool(EnumTool tool, string hit, string breakSound) {
    var byTool = Nested("sounds");
    if (byTool["byTool"] is not JObject tools) {
      tools = new JObject();
      byTool["byTool"] = tools;
    }
    tools[tool.ToString()] = new JObject {
      ["hit"] = hit,
      ["break"] = breakSound,
    };
    return this;
  }

  /// <summary>Adds a per-variant sound override under <c>sounds.{type}ByType</c>
  /// (accumulates).</summary>
  public ExBlockDef SoundByType(string type, string wildcard, string assetPath) {
    JObject sounds = Nested("sounds");
    string key = type + "ByType";
    if (sounds[key] is not JObject map) {
      map = new JObject();
      sounds[key] = map;
    }
    map[wildcard] = assetPath;
    return this;
  }

  /// <summary>Adds a <c>creativeinventory.{tab}</c> selector list (accumulates across calls).</summary>
  public ExBlockDef CreativeTab(string tab, params string[] selectors) {
    Nested("creativeinventory")[tab] = new JArray(selectors);
    return this;
  }

  /// <summary>Adds the block to both the <c>general</c> tab and this def's own mod tab with the
  /// same <paramref name="selectors"/>.</summary>
  public ExBlockDef CreativeCommon(params string[] selectors) =>
    CreativeTab("general", selectors).CreativeTab(_domain, selectors);

  /// <summary>Moves the selector list of <c>creativeinventory.{from}</c> to <paramref name="to"/>,
  /// appending to a list already there. Does nothing when <paramref name="from"/> is absent or
  /// equals <paramref name="to"/>; the other tabs are untouched.</summary>
  public ExBlockDef MoveCreativeTab(string from, string to) {
    if (
      from != to
      && _root["creativeinventory"] is JObject tabs
      && tabs[from] is JArray moved
    ) {
      tabs.Remove(from);
      if (tabs[to] is JArray existing)
        foreach (JToken selector in moved)
          existing.Add(selector);
      else
        tabs[to] = moved;
    }
    return this;
  }

  #endregion

  #region Variant groups + *ByType maps

  /// <summary>Appends a <c>variantgroups</c> entry with explicit <paramref name="states"/>. Order
  /// is preserved.</summary>
  public ExBlockDef VariantGroup(string code, params string[] states) {
    NestedArray("variantgroups")
      .Add(new JObject { ["code"] = code, ["states"] = new JArray(states) });
    return this;
  }

  /// <summary>Appends a <c>variantgroups</c> entry sourced from a worldproperty.</summary>
  public ExBlockDef VariantGroupFromProperties(
    string code,
    string propertiesPath
  ) {
    NestedArray("variantgroups")
      .Add(
        new JObject { ["code"] = code, ["loadFromProperties"] = propertiesPath }
      );
    return this;
  }

  /// <summary>Appends a codeless <c>variantgroups</c> entry sourced from a worldproperty, with no
  /// <c>code</c>.</summary>
  public ExBlockDef VariantGroupFromProperties(string propertiesPath) {
    NestedArray("variantgroups")
      .Add(new JObject { ["loadFromProperties"] = propertiesPath });
    return this;
  }

  /// <summary>Declares the <c>side</c> variant group as an explicit four-state letter list. The
  /// states must be explicit.</summary>
  public ExBlockDef SideVariant() => VariantGroup("side", HorizontalSides);

  /// <summary>Declares this block's orientation as the network's to pick, via the
  /// <c>ExOrientable</c> behaviour in <c>network</c> mode. Call it after the orientation variant
  /// group.</summary>
  /// <exception cref="InvalidOperationException">The declared states set-equal no scheme in
  /// <see cref="ExOrientations.All"/>.</exception>
  public ExBlockDef NetworkOriented() {
    string[] states = VariantStates(
      Blocks.BlockBehaviorExOrientable.OrientationVariant
    );
    ExOrientationScheme scheme =
      ExOrientations.Resolve(states)
      ?? throw new InvalidOperationException(
        $"{_domain}:{_code} declares orientation states [{string.Join(",", states)}], which "
          + "set-equal no scheme in ExOrientations.All. Declare the group before NetworkOriented(), "
          + "and declare the scheme in ExOrientations if the set is genuinely new."
      );

    return Behavior(
      "ExOrientable",
      new { mode = "network", scheme = scheme.Name }
    );
  }

  /// <summary>Declares this block as placed only by hand assembly: writes <c>attributes.handAssembly</c>, puts the <c>HandAssembly</c> behaviour first among the block's behaviours so it runs ahead of any behaviour that places the block, and adds <see cref="Assembling.BEBehaviorAssembled"/> to the block entity. A def with no <c>entityClass</c> gets <see cref="Assembling.BlockEntityAssembled"/> to carry it. Call it after <see cref="EntityClass(string)"/>.</summary>
  /// <param name="tool">Item code of the tool held in the off hand, wildcards allowed.</param>
  /// <param name="fastener">Item code of the fastener a joint spends.</param>
  /// <param name="perJoint">Count of <paramref name="fastener"/> items one joint spends, at least 1.</param>
  /// <param name="cap">Item code of the cap held in the main hand, with the tool in the off hand, to close an open crossing of the part, wildcards allowed; null, the default, when the part takes no cap.</param>
  /// <param name="perFit">Count of <paramref name="fastener"/> items one fit onto the placed part spends, 0 by default.</param>
  /// <param name="takeOff">Item code of the tool held in the main hand to take a part off, wildcards allowed; null, the default, for <paramref name="tool"/>.</param>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="perJoint"/> is below 1 or <paramref name="perFit"/> is negative.</exception>
  public ExBlockDef HandAssembly(
    string tool,
    string fastener,
    int perJoint,
    string? cap = null,
    int perFit = 0,
    string? takeOff = null
  ) {
    if (perFit < 0)
      throw new ArgumentOutOfRangeException(
        nameof(perFit),
        perFit,
        "A fit spends no fewer than zero fasteners."
      );
    if (perJoint < 1)
      throw new ArgumentOutOfRangeException(
        nameof(perJoint),
        perJoint,
        "A joint spends at least one fastener."
      );

    var spec = new JObject {
      ["tool"] = tool,
      ["fastener"] = fastener,
      ["perJoint"] = perJoint,
    };
    if (cap != null)
      spec["cap"] = cap;
    if (perFit > 0)
      spec["perFit"] = perFit;
    if (takeOff != null)
      spec["takeOff"] = takeOff;
    return DeclareHandAssembly(spec);
  }

  /// <summary>Declares this block as a laid part: placed only by hand assembly with the tool in the off hand, spending the part and one use of the tool and no fastener. A laid part is never taken off, turned by a wrench or broken loose by a neighbour's change; a pickaxe breaks it and it drops itself. Writes <c>attributes.handAssembly</c> as <c>{ tool, laid: true }</c> and the same behaviour and block entity as <see cref="HandAssembly"/>. Call it after <see cref="EntityClass(string)"/>.</summary>
  /// <param name="tool">Item code of the tool held in the off hand, wildcards allowed.</param>
  public ExBlockDef HandLaid(string tool) =>
    DeclareHandAssembly(new JObject { ["tool"] = tool, ["laid"] = true });

  private ExBlockDef DeclareHandAssembly(JObject spec) {
    Attribute(Assembling.HandAssemblySpec.AttributeKey, spec);
    NestedArray("behaviors")
      .Insert(0, new JObject { ["name"] = "HandAssembly" });
    if (_root["entityClass"] == null)
      EntityClass<Assembling.BlockEntityAssembled>();
    return EntityBehavior<Assembling.BEBehaviorAssembled>();
  }

  /// <summary>Sets <c>skipVariants</c> - variant-code wildcards the loader must not expand (e.g. rock types a
  /// block doesn't ship a texture for).</summary>
  public ExBlockDef SkipVariants(params string[] wildcards) =>
    Set("skipVariants", new JArray(wildcards));

  /// <summary>Maps a variant wildcard (e.g. <c>*-straight-we-*</c>) to a base shape reference, with
  /// optional axis rotations, under <c>shapebytype</c> (expansion stays in vanilla).</summary>
  public ExBlockDef ShapeByType(
    string wildcard,
    string baseShape,
    int? rotateX = null,
    int? rotateY = null,
    int? rotateZ = null
  ) {
    var shape = new JObject { ["base"] = baseShape };
    if (rotateX.HasValue)
      shape["rotateX"] = rotateX.Value;
    if (rotateY.HasValue)
      shape["rotateY"] = rotateY.Value;
    if (rotateZ.HasValue)
      shape["rotateZ"] = rotateZ.Value;
    Nested("shapebytype")[wildcard] = shape;
    return this;
  }

  /// <summary>Maps a variant wildcard to a texture key -&gt; base reference under
  /// <c>texturesByType</c> (accumulates keys per wildcard).</summary>
  public ExBlockDef TextureByType(
    string wildcard,
    string textureKey,
    string baseTexture,
    params string[] overlays
  ) {
    var byType = Nested("texturesByType");
    if (byType[wildcard] is not JObject entry) {
      entry = new JObject();
      byType[wildcard] = entry;
    }
    var texture = new JObject { ["base"] = baseTexture };
    if (overlays.Length > 0)
      texture["overlays"] = new JArray(overlays);
    entry[textureKey] = texture;
    return this;
  }

  #endregion

  #region Behaviors

  /// <summary>Appends a block behavior by its registered name (a vanilla behavior, e.g.
  /// <c>"Lockable"</c>).</summary>
  public ExBlockDef Behavior(string name) {
    NestedArray("behaviors").Add(new JObject { ["name"] = name });
    return this;
  }

  /// <summary>Appends a block behavior carrying a <c>properties</c> blob.</summary>
  public ExBlockDef Behavior(string name, object properties) {
    NestedArray("behaviors")
      .Add(
        new JObject {
          ["name"] = name,
          ["properties"] =
            properties as JToken ?? JToken.FromObject(properties),
        }
      );
    return this;
  }

  /// <summary>Appends a block behavior by type, resolved to <typeparamref name="T"/>'s registered
  /// <c>{modid}.{ClassName}</c> key.</summary>
  public ExBlockDef Behavior<T>()
    where T : BlockBehavior =>
    Behavior(EntityRegistry.KeyFor(_domain, typeof(T)));

  /// <summary>Appends a block-entity behavior by its registered name (a vanilla behavior, e.g.
  /// <c>"Animatable"</c>).</summary>
  public ExBlockDef EntityBehavior(string name) {
    NestedArray("entityBehaviors").Add(new JObject { ["name"] = name });
    return this;
  }

  /// <summary>Appends a block-entity behavior carrying a <c>properties</c> blob. Prefer
  /// <see cref="Construction"/> for the RCC behavior.</summary>
  public ExBlockDef EntityBehavior(string name, JObject properties) {
    NestedArray("entityBehaviors")
      .Add(new JObject { ["name"] = name, ["properties"] = properties });
    return this;
  }

  /// <summary>Appends a block-entity behavior by type, resolved to <typeparamref name="T"/>'s
  /// registered key. Safe across assemblies.</summary>
  public ExBlockDef EntityBehavior<T>()
    where T : BlockEntityBehavior =>
    EntityBehavior(EntityRegistry.KeyFor(_domain, typeof(T)));

  /// <summary>Appends a block-entity behavior by type, carrying a <c>properties</c> blob.</summary>
  public ExBlockDef EntityBehavior<T>(JObject properties)
    where T : BlockEntityBehavior =>
    EntityBehavior(EntityRegistry.KeyFor(_domain, typeof(T)), properties);

  #endregion

  #region Physics / collision / render

  /// <summary>Appends a <c>collisionboxes</c> cuboid (0..1 block-local coordinates).</summary>
  public ExBlockDef CollisionBox(
    float x1,
    float y1,
    float z1,
    float x2,
    float y2,
    float z2
  ) {
    NestedArray("collisionboxes").Add(Box(x1, y1, z1, x2, y2, z2));
    return this;
  }

  /// <summary>Appends a <c>selectionboxes</c> cuboid (0..1 block-local coordinates).</summary>
  public ExBlockDef SelectionBox(
    float x1,
    float y1,
    float z1,
    float x2,
    float y2,
    float z2
  ) {
    NestedArray("selectionboxes").Add(Box(x1, y1, z1, x2, y2, z2));
    return this;
  }

  /// <summary>Sets the single <c>collisionbox</c> object (one cuboid) rather than the
  /// <c>collisionboxes</c> array.</summary>
  public ExBlockDef SingleCollisionBox(
    float x1,
    float y1,
    float z1,
    float x2,
    float y2,
    float z2
  ) => Set("collisionbox", Box(x1, y1, z1, x2, y2, z2));

  /// <summary>Sets the single <c>selectionbox</c> object (one cuboid) rather than the
  /// <c>selectionboxes</c> array.</summary>
  public ExBlockDef SingleSelectionBox(
    float x1,
    float y1,
    float z1,
    float x2,
    float y2,
    float z2
  ) => Set("selectionbox", Box(x1, y1, z1, x2, y2, z2));

  /// <summary>Sets <c>sidesolid</c> for all faces at once (<c>{ "all": value }</c>).</summary>
  public ExBlockDef SideSolid(bool all) =>
    Set("sidesolid", new JObject { ["all"] = all });

  /// <summary>Sets <c>sidesolid</c> from a per-face POCO (<c>{ all, up, down, north, ... }</c>).</summary>
  public ExBlockDef SideSolid(object faces) =>
    Set("sidesolid", faces as JToken ?? JToken.FromObject(faces));

  /// <summary>Sets <c>sideopaque</c> for all faces at once (<c>{ "all": value }</c>).</summary>
  public ExBlockDef SideOpaque(bool all) =>
    Set("sideopaque", new JObject { ["all"] = all });

  /// <summary>Sets <c>sideopaque</c> from a per-face POCO (<c>{ all, down, ... }</c>).</summary>
  public ExBlockDef SideOpaque(object faces) =>
    Set("sideopaque", faces as JToken ?? JToken.FromObject(faces));

  /// <summary>Sets <c>sideAo</c> (ambient-occlusion contribution) for all faces at once.</summary>
  public ExBlockDef SideAo(bool all) =>
    Set("sideAo", new JObject { ["all"] = all });

  /// <summary>Sets <c>emitSideAo</c> (whether the block casts ambient occlusion onto neighbours)
  /// for all faces at once. Distinct from <see cref="SideAo"/>.</summary>
  public ExBlockDef EmitSideAo(bool all) =>
    Set("emitSideAo", new JObject { ["all"] = all });

  /// <summary>Sets <c>renderpass</c> (e.g. <c>"OpaqueNoCull"</c>).</summary>
  public ExBlockDef RenderPass(string pass) => Set("renderpass", pass);

  /// <summary>Sets <c>renderpass</c> from the enum (type-safe).</summary>
  public ExBlockDef RenderPass(EnumChunkRenderPass pass) =>
    RenderPass(pass.ToString());

  /// <summary>Sets <c>faceCullMode</c> (e.g. <c>"NeverCull"</c>).</summary>
  public ExBlockDef FaceCullMode(string mode) => Set("faceCullMode", mode);

  /// <summary>Sets <c>faceCullMode</c> from the enum (type-safe).</summary>
  public ExBlockDef FaceCullMode(EnumFaceCullMode mode) =>
    FaceCullMode(mode.ToString());

  /// <summary>Sets <c>drawtype</c> (e.g. <c>"json"</c> for a shape-driven block, or <c>"empty"</c>).</summary>
  public ExBlockDef DrawType(string drawType) => Set("drawtype", drawType);

  /// <summary>Sets <c>drawtype</c> from the enum (type-safe).</summary>
  public ExBlockDef DrawType(EnumDrawType drawType) =>
    DrawType(drawType.ToString());

  /// <summary>Sets <c>lightAbsorption</c>.</summary>
  public ExBlockDef LightAbsorption(int absorption) =>
    Set("lightAbsorption", absorption);

  /// <summary>Marks the block non-solid and non-opaque on all faces.</summary>
  public ExBlockDef NonSolid() => SideSolid(false).SideOpaque(false);

  /// <summary>Solid but non-opaque on all faces.</summary>
  public ExBlockDef SolidNonOpaque() => SideSolid(true).SideOpaque(false);

  private static JObject Box(
    float x1,
    float y1,
    float z1,
    float x2,
    float y2,
    float z2
  ) =>
    new() {
      ["x1"] = x1,
      ["y1"] = y1,
      ["z1"] = z1,
      ["x2"] = x2,
      ["y2"] = y2,
      ["z2"] = z2,
    };

  #endregion

  #region Arbitrary attributes + escape hatch

  /// <summary>Sets an arbitrary <c>attributes.{key}</c> entry from a POCO/anonymous
  /// object/token/collection.</summary>
  public ExBlockDef Attribute(string key, object value) {
    Nested("attributes")[key] = value as JToken ?? JToken.FromObject(value);
    return this;
  }

  /// <summary>Sets <c>attributes.itemViews</c>, which the load pass and <see cref="ItemViews"/> read.</summary>
  /// <param name="kind">Cube, Partial, Multicell or None, written as its lower-case name; <see cref="ItemViewKind.None"/>
  /// keeps the game's defaults.</param>
  /// <param name="guiRotation">The slot rotation in degrees about x, y and z, or null for the game's; a partial or
  /// multicell block's slot scale is computed for it. The hand and ground views are unchanged, and an authored
  /// <see cref="GuiTransform(object)"/> still wins.</param>
  /// <exception cref="ArgumentException"><paramref name="kind"/> is an item kind; the load pass would leave the
  /// block at the game's views without a warning.</exception>
  public ExBlockDef Views(ItemViewKind kind, Vec3d? guiRotation = null) {
    if (
      kind
      is not (
        ItemViewKind.None
        or ItemViewKind.Cube
        or ItemViewKind.Partial
        or ItemViewKind.Multicell
      )
    )
      throw new ArgumentException(
        $"Views(kind) takes a block kind (Cube, Partial, Multicell or None), not {kind}.",
        nameof(kind)
      );
    var views = new JObject { ["kind"] = kind.ToString().ToLowerInvariant() };
    if (guiRotation != null)
      views["guiRotation"] = new JArray(
        guiRotation.X,
        guiRotation.Y,
        guiRotation.Z
      );
    if (Nested("attributes")["itemViews"]?["held"] is { } held)
      views["held"] = held;
    return Attribute("itemViews", views);
  }

  /// <summary>Sets <c>attributes.itemViews.held</c> to <c>hidden</c>: the block shows nothing in either hand and the
  /// player's arms take the empty-hand pose, while its slot and ground views stay those of its kind. The other
  /// <c>itemViews</c> entries are kept, whichever call comes first.</summary>
  public ExBlockDef HiddenInHand() {
    var views = Nested("attributes")["itemViews"] as JObject ?? new JObject();
    views["held"] = CollectibleViews.HiddenHoldName;
    return Attribute("itemViews", views);
  }

  /// <summary>Merges every property of a POCO/anonymous object into <c>attributes</c> at once.
  /// Later calls overwrite by key.</summary>
  public ExBlockDef Attributes(object poco) {
    JObject source =
      poco as JObject
      ?? JToken.FromObject(poco) as JObject
      ?? throw new ArgumentException(
        "Attributes(poco) needs an object with named properties.",
        nameof(poco)
      );
    JObject attributes = Nested("attributes");
    foreach (JProperty property in source.Properties())
      attributes[property.Name] = property.Value;
    return this;
  }

  /// <summary>Sets <c>attributes.handbook.groupBy</c>, the handbook variant grouping. Keeps the
  /// other <c>attributes.handbook</c> keys, so it and <see cref="HandbookPage"/> work in either
  /// order.</summary>
  public ExBlockDef Handbook(params string[] groupBy) {
    JObject attributes = Nested("attributes");
    JObject handbook = attributes["handbook"] as JObject ?? new JObject();
    handbook["groupBy"] = new JArray(groupBy);
    attributes["handbook"] = handbook;
    return this;
  }

  /// <summary>Sets <c>attributes.handbook.page</c>, the code of the handbook text page that guides
  /// this block; the block's handbook page links it when a text page of that code is loaded.
  /// Keeps the other <c>attributes.handbook</c> keys.</summary>
  /// <param name="pageCode">The <c>pageCode</c> of a <c>config/handbook</c> text page.</param>
  public ExBlockDef HandbookPage(string pageCode) {
    JObject attributes = Nested("attributes");
    JObject handbook = attributes["handbook"] as JObject ?? new JObject();
    handbook["page"] = pageCode;
    attributes["handbook"] = handbook;
    return this;
  }

  /// <summary>Sets <c>attributes.handbook.exclude</c>, hiding the block from the survival
  /// handbook.</summary>
  public ExBlockDef HandbookExclude() {
    JObject attributes = Nested("attributes");
    JObject handbook = attributes["handbook"] as JObject ?? new JObject();
    handbook["exclude"] = true;
    attributes["handbook"] = handbook;
    return this;
  }

  /// <summary>Sets <c>attributes.fillerOffsets</c>, the mega-block's invisible per-cell collision
  /// reservation. Validated: no duplicate cell, none at the principal origin.</summary>
  public ExBlockDef FillerOffsets(IEnumerable<FillerCellSpec> cells) {
    Nested("attributes")["fillerOffsets"] = SerializeFillerCells(cells);
    return this;
  }

  /// <summary>Per-type footprint: sets <c>attributesByType.{typeWildcard}.fillerOffsets</c>.
  /// Accumulates; call once per type wildcard.</summary>
  public ExBlockDef FillerOffsetsByType(
    string typeWildcard,
    IEnumerable<FillerCellSpec> cells
  ) {
    ByType(typeWildcard)["fillerOffsets"] = SerializeFillerCells(cells);
    return this;
  }

  /// <summary>Sets <c>attributes.layout</c>: the block's cells, boxes, controls and stage elements stand in
  /// the layout file it names (<see cref="BlockLayouts"/>).</summary>
  /// <remarks>Beside it the definition sets no <see cref="PrincipalCell"/>, <see cref="Controls"/> or stage
  /// element, names every construction stage (<see cref="ConstructionStages.Stage(string, Action{ConstructionStage})"/>), and
  /// gives <see cref="FillerOffsets"/> only the cells that attach, host a behaviour or carry a port, with no
  /// box. Anything else fails the block's layout at load.</remarks>
  /// <param name="reference"><c>domain:group/name</c> for the asset
  /// <c>domain:layouts/group/name.json</c>.</param>
  /// <exception cref="LayoutException">The reference is of another form.</exception>
  public ExBlockDef Layout(string reference) {
    LayoutLoader.Locate(reference);
    Nested("attributes")["layout"] = reference;
    return this;
  }

  /// <summary>Per-type layout: sets <c>attributesByType.{typeWildcard}.layout</c>, as
  /// <see cref="Layout"/>. Accumulates; call once per type wildcard.</summary>
  /// <exception cref="LayoutException">The reference is of another form.</exception>
  public ExBlockDef LayoutByType(string typeWildcard, string reference) {
    LayoutLoader.Locate(reference);
    ByType(typeWildcard)["layout"] = reference;
    return this;
  }

  /// <summary>Sets <c>attributes.principalCell</c>, the boxes of the principal's own cell: the keys of a
  /// <c>fillerOffsets</c> row without offset, behaviours or ports. A def with a principal cell has no
  /// top-level <c>collisionboxes</c> or <c>selectionboxes</c>.</summary>
  public ExBlockDef PrincipalCell(CellBoxes boxes) {
    Nested("attributes")["principalCell"] = PrincipalRow(boxes);
    return this;
  }

  /// <summary>Per-type principal cell: sets <c>attributesByType.{typeWildcard}.principalCell</c>.
  /// Accumulates; call once per type wildcard.</summary>
  public ExBlockDef PrincipalCellByType(string typeWildcard, CellBoxes boxes) {
    ByType(typeWildcard)["principalCell"] = PrincipalRow(boxes);
    return this;
  }

  /// <summary>Sets <c>attributes.controls</c>, the block's control table (id, kind, alsoIds, stage). A
  /// tracked control also writes <c>track</c>: <c>{"rest": box, "clips": {"clip": [{"frame": f, "box": box}]}}</c>,
  /// each box the corners <c>x1..z2</c> in voxels of the north frame from the principal cell's min corner.</summary>
  public ExBlockDef Controls(params BlockControl[] controls) {
    Nested("attributes")["controls"] = ControlRows(controls);
    return this;
  }

  /// <summary>Per-type control table: sets <c>attributesByType.{typeWildcard}.controls</c>.
  /// Accumulates; call once per type wildcard.</summary>
  public ExBlockDef ControlsByType(
    string typeWildcard,
    params BlockControl[] controls
  ) {
    ByType(typeWildcard)["controls"] = ControlRows(controls);
    return this;
  }

  private static JObject PrincipalRow(CellBoxes boxes) {
    var row = new JObject();
    boxes.WriteTo(row);
    return row;
  }

  internal static JArray ControlRows(IEnumerable<BlockControl> controls) =>
    new(
      controls.Select(c => {
        var row = new JObject {
          ["id"] = c.Id,
          ["kind"] = c.Kind,
          ["alsoIds"] = new JArray(c.AlsoIds),
          ["stage"] = c.Stage,
        };
        if (c.Track != null)
          row["track"] = TrackRow(c.Track);
        return row;
      })
    );

  private static JObject TrackRow(ControlTrack track) {
    var clips = new JObject();
    foreach ((string clip, ControlTrackKey[] keys) in track.Clips)
      clips[clip] = new JArray(
        keys.Select(k => new JObject {
          ["frame"] = k.Frame,
          ["box"] = Corners(k.Box),
        })
      );
    return new JObject { ["rest"] = Corners(track.Rest), ["clips"] = clips };
  }

  // Returns the attributesByType object of one type wildcard, creating it if absent.
  private JObject ByType(string typeWildcard) {
    if (_root["attributesByType"] is not JObject byType) {
      byType = new JObject();
      _root["attributesByType"] = byType;
    }
    if (byType[typeWildcard] is not JObject attrs) {
      attrs = new JObject();
      byType[typeWildcard] = attrs;
    }
    return attrs;
  }

  /// <summary>Shared with <see cref="ExpandedLib.Structures.JsonMultiblockLayout"/>.</summary>
  internal static JArray SerializeFillerCells(IEnumerable<FillerCellSpec> cells) {
    var list = cells as IReadOnlyList<FillerCellSpec> ?? cells.ToArray();
    StructureFootprint.Validate(list);

    var array = new JArray();
    foreach (FillerCellSpec cell in list) {
      var entry = new JObject {
        ["x"] = cell.X,
        ["y"] = cell.Y,
        ["z"] = cell.Z,
      };
      if (cell.Behaviors is { Count: > 0 }) {
        var behaviors = new JArray();
        foreach (FillerBehaviorSpec b in cell.Behaviors) {
          var behavior = new JObject { ["code"] = b.Code };
          if (b.Face != null)
            behavior["face"] = b.Face;
          if (b.Properties != null)
            behavior["properties"] = JToken.FromObject(b.Properties);
          behaviors.Add(behavior);
        }
        entry["behaviors"] = behaviors;
      }
      new CellBoxes(
        cell.CollisionBoxes?.ToArray(),
        cell.SelectionBoxes?.ToArray(),
        cell.Controls,
        cell.Doors
      ) {
        CollisionStages = cell.CollisionStages?.ToArray(),
        SelectionStages = cell.SelectionStages?.ToArray(),
        Reaches = cell.Reaches,
      }.WriteTo(entry);
      if (cell.AllowAttach)
        entry["allowAttach"] = true;
      if (cell.AttachFaces != null)
        entry["attachFaces"] = cell.AttachFaces;
      if (cell.PortFace != null)
        entry["portFace"] = cell.PortFace;
      if (cell.PortNetworkType != null)
        entry["portNetwork"] = cell.PortNetworkType;
      array.Add(entry);
    }
    return array;
  }

  // Just the two corners, in vanilla's own lowercase spelling.
  internal static JObject Corners(Cuboidf box) =>
    new() {
      ["x1"] = box.X1,
      ["y1"] = box.Y1,
      ["z1"] = box.Z1,
      ["x2"] = box.X2,
      ["y2"] = box.Y2,
      ["z2"] = box.Z2,
    };

  /// <summary>Appends the exlib right-click construction behavior, its staged material/shape
  /// table authored through a typed builder.</summary>
  public ExBlockDef Construction(Action<ConstructionStages> configure) {
    var stages = new ConstructionStages();
    configure(stages);
    return EntityBehavior(nameof(ExRightClickConstructable), stages.Build());
  }

  /// <summary>Sets <c>attributes.multiblockStructure</c> from a typed builder. See
  /// <see cref="MultiblockBuilder"/>.</summary>
  public ExBlockDef Multiblock(Action<MultiblockBuilder> configure) {
    var structure = new MultiblockBuilder();
    configure(structure);
    Nested("attributes")["multiblockStructure"] = structure.Build();
    return this;
  }

  /// <summary>Sets <c>attributes.multiblockStructure</c> from an ASCII layer diagram. See
  /// <see cref="MultiblockLayoutBuilder"/>.</summary>
  public ExBlockDef MultiblockLayout(Action<MultiblockLayoutBuilder> configure) {
    var layout = new MultiblockLayoutBuilder();
    configure(layout);
    Nested("attributes")["multiblockStructure"] = layout.Build();
    // Oriented legends ride in a sibling attribute: multiblockStructure must stay vanilla's schema.
    if (layout.BuildFacings() is JObject facings)
      Nested("attributes")["multiblockFacings"] = facings;
    // Cell roles and connector demands ride in siblings for the same reason.
    if (layout.BuildRoles() is JObject roles)
      Nested("attributes")["multiblockRoles"] = roles;
    if (layout.BuildConnectors() is JObject connectors)
      Nested("attributes")["multiblockConnectors"] = connectors;
    if (layout.BuildFreeTurns() is JArray freeTurns)
      Nested("attributes")["multiblockFreeTurns"] = freeTurns;
    return this;
  }

  /// <summary>Sets the top-level <c>combustibleProps</c> from a POCO/anonymous object. Lives at
  /// the block root, not under <c>attributes</c>.</summary>
  public ExBlockDef CombustibleProps(object props) =>
    Set("combustibleProps", props as JToken ?? JToken.FromObject(props));

  /// <summary>Adds a <c>{wildcard: value}</c> entry to a <c>{key}ByType</c> map under
  /// <c>attributes</c> (accumulates across calls).</summary>
  public ExBlockDef AttributeByType(string key, string wildcard, object value) {
    JObject attrs = Nested("attributes");
    if (attrs[key] is not JObject map) {
      map = new JObject();
      attrs[key] = map;
    }
    map[wildcard] = value as JToken ?? JToken.FromObject(value);
    return this;
  }

  /// <summary>Declares a clip action in <c>attributes.clipActions</c>, appending to the actions
  /// already declared.</summary>
  /// <param name="action">The action; see <see cref="Blocks.ClipAction"/>.</param>
  /// <returns>This definition.</returns>
  public ExBlockDef ClipAction(ClipAction action) {
    JObject attributes = Nested("attributes");
    if (attributes["clipActions"] is not JArray actions) {
      actions = new JArray();
      attributes["clipActions"] = actions;
    }
    actions.Add(action.ToJson());
    return this;
  }

  /// <summary>Declares a clip action for the variants matching <paramref name="wildcard"/>, in
  /// <c>attributesByType.{wildcard}.clipActions</c>, appending to the actions already declared for
  /// that wildcard. The game gives a variant the first wildcard it matches, so a variant takes the
  /// actions of that wildcard alone.</summary>
  /// <param name="wildcard">A variant-code wildcard, such as <c>*-slow</c>.</param>
  /// <param name="action">The action; see <see cref="Blocks.ClipAction"/>.</param>
  /// <returns>This definition.</returns>
  public ExBlockDef ClipActionByType(string wildcard, ClipAction action) {
    JObject byType = Nested("attributesByType");
    if (byType[wildcard] is not JObject attributes) {
      attributes = new JObject();
      byType[wildcard] = attributes;
    }
    if (attributes["clipActions"] is not JArray actions) {
      actions = new JArray();
      attributes["clipActions"] = actions;
    }
    actions.Add(action.ToJson());
    return this;
  }

  /// <summary>Adds a <c>{wildcard: value}</c> entry to a top-level <c>{key}ByType</c> map
  /// (accumulates).</summary>
  /// <param name="key">The map's key, ending in <c>ByType</c> (any case), e.g.
  /// <c>"combustiblePropsByType"</c>: the game resolves a map per variant only under such a key,
  /// and reads any other as one value for every variant.</param>
  /// <param name="wildcard">The variant codes the entry applies to, e.g. <c>"*-raw"</c>.</param>
  /// <param name="value">The entry's value, a <see cref="JToken"/> or an object serialised to
  /// one.</param>
  /// <returns>This definition.</returns>
  /// <exception cref="ArgumentException"><paramref name="key"/> does not end in
  /// <c>ByType</c>.</exception>
  public ExBlockDef RootKeyByType(string key, string wildcard, object value) {
    if (!key.EndsWith("ByType", StringComparison.OrdinalIgnoreCase))
      throw new ArgumentException(
        $"{key} is no ByType key; the game reads it as one value for every variant",
        nameof(key)
      );
    if (_root[key] is not JObject map) {
      map = new JObject();
      _root[key] = map;
    }
    map[wildcard] = value as JToken ?? JToken.FromObject(value);
    return this;
  }

  /// <summary>Sets an arbitrary top-level key to an arbitrary token. Read only when
  /// <paramref name="key"/> is a real blocktype key the object loader understands.</summary>
  public ExBlockDef RootKey(string key, JToken token) => Set(key, token);

  /// <summary>Sets an arbitrary top-level key from a POCO/anonymous object.</summary>
  public ExBlockDef RootKey(string key, object value) =>
    Set(key, value as JToken ?? JToken.FromObject(value));

  /// <summary>Obsolete name for <see cref="RootKeyByType(string, string, object)"/>.</summary>
  [Obsolete(
    "Raw writes a top-level key the game reads only when it is a real blocktype key; use RootKey, or Attribute for attributes.{key}"
  )]
  public ExBlockDef RawByType(string key, string wildcard, object value) =>
    RootKeyByType(key, wildcard, value);

  /// <summary>Obsolete name for <see cref="RootKey(string, JToken)"/>.</summary>
  [Obsolete(
    "Raw writes a top-level key the game reads only when it is a real blocktype key; use RootKey, or Attribute for attributes.{key}"
  )]
  public ExBlockDef Raw(string key, JToken token) => RootKey(key, token);

  /// <summary>Obsolete name for <see cref="RootKey(string, object)"/>.</summary>
  [Obsolete(
    "Raw writes a top-level key the game reads only when it is a real blocktype key; use RootKey, or Attribute for attributes.{key}"
  )]
  public ExBlockDef Raw(string key, object value) => RootKey(key, value);

  #endregion

  /// <summary>The release the whole def belongs to, or null when it ships always.</summary>
  public string? ReleaseName { get; private set; }

  /// <summary>The variants of this def that belong to a release, in the order they were marked.</summary>
  public IReadOnlyList<ExVariantRelease> VariantReleases => _variantReleases;

  /// <summary>Marks the whole def as belonging to <paramref name="release"/>; it is withheld when its
  /// domain ships an earlier release (<see cref="ExReleases"/>).</summary>
  /// <param name="release">A release the domain's order names; one it does not is logged and ships.</param>
  public ExBlockDef Release(string release) {
    ReleaseName = release;
    ExReleases.Touch();
    return this;
  }

  /// <summary>Marks the codes of this def matching <paramref name="wildcards"/> as belonging to
  /// <paramref name="release"/>; a withheld one is added to <c>skipVariants</c> and listed in
  /// <see cref="ExReleases.WithheldCodes"/>.</summary>
  /// <param name="release">A release the domain's order names.</param>
  /// <param name="wildcards">Variant-code wildcards as vanilla's <c>skipVariants</c> matches them,
  /// <c>domain:</c> optional.</param>
  public ExBlockDef ReleaseVariants(string release, params string[] wildcards) {
    _variantReleases.Add(new ExVariantRelease(release, wildcards));
    ExReleases.Touch();
    return this;
  }

  internal IEnumerable<string> ExpandedCodes() =>
    ExReleases.Expand(_domain, _code, _root);

  /// <summary>The explicit states of a variant group by its code. Empty when the group is absent
  /// or sourced from a worldproperty.</summary>
  public string[] VariantStates(string groupCode) {
    if (_root["variantgroups"] is not JArray groups)
      return [];
    foreach (JToken g in groups)
      if ((string?)g["code"] == groupCode && g["states"] is JArray states)
        return states.Select(s => (string)s!).ToArray();
    return [];
  }

  /// <summary>The built blocktype JSON (a defensive clone, safe to mutate/serialize).</summary>
  public JObject ToJson() {
    var json = (JObject)_root.DeepClone();
    ShapeEntries.SpreadSelectiveElements(json);
    ExReleases.MergeSkips(
      json,
      _domain,
      _domain + ":" + _code,
      _variantReleases
    );
    return json;
  }

  // Explicit implementation: an implicit one cannot covary the return type to JObject.
  JToken IExDef.ToJson() => ToJson();

  private ExBlockDef Set(string key, JToken value) {
    _root[key] = value;
    return this;
  }

  // Returns the JObject at `key`, creating it if absent.
  private JObject Nested(string key) {
    if (_root[key] is not JObject obj) {
      obj = new JObject();
      _root[key] = obj;
    }
    return obj;
  }

  // Returns the single `shape` object, creating it if absent.
  private JObject NestedShape() => Nested("shape");

  // Returns the JArray at `key`, creating it if absent.
  private JArray NestedArray(string key) {
    if (_root[key] is not JArray arr) {
      arr = new JArray();
      _root[key] = arr;
    }
    return arr;
  }
}
