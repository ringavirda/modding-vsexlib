using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>
/// Semantic comparison of an authored <c>ExBlockDef</c>'s emitted JSON against the hand-written
/// blocktype JSON it replaces. Integers and floats compare type-agnostically, a float at float precision; <c>multiblockStructure</c> and
/// <c>fillerOffsets</c> compare as unordered cell sets.
/// </summary>
public static class DefinitionParity {
  /// <summary>True when <paramref name="actual"/> is semantically the same blocktype as
  /// <paramref name="expected"/>.</summary>
  /// <param name="normalizedActual">Canonical form of <paramref name="actual"/>, for the failure
  /// message.</param>
  public static bool Equal(
    JToken expected,
    JToken actual,
    out string normalizedActual
  ) {
    JToken na = Normalize(null, actual);
    normalizedActual = na.ToString();
    return JToken.DeepEquals(Normalize(null, expected), na);
  }

  /// <summary>Convenience overload without the diagnostic out-parameter.</summary>
  public static bool Equal(JToken expected, JToken actual) =>
    Equal(expected, actual, out _);

  private static JToken Normalize(string? key, JToken token) {
    switch (token) {
      case JObject obj when key == "multiblockStructure":
        return CanonicalMultiblock(obj);
      case JArray arr when key == "fillerOffsets":
        return CanonicalCells(arr);
      case JObject obj:
        var normObj = new JObject();
        foreach (JProperty p in obj.Properties())
          normObj[p.Name] = Normalize(p.Name, p.Value);
        return normObj;
      case JArray arr:
        var normArr = new JArray();
        foreach (JToken item in arr)
          normArr.Add(Normalize(null, item));
        return normArr;
      case JValue { Type: JTokenType.Float } v:
        return new JValue((double)(float)v.Value<double>());
      case JValue { Type: JTokenType.Integer } v:
        return new JValue(v.Value<double>());
      default:
        return token.DeepClone();
    }
  }

  // A multiblockStructure reduces to the set of resolved cells plus the set of referenced block codes;
  // the w-numbering and offset order are engine-internal and carry no meaning.
  private static JToken CanonicalMultiblock(JObject structure) {
    var codeOf = new Dictionary<int, string>();
    if (structure["blockNumbers"] is JObject numbers)
      foreach (JProperty p in numbers.Properties())
        codeOf[(int)p.Value!] = p.Name;

    var cells = new List<string>();
    if (structure["offsets"] is JArray offsets)
      foreach (JToken off in offsets) {
        int w = (int)off["w"]!;
        string code = codeOf.TryGetValue(w, out string? c) ? c : $"?w{w}";
        cells.Add($"{(int)off["x"]!},{(int)off["y"]!},{(int)off["z"]!}={code}");
      }
    cells.Sort();

    return new JObject {
      ["blockCodes"] = new JArray(
        codeOf.Values.OrderBy(c => c).Cast<object>().ToArray()
      ),
      ["cells"] = new JArray(cells.Cast<object>().ToArray()),
    };
  }

  // A fillerOffsets array reduces to its cells sorted, with allowAttach made explicit and
  // behaviors normalized. Behaviors keep their array order; their object keys do not.
  private static JToken CanonicalCells(JArray cells) {
    var canon = cells
      .Select(c =>
        (
          X: (int)c["x"]!,
          Y: (int)c["y"]!,
          Z: (int)c["z"]!,
          Attach: (bool?)c["allowAttach"] ?? false,
          Faces: (string?)c["attachFaces"],
          Behaviors: c["behaviors"] is JArray b
            ? Normalize(null, b)
            : new JArray()
        )
      )
      .OrderBy(c => c.X)
      .ThenBy(c => c.Y)
      .ThenBy(c => c.Z);

    var arr = new JArray();
    foreach (var c in canon)
      arr.Add(
        new JObject {
          ["x"] = c.X,
          ["y"] = c.Y,
          ["z"] = c.Z,
          ["allowAttach"] = c.Attach,
          ["attachFaces"] =
            c.Faces == null ? null : new string([.. c.Faces.Order()]),
          ["behaviors"] = c.Behaviors,
        }
      );
    return arr;
  }
}
