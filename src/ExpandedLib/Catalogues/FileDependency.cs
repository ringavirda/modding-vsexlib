using System;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Catalogues;

/// <summary>Reads the <c>dependsOn</c> at the root of a catalogue file: a list of <c>{ "modid": "x", "invert": false }</c>
/// as in a vanilla patch. Every entry must hold; <c>invert</c> asks for the mod to be absent.</summary>
internal static class FileDependency {
  /// <summary>The root key.</summary>
  internal const string Key = "dependsOn";

  /// <summary>Takes the key off <paramref name="root"/> and tells whether the file is to be read.</summary>
  /// <param name="root">The file's root; loses the key.</param>
  /// <param name="hasMod">Whether a mod id is loaded; null counts every mod as loaded.</param>
  /// <param name="error">Why the key is malformed; null otherwise.</param>
  /// <returns>False when a dependency is not met or the key is malformed.</returns>
  internal static bool Met(
    JToken root,
    System.Func<string, bool>? hasMod,
    out string? error
  ) {
    error = null;
    if (root is not JObject file || file[Key] is not { } node)
      return true;
    file.Remove(Key);
    if (node is not JArray list) {
      error = $"{Key}: is not a list of {{ \"modid\": ... }}";
      return false;
    }
    bool met = true;
    for (int i = 0; i < list.Count; i++) {
      if (
        list[i] is not JObject entry
        || entry["modid"] is not JValue { Type: JTokenType.String } id
        || entry["invert"] is not (null or JValue { Type: JTokenType.Boolean })
      ) {
        error =
          $"{Key}[{i}]: needs a 'modid' and may hold an 'invert' of true or false";
        return false;
      }
      met &=
        (hasMod?.Invoke((string)id!) ?? true)
        != ((bool?)entry["invert"] ?? false);
    }
    return met;
  }
}
