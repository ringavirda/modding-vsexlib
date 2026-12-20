using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Storage;
using Newtonsoft.Json.Linq;
using Groups = Vintagestory.API.Datastructures.OrderedDictionary<
  string,
  string
>;

namespace ExpandedLib.Testing;

/// <summary>Every item variant goes down on the ground or names why not: it lists the vanilla
/// <c>GroundStorable</c> behaviour, or carries <see cref="ExStorage.ExemptKey"/> with a
/// reason.</summary>
public static class StorageLaw {
  internal const string Name = "storage";

  /// <summary>Resolves each variant of each itemtype in <paramref name="items"/> as the game's
  /// loader does (every <c>*ByType</c> key against the variant's code) and judges it.</summary>
  /// <remarks>A finding is a variant with neither the behaviour nor the attribute, a blank
  /// reason, and an itemtype whose variant groups name no states (one loaded from world
  /// properties), which the law cannot expand. <c>skipVariants</c> and
  /// <c>allowedVariants</c> are honoured.</remarks>
  /// <param name="items">Itemtype definitions as the game reads them, one object each (the
  /// definition goldens, or <see cref="ExItemDef.ToJson"/>).</param>
  /// <param name="domain">The domain the codes belong to.</param>
  /// <returns>The law's itemtypes, variants judged and findings, each keyed by the variant's
  /// code.</returns>
  public static BlockLaws.Law Run(IEnumerable<JObject> items, string domain) {
    var findings = new List<string>();
    int types = 0,
      cases = 0;
    foreach (JObject item in items) {
      types++;
      string code = (string)item["code"]!;
      List<(string Path, JObject Json)>? variants = Resolve(
        item,
        code,
        domain
      );
      if (variants == null) {
        findings.Add(
          $"{domain}:{code} has variant groups with no states the law can expand"
        );
        continue;
      }
      foreach (var (path, json) in variants) {
        cases++;
        if (Storable(json))
          continue;
        JToken? reason = json["attributes"]?[ExStorage.ExemptKey];
        if (reason == null)
          findings.Add(
            $"{domain}:{path} is neither GroundStorable nor exempt with a reason"
          );
        else if (string.IsNullOrWhiteSpace((string?)reason))
          findings.Add($"{domain}:{path} is exempt with a blank reason");
      }
    }
    return new BlockLaws.Law(Name, types, cases, findings) {
      Unit = "itemtypes",
    };
  }

  private static bool Storable(JObject json) =>
    json["behaviors"] is JArray behaviors
    && behaviors.Any(b => (string?)b["name"] == "GroundStorable");

  /// <summary>Each variant of <paramref name="item"/>, less skipVariants and outside allowedVariants,
  /// as the game's loader resolves it: its code path and the itemtype with every <c>*ByType</c> key
  /// and placeholder solved; null when a variant group carries no states.</summary>
  internal static List<(string Path, JObject Json)>? Resolve(
    JObject item,
    string code,
    string domain
  ) {
    List<(string Path, Groups States)>? variants = Variants(item, code, domain);
    if (variants == null)
      return null;
    var resolved = new List<(string Path, JObject Json)>();
    foreach (var (path, states) in variants) {
      var json = (JObject)item.DeepClone();
      json.Remove("variantgroups");
      TestWorld.SolveByType.Invoke(null, [json, path, states]);
      resolved.Add((path, json));
    }
    return resolved;
  }

  // Every variant's code path and its group states, less skipVariants and outside
  // allowedVariants; null when a group carries no states.
  private static List<(string Path, Groups States)>? Variants(
    JObject item,
    string code,
    string domain
  ) {
    var found = new List<(string Path, Groups States)> { (code, new Groups()) };
    if (item["variantgroups"] is JArray groups)
      foreach (JToken group in groups) {
        if (group["states"] is not JArray states)
          return null;
        string name = (string)group["code"]!;
        found =
        [
          .. found.SelectMany(v =>
            states.Select(s =>
            {
              var next = new Groups();
              foreach (var (k, value) in v.States)
                next[k] = value;
              next[name] = (string)s!;
              return (v.Path + "-" + (string)s!, next);
            })
          ),
        ];
      }
    string[] skip = Wildcards(item["skipVariants"]);
    string[] allowed = Wildcards(item["allowedVariants"]);
    return
    [
      .. found.Where(v =>
        !skip.Any(w => ExReleases.Matches(w, domain, v.Path))
        && (
          allowed.Length == 0
          || allowed.Any(w => ExReleases.Matches(w, domain, v.Path))
        )
      ),
    ];
  }

  private static string[] Wildcards(JToken? list) =>
    list is JArray array ? [.. array.Select(w => (string)w!)] : [];
}
