using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Definitions;

/// <summary>Typed builder for the <c>ExRightClickConstructable</c> behavior's <c>stages</c> table.</summary>
public sealed class ConstructionStages {
  private readonly JArray _stages = new();
  private readonly HashSet<string> _stored = new(StringComparer.Ordinal);
  private readonly List<string> _placed = [];
  private float? _brokenDropsRatio;
  private string[]? _brokenDropsLost;
  private bool? _gatesProduction;
  private JObject? _paidTextures;

  /// <summary>Appends one build stage configured through <paramref name="configure"/>. Stage order
  /// is the build order.</summary>
  /// <remarks>The stage's <see cref="ConstructionStage.RequireMetalPlate"/>,
  /// <see cref="ConstructionStage.RequireMetalRod"/> and
  /// <see cref="ConstructionStage.RequireMetalNails"/> take the metal an earlier paid stage stored,
  /// so the first paid stage asking for metal picks the construction's one metal.</remarks>
  public ConstructionStages Stage(Action<ConstructionStage> configure) {
    var stage = new ConstructionStage(
      _stages.Count == 0 ? [] : [.. _stored],
      _stages.Count
    );
    configure(stage);
    JObject built = stage.Build();
    if (_stages.Count > 0 && built["requireStacks"] is JArray required)
      foreach (JToken ingredient in required)
        if (
          (string?)(ingredient["storeAs"] ?? ingredient["storeWildCard"]) is { } key
        )
          _stored.Add(key);
    _stages.Add(built);
    return this;
  }

  /// <summary>Appends one build stage under <paramref name="name"/>, by which the block's layout file refers
  /// to it: the elements it draws and the boxes that stand from it on are the layout's.</summary>
  /// <param name="name">The stage's name, unique in the construction. Written to <c>name</c>.</param>
  /// <param name="configure">Configures the stage as <see cref="Stage(Action{ConstructionStage})"/> does.</param>
  public ConstructionStages Stage(
    string name,
    Action<ConstructionStage> configure
  ) =>
    Stage(stage => {
      stage.Named(name);
      configure(stage);
    });

  /// <summary>Declares <paramref name="key"/> as a variant the placement stores through
  /// <see cref="Blocks.ExRightClickConstructable.StoreVariant"/>, so every stage may take it as
  /// <c>{key}</c> and the stage check reads it as stored before stage 1. Writes the top-level
  /// <c>placedKeys</c>.</summary>
  /// <param name="key">The stored key, such as <c>brick</c>.</param>
  public ConstructionStages PlacedKey(string key) {
    _placed.Add(key);
    _stored.Add(key);
    return this;
  }

  /// <summary>Sets the top-level <c>brokenDropsRatio</c>.</summary>
  public ConstructionStages BrokenDropsRatio(float ratio) {
    _brokenDropsRatio = ratio;
    return this;
  }

  /// <summary>Sets the top-level <c>brokenDropsLost</c>: the codes returned at the
  /// <c>brokenDropsRatio</c> when the block breaks, each a wildcard with a domain
  /// (<c>game:clay-*</c>) matched against the resolved code of a returned stack. Every other stack
  /// returns whole. A list a mod registers with <see cref="ExRccSettings.RegisterBrokenDropsLost"/>
  /// replaces this one.</summary>
  /// <param name="codes">The lost codes.</param>
  public ConstructionStages BrokenDropsLost(params string[] codes) {
    _brokenDropsLost = codes;
    return this;
  }

  /// <summary>Sets the top-level <c>gatesProduction</c>. Default <c>true</c>.</summary>
  public ConstructionStages GatesProduction(bool gates) {
    _gatesProduction = gates;
    return this;
  }

  /// <summary>Binds <paramref name="textureCode"/>, a code the block's shape draws, to
  /// <paramref name="texture"/>, the name of another texture of the block with <c>{key}</c>
  /// placeholders filled from the variants the stages stored (<c>storeWildCard</c>): the bound faces
  /// draw in the variant the player paid. Writes the top-level <c>paidTextures</c>.</summary>
  /// <remarks>A filled name the block does not list as a texture, or a key not stored yet, draws the
  /// code's own texture. A second call with the same code replaces the first.</remarks>
  /// <param name="textureCode">The texture code the shape's faces use, such as <c>common</c>.</param>
  /// <param name="texture">The block texture to draw, such as <c>common-{brick}</c>.</param>
  public ConstructionStages PaidTexture(string textureCode, string texture) {
    (_paidTextures ??= new JObject())[textureCode] = texture;
    return this;
  }

  internal JObject Build() {
    var properties = new JObject { ["stages"] = _stages };
    if (_placed.Count > 0)
      properties["placedKeys"] = new JArray(_placed);
    if (_brokenDropsRatio.HasValue)
      properties["brokenDropsRatio"] = _brokenDropsRatio.Value;
    if (_brokenDropsLost != null)
      properties["brokenDropsLost"] = new JArray(_brokenDropsLost);
    if (_gatesProduction.HasValue)
      properties["gatesProduction"] = _gatesProduction.Value;
    if (_paidTextures != null)
      properties["paidTextures"] = _paidTextures;
    return properties;
  }
}

