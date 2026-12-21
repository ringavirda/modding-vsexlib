using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Blocks;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Structures;

/// <summary>
/// The cells, boxes, controls and stage elements of a block: from the layout file its
/// <c>attributes.layout</c> names, or from the attributes <c>fillerOffsets</c>, <c>principalCell</c> and
/// <c>controls</c> of a block that names none.
/// </summary>
/// <remarks>A layout is read once per block, on either side, from the <c>AssetsLoaded</c> phase on. Beside it
/// the definition keeps only <c>fillerOffsets</c> rows of a position and what the cell does:
/// <c>behaviors</c>, <c>allowAttach</c>, <c>attachFaces</c>, <c>portFace</c> and <c>portNetwork</c>. A block
/// whose layout fails its check logs the file and field once and then has no filler cell, principal row or
/// control: it stands on its vanilla box.</remarks>
public static class BlockLayouts {
  /// <summary>What a layout and the definition beside it give together.</summary>
  /// <param name="Asset">Null when the check failed.</param>
  /// <param name="Fillers">The rows of every cell but the principal, null for none.</param>
  /// <param name="Principal">The principal's own row, or null when the layout gives it no box.</param>
  internal sealed record Tables(
    LayoutAsset? Asset,
    JArray? Fillers,
    CellBoxes? Principal,
    IReadOnlyList<BlockControl> Controls,
    LayoutException? Failure = null
  ) {
    internal readonly JsonObject? FillerNode =
      Fillers == null ? null : new JsonObject(Fillers);
  }

  private const string Construction = nameof(ExRightClickConstructable);

  private static readonly string[] RowKeys =
  [
    "x",
    "y",
    "z",
    "behaviors",
    "allowAttach",
    "attachFaces",
    "portFace",
    "portNetwork",
  ];

  private static readonly ConditionalWeakTable<Block, Tables> Read = new();

  #region Block

  /// <summary>The layout of <paramref name="block"/>, or null when it names none or its layout
  /// failed.</summary>
  public static LayoutAsset? Of(Block block) => TablesOf(block)?.Asset;

  /// <summary>The block's filler cells in the form <see cref="StructureFillers.ReadOffsets"/> reads: with a
  /// layout every cell it occupies but the principal, with its boxes and what the definition gives the
  /// cell.</summary>
  /// <returns>The node is shared and is not changed by callers. Null for a layout with no such cell and for a
  /// block with no attributes; a node that does not exist for a block with neither.</returns>
  public static JsonObject? FillerOffsets(Block block) =>
    TablesOf(block) is { } tables
      ? tables.FillerNode
      : block.Attributes?["fillerOffsets"];

  /// <summary>The boxes of the block's own cell, or null when it keeps its vanilla boxes.</summary>
  public static CellBoxes? PrincipalCell(Block block) {
    if (TablesOf(block) is { } tables)
      return tables.Principal;
    JsonObject? node = block.Attributes?["principalCell"];
    return node != null && node.Exists ? CellBoxes.Read(node) : null;
  }

  /// <summary>The block's control table; empty without one. <see cref="BlockControls.Of"/> holds it per
  /// block.</summary>
  public static IReadOnlyList<BlockControl> Controls(Block block) =>
    TablesOf(block) is { } tables
      ? tables.Controls
      : BlockControls.Parse(block.Attributes?["controls"]);

  /// <summary>Gives each of a block's construction stages the elements its layout draws at the stage of that
  /// <see cref="ExConstructionStage.Name"/>.</summary>
  /// <param name="block">The block the stages build.</param>
  /// <param name="stages">The stages of its definition, changed in place; null passes through.</param>
  /// <returns><paramref name="stages"/>, untouched for a block with no layout.</returns>
  public static ExConstructionStage[]? FillStages(
    Block block,
    ExConstructionStage[]? stages
  ) {
    if (stages == null || Of(block) is not { } layout)
      return stages;
    foreach (ExConstructionStage stage in stages)
      if (layout.Stages.FirstOrDefault(s => s.Name == stage.Name) is { } drawn) {
        stage.AddElements = [.. drawn.Elements];
        stage.RemoveElements = drawn.Removes?.ToArray();
      }
    return stages;
  }

  /// <summary>Why the block's layout failed, or null.</summary>
  internal static LayoutException? FailureOf(Block block) =>
    TablesOf(block)?.Failure;

