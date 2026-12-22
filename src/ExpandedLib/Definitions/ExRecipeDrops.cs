using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Util;

namespace ExpandedLib.Definitions;

// Drops the entries of a recipe file whose output or any ingredient names only withheld codes.
internal sealed class ExRecipeDrops {
  private static readonly Regex Placeholder = new(@"\{[^}]*\}|\*");

  private readonly IReadOnlySet<string> _withheld;
  private readonly List<string> _known;
  private readonly IReadOnlySet<string> _openBases;
  private readonly IReadOnlyCollection<string> _allBases;

  internal int Dropped { get; private set; }

  // `registered` is every code the shipped defs expand to, withheld codes are known as well;
  // `openBases` and `allBases` are the `domain:code` of unexpandable withheld defs and of all.
  internal ExRecipeDrops(
    IReadOnlySet<string> withheld,
    IEnumerable<string> registered,
    IReadOnlySet<string> openBases,
    IReadOnlyCollection<string> allBases
  ) {
    _withheld = withheld;
    _openBases = openBases;
    _allBases = allBases;
    _known = [.. registered.Concat(withheld).Distinct()];
  }

  // `{file}#{index}` of every dropped entry, index counting the file's JObject entries.
  internal HashSet<string> DroppedIds { get; } = new(StringComparer.Ordinal);

  // Every code a dropped entry names in its output or an ingredient, `domain:code` qualified.
  internal HashSet<string> DroppedCodes { get; } = new(StringComparer.Ordinal);

  // Per file that lost an entry and kept one, the index before the drops of each kept JObject entry.
  internal Dictionary<string, int[]> KeptPositions { get; } =
    new(StringComparer.Ordinal);

  // The file's JSON without its dropped entries, null when a drop left nothing; dropped grid names go
  // to `names`, and the dropped ids and codes and the kept positions to the members above.
  internal JToken? Filter(
    string domain,
    string category,
    string file,
    JToken json,
    ISet<string> names
  ) {
    if (json is JArray array) {
      int before = array.Count;
      int index = 0;
      bool dropped = false;
      List<int> kept = [];
      foreach (JToken entry in array.ToList()) {
        List<string> codes = ReferencedCodes(entry);
        bool drops = Drops(entry);
        if (drops) {
          RecordName(domain, category, entry, names);
          entry.Remove();
          Dropped++;
          dropped = true;
          if (entry is JObject)
            DroppedIds.Add($"{file}#{index}");
          DroppedCodes.UnionWith(codes);
        } else if (entry is JObject)
          kept.Add(index);
        if (entry is JObject)
          index++;
      }
      if (dropped && array.Count > 0)
        KeptPositions[file] = [.. kept];
      return array.Count == 0 && before > 0 ? null : array;
    }
    List<string> singleCodes = ReferencedCodes(json);
    if (!Drops(json))
      return json;
    RecordName(domain, category, json, names);
    DroppedIds.Add($"{file}#0");
    DroppedCodes.UnionWith(singleCodes);
    Dropped++;
    return null;
  }

  private static List<string> ReferencedCodes(JToken entry) =>
    [
      .. References(entry)
        .Select(r => (string?)r["code"])
        .OfType<string>()
        .Select(c => c.Contains(':') ? c : "game:" + c),
    ];

  // Both the name as written and its domain-qualified form, which is how the game and a craft
  // sequence name the recipe.
  private static void RecordName(
    string domain,
    string category,
    JToken entry,
    ISet<string> names
  ) {
    if (category != "grid" || (string?)entry["name"] is not { } name)
      return;
    names.Add(name);
    names.Add(name.Contains(':') ? name : domain + ":" + name);
  }

  // Whether the entry names only withheld codes in its output or an ingredient; narrows the
  // allowedVariants of a wildcard ingredient.
  private bool Drops(JToken entry) {
    foreach (JObject reference in References(entry)) {
      if ((string?)reference["code"] is not { } code)
        continue;
      var listed = reference["allowedVariants"] as JArray;
      List<string>? allowed = listed?.Select(v => (string?)v ?? "").ToList();
      if (Withholds(code, allowed))
        return true;
      if (allowed != null && allowed.Count < listed!.Count)
        listed.ReplaceAll(allowed);
    }
    return false;
  }

  // Whether one reference of `code` names only withheld codes, with `allowed` the values its
  // wildcard is limited to; removes the withheld ones from `allowed`.
  internal bool Withholds(string code, List<string>? allowed) {
    if (OnlyWithheld(code))
      return true;
    if (allowed is not { Count: > 0 })
      return false;
    allowed.RemoveAll(v => OnlyWithheld(Placeholder.Replace(code, v)));
    return allowed.Count == 0;
  }

  private static IEnumerable<JObject> References(JToken entry) {
    foreach (string key in new[] { "output", "cooksInto", "ingredient" })
      if (entry[key] is JObject single)
        yield return single;
    JToken? ingredients = entry["ingredients"];
    IEnumerable<JToken> listed = ingredients switch {
      JObject map => map.Properties().Select(p => p.Value),
      JArray list => list,
      _ => [],
    };
    foreach (JToken token in listed)
      if (token is JObject obj)
        yield return obj;
  }

  // An exact code is withheld or not; a wildcard (or {placeholder}) is when it matches at least one
  // known code and every match is withheld.
  internal bool OnlyWithheld(string code) {
    string full = code.Contains(':') ? code : "game:" + code;
    if (IsWithheld(full))
      return true;
    string pattern = Placeholder.Replace(full, "*");
    if (pattern == full && !full.Contains('*'))
      return false;
    bool any = false;
    foreach (string known in _known)
      if (WildcardUtil.Match(pattern, known)) {
        if (!IsWithheld(known))
          return false;
        any = true;
      }
    return any;
  }

  private bool IsWithheld(string full) {
    if (_withheld.Contains(full))
      return true;
    foreach (string open in _openBases)
      if (
        Owns(open, full)
        && !_allBases.Any(b => b.Length > open.Length && Owns(b, full))
      )
        return true;
    return false;
  }

  private static bool Owns(string baseCode, string full) =>
    full == baseCode
    || (
      full.Length > baseCode.Length
      && full.StartsWith(baseCode, StringComparison.Ordinal)
      && full[baseCode.Length] == '-'
    );
}