/// <summary>One construction stage: the shape elements it adds/removes, the materials it requires and
/// optionally the tool it is worked with.</summary>
public sealed class ConstructionStage {
  private readonly JObject _stage = new();
  private readonly IReadOnlyCollection<string> _stored;
  private JArray? _requireStacks;
  private JArray? _returnStacks;
  private readonly int? _index;

  /// <summary>A stage that follows no paid stage storing a key.</summary>
  public ConstructionStage()
    : this([]) { }

  // stored: the keys (storeAs, else storeWildCard) earlier paid stages of the construction store.
  // index: the stage's place in its construction, named by an error; null for a stage built alone.
  internal ConstructionStage(
    IReadOnlyCollection<string> stored,
    int? index = null
  ) {
    _stored = stored;
    _index = index;
  }

  internal void Named(string name) => _stage["name"] = name;

  /// <summary>The shape elements this stage reveals. Sets <c>addElements</c>.</summary>
  public ConstructionStage AddElements(params string[] elements) {
    _stage["addElements"] = new JArray(elements);
    return this;
  }

  /// <summary>The shape elements this stage hides again. Sets <c>removeElements</c>.</summary>
  public ConstructionStage RemoveElements(params string[] elements) {
    _stage["removeElements"] = new JArray(elements);
    return this;
  }

  /// <summary>Makes this stage a fitting the construction can do without; see
  /// <see cref="ExConstructionStage.Optional"/>. A block whose optional stage is not its last, or is
  /// stage 0, is refused when it loads. Sets <c>optional</c>.</summary>
  public ConstructionStage Optional() {
    _stage["optional"] = true;
    return this;
  }

  /// <summary>Makes this stage the one whose payment turns the host's latched ports live; see
  /// <see cref="ExConstructionStage.OpensPorts"/>. Sets <c>opensPorts</c>.</summary>
  public ConstructionStage OpensPorts() {
    _stage["opensPorts"] = true;
    return this;
  }

  /// <summary>Gives the player <paramref name="quantity"/> of an item when this stage is built, after
  /// its requirements are taken. Sets <c>returnStacks</c>; accumulates across calls.</summary>
  /// <remarks>A stack the player's inventory cannot take falls at the block. A <c>{key}</c>
  /// placeholder in <paramref name="code"/> is filled from the variants earlier paid stages stored,
  /// and a stack whose key was never stored is not given. A creative player holding Ctrl is given
  /// nothing. The drops of a broken block leave out what the stage gave back.</remarks>
  /// <param name="code">Item code with a domain, <c>game:plank-{wood}</c> say.</param>
  /// <param name="quantity">Items given, 1 or more.</param>
  public ConstructionStage Returns(string code, int quantity) {
    var stack = new JObject {
      ["type"] = "item",
      ["code"] = code,
      ["quantity"] = quantity,
    };
    _returnStacks ??= new JArray();
    _returnStacks.Add(stack);
    _stage["returnStacks"] = _returnStacks;
    return this;
  }

  /// <summary>Makes this stage a tool stage: a click with <paramref name="tool"/> in the main hand pays
  /// it, takes the materials and wears the tool once. Sets <c>tool</c>, <c>offHandTool</c> and
  /// <c>sound</c>.</summary>
  /// <param name="tool">Item code the main-hand stack must match, wildcards allowed.</param>
  /// <param name="offHand">Item code the off-hand stack must match, wildcards allowed; null for the
  /// default, any hammer when <paramref name="tool"/> is a chisel and nothing otherwise.</param>
  /// <param name="sound">Asset path of the sound played when the stage is paid; null for the tool's
  /// default.</param>
  /// <exception cref="InvalidOperationException">The stage already names a tool.</exception>
  public ConstructionStage Tool(
    string tool,
    string? offHand = null,
    string? sound = null
  ) {
    if (_stage["tool"] != null)
      throw new InvalidOperationException(
        $"{(_index is { } at ? $"Stage {at}" : "A stage")} names one tool; "
          + $"'{(string?)_stage["tool"]}' is set and '{tool}' follows."
      );
    _stage["tool"] = tool;
    if (offHand != null)
      _stage["offHandTool"] = offHand;
    if (sound != null)
      _stage["sound"] = sound;
    return this;
  }

  /// <summary>Requires <paramref name="quantity"/> of an ingredient to advance this stage.
  /// Accumulates across calls.</summary>
  public ConstructionStage Require(
    string code,
    int quantity,
    string? name,
    string type,
    string? storeWildCard,
    string[]? allowedVariants
  ) =>
    Require(code, quantity, name, type, storeWildCard, allowedVariants, null);