  private static Tables? TablesOf(Block block) =>
    ReferenceOf(block.Attributes?.Token) == null
      ? null
      : Read.GetValue(
        block,
        static b => {
          try {
            return Resolve((JObject)b.Attributes.Token, StagesOf(b));
          } catch (LayoutException failure) {
            LayoutTexts.Log(b, failure);
            return Failed(failure);
          }
        }
      );

  private static Tables Failed(LayoutException failure) =>
    new(null, null, null, [], failure);

  private static JArray? StagesOf(Block block) =>
    block
      .BlockEntityBehaviors?.FirstOrDefault(b => b.Name == Construction)
      ?.properties?["stages"]
      .Token as JArray;

  #endregion

  #region Definition

  /// <summary>The layout reference of a block's attributes, or null.</summary>
  internal static string? ReferenceOf(JToken? attributes) =>
    attributes is JObject obj
    && obj["layout"] is JValue { Type: JTokenType.String } named
      ? (string?)named
      : null;

  /// <summary>Reads the layout <paramref name="attributes"/> name and joins it, cell by cell, with the
  /// definition's rows.</summary>
  /// <param name="attributes">A block's attributes, with a <c>layout</c>.</param>
  /// <param name="stages">The <c>stages</c> of the block's construction, or null.</param>
  /// <exception cref="LayoutException">The file is missing or fails <see cref="LayoutLoader.Parse"/>, or the
  /// definition holds what the layout does.</exception>
  internal static Tables Resolve(JObject attributes, JArray? stages) {
    string reference = ReferenceOf(attributes)!;
    AssetLocation location = LayoutLoader.Locate(reference);
    string file = location.ToString();
    foreach (string key in (string[])["principalCell", "controls"])
      if (attributes[key] != null)
        throw new LayoutException(
          file,
          $"attributes.{key}",
          "stands beside attributes.layout, which holds it"
        );
    Dictionary<(int X, int Y, int Z), JObject> rows = RowsOf(attributes, file);
    var context = new LayoutContext(
      rows.Keys.ToHashSet(),
      StageNames(stages, file)
    );
    LayoutAsset layout = LayoutLoader.Parse(
      LayoutTexts.Read(location)
        ?? throw new LayoutException(
          file,
          "",
          $"no such file (named by attributes.layout '{reference}')"
        ),
      file,
      context
    );
    IReadOnlyDictionary<(int X, int Y, int Z), CellBoxes> boxes =
      layout.ToCellBoxes();
    var fillers = new JArray(
      layout
        .Cells.Keys.Where(at => at != (0, 0, 0))
        .Select(at =>
          Merged(at, boxes.GetValueOrDefault(at), rows.GetValueOrDefault(at))
        )
    );
    return new Tables(
      layout,
      fillers.Count > 0 ? fillers : null,
      boxes.GetValueOrDefault((0, 0, 0)),
      layout.ToControls()
    );
  }

  private static JObject Merged(
    (int X, int Y, int Z) at,
    CellBoxes? boxes,
    JObject? row
  ) {
    var merged = new JObject {
      ["x"] = at.X,
      ["y"] = at.Y,
      ["z"] = at.Z,
    };
    boxes?.WriteTo(merged);
    foreach (JProperty property in row?.Properties() ?? [])
      merged[property.Name] ??= property.Value.DeepClone();
    return merged;
  }

  private static Dictionary<(int X, int Y, int Z), JObject> RowsOf(
    JObject attributes,
    string file
  ) {
    var rows = new Dictionary<(int X, int Y, int Z), JObject>();
    if (attributes["fillerOffsets"] is not { } node)
      return rows;
    if (node is not JArray list)
      throw new LayoutException(
        file,
        "attributes.fillerOffsets",
        "must be an array"
      );
    for (int i = 0; i < list.Count; i++) {
      string field = $"attributes.fillerOffsets[{i}]";
      if (list[i] is not JObject row)
        throw new LayoutException(file, field, "must be an object");
      foreach (JProperty property in row.Properties())
        if (!RowKeys.Contains(property.Name))
          throw new LayoutException(
            file,
            $"{field}.{property.Name}",
            "stands beside attributes.layout, which holds a cell's boxes"
          );
      var json = new JsonObject(row);
      (int X, int Y, int Z) at = (
        json["x"].AsInt(),
        json["y"].AsInt(),
        json["z"].AsInt()
      );
      if (at == (0, 0, 0))
        throw new LayoutException(
          file,
          field,
          "is the principal's own cell, which has no filler"
        );
      if (!rows.TryAdd(at, row))
        throw new LayoutException(file, field, $"cell {at} is listed twice");
    }
    return rows;
  }

