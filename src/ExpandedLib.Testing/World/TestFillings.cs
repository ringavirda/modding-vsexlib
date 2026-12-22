using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Industry.Casting;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing;

/// <summary>Fillings a test types as boxes beside the pattern, stood as shapes that no file holds.</summary>
public static class TestFillings {
  /// <summary>Takes <c>cavity</c> and <c>feeds</c> out of every station entry of <paramref name="mold"/> and out of its <c>right</c>, and stands them as the metal of the entry's shape and of its right twin until the next world loads. A <c>right</c> without either takes the entry's; an entry without <c>right</c> has no twin.</summary>
  /// <param name="mold">A pattern's <c>mold</c> attribute, changed in place. A <c>cavity</c> is one entry per piece, a box <c>{ x1, y1, z1, x2, y2, z2 }</c> or an array of them; a feed is a <c>kind</c>, its <c>boxes</c> of six numbers and, on a gate, the piece it runs <c>into</c>; the kind <c>head</c> is left out. An entry without <c>cavity</c> is left as it is.</param>
  /// <returns><paramref name="mold"/>.</returns>
  /// <exception cref="InvalidOperationException">The repository's assets hold a shape of that name.</exception>
  public static JToken Declare(JToken mold) {
    foreach (
      JObject entry in (mold["stations"] as JArray ?? []).OfType<JObject>()
    ) {
      if (Take(entry, "cavity") is not { } cavity)
        continue;
      JArray? feeds = Take(entry, "feeds");
      string shape = (string)entry["shape"]!;
      Stand(shape, Metal(cavity, feeds));
      var right = entry["right"] as JObject;
      Stand(
        FillingShapes.RightOf(shape),
        right == null
          ? null
          : Metal(Take(right, "cavity") ?? cavity, Take(right, "feeds") ?? feeds)
      );
    }
    return mold;
  }

  private static JArray? Take(JObject from, string key) {
    var taken = from[key] as JArray;
    if (taken != null)
      from.Remove(key);
    return taken;
  }

  private static void Stand(string shape, string? text) {
    var at = new AssetLocation(shape);
    if (
      File.Exists(
        Path.Combine(
          RepoPaths.Assets(at.Domain),
          "shapes",
          at.Path + ".json"
        )
      )
    )
      throw new InvalidOperationException(
        $"{shape} is a shape of the repository: a typed filling needs a name of its own"
      );
    FillingShapes.Declare(shape, text);
  }

  private static string Metal(JArray cavity, JArray? feeds) {
    var parts = new JArray();
    void Add(string name, IEnumerable<double[]> boxes) {
      foreach ((double[] box, int i) in boxes.Select((b, i) => (b, i)))
        parts.Add(
          new JObject {
            ["name"] = i == 0 ? name : $"{name}_{(char)('a' + i)}",
            ["from"] = new JArray(box[..3]),
            ["to"] = new JArray(box[3..]),
          }
        );
    }
    foreach ((JToken piece, int n) in cavity.Select((p, n) => (p, n + 1)))
      Add(
        $"Piece{n}",
        (piece is JArray several ? several : [piece]).Select(b =>
          new[] { "x1", "y1", "z1", "x2", "y2", "z2" }
            .Select(k => (double)b[k]!)
            .ToArray()
        )
      );
    var counted = new Dictionary<string, int>();
    foreach (JToken feed in feeds ?? []) {
      string kind = (string)feed["kind"]!;
      if (kind == "head")
        continue;
      int k = counted[kind] = counted.GetValueOrDefault(kind) + 1;
      Add(
        kind switch {
          "tap" => k == 1 ? "Tap" : $"Tap{k}",
          "sprue" => "Sprue",
          "gate" => $"Gate{k}Into{feed["into"]}",
          "runner" => $"Runner{k}",
          "riser" => $"Riser{k}",
          _ => kind,
        },
        feed["boxes"]!.Select(b => b.ToObject<double[]>()!)
      );
    }
    return new JObject {
      ["elements"] = new JArray(
        new JObject {
          ["name"] = FillingShape.MetalGroup,
          ["from"] = new JArray(0, 0, 0),
          ["to"] = new JArray(0, 0, 0),
          ["children"] = parts,
        }
      ),
    }.ToString();
  }
}