  /// <summary>Requires <paramref name="quantity"/> of an ingredient to advance this stage.
  /// Accumulates across calls.</summary>
  /// <param name="storeAs">The key the variant read from the paid stack's
  /// <paramref name="storeWildCard"/> group is stored under for later <c>{key}</c> stages and
  /// drops. Needed when that group and the key differ, as when a block's own variant group has the
  /// paid item's group name; null stores it under <paramref name="storeWildCard"/>.</param>
  public ConstructionStage Require(
    string code,
    int quantity,
    string? name = null,
    string type = "item",
    string? storeWildCard = null,
    string[]? allowedVariants = null,
    string? storeAs = null
  ) {
    var ingredient = new JObject {
      ["type"] = type,
      ["code"] = code,
      ["quantity"] = quantity,
    };
    if (name != null)
      ingredient["name"] = name;
    if (allowedVariants != null)
      ingredient["allowedVariants"] = new JArray(allowedVariants);
    if (storeWildCard != null)
      ingredient["storeWildCard"] = storeWildCard;
    if (storeAs != null)
      ingredient["storeAs"] = storeAs;

    _requireStacks ??= new JArray();
    _requireStacks.Add(ingredient);
    _stage["requireStacks"] = _requireStacks;
    return this;
  }

  /// <summary>Requires <paramref name="quantity"/> of one ingredient any one of
  /// <paramref name="codes"/> pays, across item families. The paid code is stored whole under
  /// <paramref name="storeAs"/> for the refund; see <see cref="AnyOfCode"/> for the JSON
  /// form.</summary>
  /// <param name="codes">The alternatives, each with its domain; see <see cref="AnyOfCode"/>.</param>
  /// <param name="quantity">Items needed, 1 or more.</param>
  /// <param name="name">The lang key or text that names the ingredient in help and lists.</param>
  /// <param name="type"><c>item</c> or <c>block</c>, the class of every alternative.</param>
  /// <param name="storeAs">The key the paid code is stored under. A key must be stored by one
  /// stage only, so each any-of ingredient of a construction needs its own; null names it from the
  /// stage and ingredient position.</param>
  public ConstructionStage RequireAnyOf(
    string[] codes,
    int quantity,
    string? name = null,
    string type = "item",
    string? storeAs = null
  ) =>
    Require(
      AnyOfCode(codes),
      quantity,
      name,
      type,
      storeAs: storeAs ?? $"anyof{_index ?? 0}_{_requireStacks?.Count ?? 0}"
    );

  /// <summary>The ingredient <c>code</c> that matches any one of <paramref name="codes"/>: vanilla's
  /// regex form, <c>@</c> then a pattern over the whole code with its domain. A JSON ingredient
  /// writes the same <c>@(game:a|game:b-.*)</c> and carries a <c>storeAs</c>.</summary>
  /// <param name="codes">The alternatives, each <c>domain:path</c>; a <c>*</c> in a path spans any
  /// text and every other character is literal.</param>
  /// <exception cref="ArgumentException"><paramref name="codes"/> is empty.</exception>
  public static string AnyOfCode(params string[] codes) {
    if (codes.Length == 0)
      throw new ArgumentException(
        "An any-of ingredient needs a code.",
        nameof(codes)
      );
    return "@("
      + string.Join(
        "|",
        codes.Select(c => Regex.Escape(c).Replace(@"\*", ".*"))
      )
      + ")";
  }

  /// <summary>Requires iron or steel metal plate: of the metal an earlier paid stage stored, or
  /// either, storing the one paid as <c>metal</c>.</summary>
  public ConstructionStage RequireMetalPlate(string domain, int quantity) =>
    RequireMetal(domain, "metalplate-*", "metalplate", quantity);

  /// <summary>Requires iron or steel nails and strips: of the metal an earlier paid stage stored,
  /// or either, storing the one paid as <c>metal</c>.</summary>
  public ConstructionStage RequireMetalNails(string domain, int quantity) =>
    RequireMetal(domain, "metalnailsandstrips-*", "nailsandstrips", quantity);

  /// <summary>Requires rivets.</summary>
  public ConstructionStage RequireRivets(
    string domain,
    string rivetCode,
    int quantity
  ) => Require(rivetCode, quantity, $"{domain}:rcc-ingredient-rivet");

  /// <summary>Requires an iron or steel metal rod: of the metal an earlier paid stage stored, or
  /// either, storing the one paid as <c>metal</c>.</summary>
  public ConstructionStage RequireMetalRod(string domain, int quantity) =>
    RequireMetal(domain, "rod-*", "rod", quantity);

  // Vanilla keeps one value per key and refunds every storing ingredient at the last one stored.
  private ConstructionStage RequireMetal(
    string domain,
    string code,
    string kind,
    int quantity
  ) =>
    _stored.Contains(Metal)
      ? Require(
        code.Replace("*", "{" + Metal + "}"),
        quantity,
        $"{domain}:rcc-ingredient-{kind}"
      )
      : Require(
        code,
        quantity,
        $"{domain}:rcc-ingredient-{kind}",
        storeWildCard: Metal,
        allowedVariants: ["iron", "steel"]
      );

  private const string Metal = "metal";

  internal JObject Build() => _stage;
}
