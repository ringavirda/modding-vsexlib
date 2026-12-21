using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Definitions;

/// <summary>Reads a blocktype, itemtype or recipe asset file as the definition a provider would have
/// built for it.</summary>
internal static class ExDefFile {
  /// <summary>The definition <paramref name="file"/> holds, at that same location, undecorated;
  /// null for a file of another folder, a blocktype or itemtype that is no object, names no code or
  /// is not enabled, and a recipe file directly under <c>recipes/</c>.</summary>
  /// <remarks>The root keys <c>code</c> and <c>variantgroups</c> and a variant group's keys are
  /// matched in any case, as the game's loader matches them, and renamed in
  /// <paramref name="json"/>, which the definition keeps.</remarks>
  /// <param name="file">The asset's location, its path ending in <c>.json</c>.</param>
  /// <param name="json">The parsed file.</param>
  internal static IExDef? Read(AssetLocation file, JToken json) {
    string path = file.Path[..^".json".Length];
    int slash = path.IndexOf('/');
    if (slash < 0)
      return null;
    string folder = path[..slash];
    string name = path[(slash + 1)..];
    if (folder == "recipes") {
      int category = name.IndexOf('/');
      return category < 0
        ? null
        : ExRecipeDef.OfFile(
          file.Domain,
          name[..category],
          name[(category + 1)..],
          json
        );
    }
    if (
      folder is not ("blocktypes" or "itemtypes")
      || json is not JObject root
      || root.GetValue("enabled", StringComparison.OrdinalIgnoreCase)
        is JValue { Type: JTokenType.Boolean, Value: false }
    )
      return null;
    Rename(root, "code");
    Rename(root, "variantgroups");
    if (root["variantgroups"] is JArray groups)
      foreach (JObject group in groups.OfType<JObject>())
        foreach (
          string key in new[]
          {
            "code",
            "states",
            "loadFromProperties",
            "combine",
          }
        )
          Rename(group, key);
    if (root["code"] is not JValue { Type: JTokenType.String })
      return null;
    return folder == "blocktypes"
      ? new ExBlockDef(file.Domain, name, root)
      : new ExItemDef(file.Domain, name, root);
  }

  private static void Rename(JObject obj, string key) {
    if (
      obj.Property(key) == null
      && obj.Property(key, StringComparison.OrdinalIgnoreCase) is { } spelled
    )
      spelled.Replace(new JProperty(key, spelled.Value));
  }
}
