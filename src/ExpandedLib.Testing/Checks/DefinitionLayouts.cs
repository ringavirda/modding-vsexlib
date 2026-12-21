using System;
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing;

/// <summary>A definition with its layout file read into it, for a test or guard that reads a block's cells,
/// controls or stage elements off the definition's JSON.</summary>
public static class DefinitionLayouts {
  /// <summary>The definition's JSON with every <c>layout</c> of <c>attributes</c> and
  /// <c>attributesByType</c> replaced by the <c>fillerOffsets</c>, <c>principalCell</c> and <c>controls</c> it
  /// stands for, and its elements written into the construction's stages.</summary>
  /// <remarks>The file is read from the repository's assets. A definition with no layout is returned as its
  /// <c>ToJson</c> gives it.</remarks>
  /// <param name="def">The definition; not changed.</param>
  /// <exception cref="LayoutException">The layout fails its load check.</exception>
  /// <exception cref="InvalidOperationException">Two types' layouts draw different elements at one stage,
  /// which one <c>stages</c> table cannot hold.</exception>
  public static JObject Resolved(ExBlockDef def) {
    ArgumentNullException.ThrowIfNull(def);
    return Resolved(def.ToJson());
  }

  /// <summary>A blocktype's JSON, a golden file's for one, with its layouts read into it as
  /// <see cref="Resolved(ExBlockDef)"/> does.</summary>
  /// <param name="definition">The blocktype as a definition writes it; not changed.</param>
  /// <returns>A new object, equal to <paramref name="definition"/> when it names no layout.</returns>
  /// <exception cref="LayoutException">The layout fails its load check.</exception>
  /// <exception cref="InvalidOperationException">Two types' layouts draw different elements at one stage,
  /// which one <c>stages</c> table cannot hold.</exception>
  public static JObject Resolved(JObject definition) {
    ArgumentNullException.ThrowIfNull(definition);
    var json = (JObject)definition.DeepClone();
    var shared = json["attributes"] as JObject;
    var stages = Construction(json)?["stages"] as JArray;
    var named = (JArray?)stages?.DeepClone();
    if (json["attributesByType"] is JObject byType)
      foreach (
        JObject own in byType
          .Properties()
          .Select(p => p.Value)
          .OfType<JObject>()
      ) {
        var whole = (JObject?)shared?.DeepClone() ?? new JObject();
        // The game's own merge of a type into the shared attributes.
        whole.Merge(own);
        if (
          BlockLayouts.ReferenceOf(whole) != null
          && (own["layout"] ?? own["fillerOffsets"]) != null
        )
          Write(own, BlockLayouts.Resolve(whole, named), stages);
      }
    if (shared != null && BlockLayouts.ReferenceOf(shared) != null)
      Write(shared, BlockLayouts.Resolve(shared, named), stages);
    return json;
  }

  private static void Write(
    JObject attributes,
    BlockLayouts.Tables tables,
    JArray? stages
  ) {
    attributes.Remove("layout");
    attributes.Remove("fillerOffsets");
    if (tables.Fillers != null)
      attributes["fillerOffsets"] = tables.Fillers.DeepClone();
    if (tables.Principal != null) {
      var row = new JObject();
      tables.Principal.WriteTo(row);
      attributes["principalCell"] = row;
    }
    if (tables.Controls.Count > 0)
      attributes["controls"] = ExBlockDef.ControlRows(tables.Controls);
    foreach (LayoutStage drawn in tables.Asset!.Stages) {
      JToken stage = stages!.First(s => (string?)s["name"] == drawn.Name);
      Fill(stage, "addElements", new JArray(drawn.Elements));
      if (drawn.Removes is { Count: > 0 } removes)
        Fill(stage, "removeElements", new JArray(removes));
    }
  }

  private static void Fill(JToken stage, string key, JArray elements) {
    if (stage[key] is { } other && !JToken.DeepEquals(other, elements))
      throw new InvalidOperationException(
        $"The layouts of two types give stage '{(string?)stage["name"]}' different {key}."
      );
    stage[key] = elements;
  }

  private static JToken? Construction(JObject json) =>
    (json["entityBehaviors"] as JArray)
      ?.FirstOrDefault(b =>
        (string?)b["name"] == nameof(ExRightClickConstructable)
      )
      ?["properties"];

  /// <summary>The text of a layout file of this repository's assets, or null when there is none.</summary>
  internal static string? RepositoryText(AssetLocation location) {
    string path = Path.Combine(
      RepoPaths.Assets(location.Domain),
      location.Path
    );
    return File.Exists(path) ? File.ReadAllText(path) : null;
  }
}