  private static List<string> StageNames(JArray? stages, string file) {
    var names = new List<string>();
    for (int i = 0; i < (stages?.Count ?? 0); i++) {
      string field = $"{Construction}.stages[{i}]";
      foreach (string key in (string[])["addElements", "removeElements"])
        if (stages![i][key] != null)
          throw new LayoutException(
            file,
            $"{field}.{key}",
            "stands beside attributes.layout, which holds a stage's elements"
          );
      if (
        stages![i]["name"] is not JValue { Type: JTokenType.String } named
        || (string?)named is not { Length: > 0 } name
      )
        throw new LayoutException(
          file,
          $"{field}.name",
          "is missing; a layout refers to a stage by its name"
        );
      if (names.Contains(name))
        throw new LayoutException(
          file,
          $"{field}.name",
          $"stage '{name}' is named twice"
        );
      names.Add(name);
    }
    return names;
  }

  #endregion

  #region Shape

  /// <summary>Reads the layout of every block that names one and checks its elements against the block's
  /// shape. A block that fails is logged and stands on its vanilla box.</summary>
  /// <remarks>Run at <c>AssetsFinalize</c> on both sides, where the blocks and the shapes are loaded.</remarks>
  internal static void Check(ICoreAPI api) {
    var shapes = new Dictionary<string, IReadOnlyCollection<string>?>();
    foreach (Block block in api.World.Blocks ?? [])
      if (block != null && Of(block) is { } layout)
        try {
          CheckShape(block, layout, at => PathsOf(api, at, shapes));
        } catch (LayoutException failure) {
          Read.AddOrUpdate(block, Failed(failure));
          LayoutTexts.Log(block, failure, api.Logger);
        }
  }

  /// <summary>Checks the elements a layout draws against the block's shape, and the elements the block's
  /// <c>selectiveElements</c> keep, when it has any, against the first stage.</summary>
  /// <param name="paths">The element paths of a shape file, or null when it cannot be read.</param>
  /// <exception cref="LayoutException">An element is missing, or the two differ.</exception>
  internal static void CheckShape(
    Block block,
    LayoutAsset layout,
    System.Func<AssetLocation, IReadOnlyCollection<string>?> paths
  ) {
    if (layout.Stages.Count == 0)
      return;
    AssetLocation? at = block
      .Shape?.Base?.Clone()
      .WithPathPrefixOnce("shapes/")
      .WithPathAppendixOnce(".json");
    LayoutLoader.CheckElements(
      layout,
      (at == null ? null : paths(at))
        ?? throw new LayoutException(
          layout.File,
          "stages",
          $"the block's shape '{at}' cannot be read"
        )
    );
    string[] first =
    [
      .. layout
        .Stages.First(s => s.Name == layout.StageOrder[0])
        .Elements.Select(e => e + "/*"),
    ];
    if (
      block.Shape!.SelectiveElements is { } unbuilt
      && !first.ToHashSet().SetEquals(unbuilt)
    )
      throw new LayoutException(
        layout.File,
        "stages",
        $"stage '{layout.StageOrder[0]}' draws {string.Join(", ", first)}, "
          + $"the definition's selectiveElements {string.Join(", ", unbuilt)}"
      );
  }

  private static IReadOnlyCollection<string>? PathsOf(
    ICoreAPI api,
    AssetLocation at,
    Dictionary<string, IReadOnlyCollection<string>?> read
  ) {
    if (read.TryGetValue(at.ToString(), out var known))
      return known;
    return read[at.ToString()] = Shape.TryGet(api, at) is { } shape
      ? PathsOf(shape)
      : null;
  }

  /// <summary>The path of every element of <paramref name="shape"/> from its root, such as
  /// <c>Root/Base</c>.</summary>
  internal static IReadOnlyCollection<string> PathsOf(Shape shape) {
    var paths = new HashSet<string>();
    void Walk(ShapeElement[]? elements, string prefix) {
      foreach (ShapeElement element in elements ?? []) {
        paths.Add(prefix + element.Name);
        Walk(element.Children, $"{prefix}{element.Name}/");
      }
    }
    Walk(shape.Elements, "");
    return paths;
  }

  #endregion
}
