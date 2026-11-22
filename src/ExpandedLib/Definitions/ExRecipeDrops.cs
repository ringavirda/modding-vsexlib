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

  // The file's JSON without its dropped entries; null when a drop left nothing in it. The name of
  // every dropped grid entry goes to `names`.
  internal JToken? Filter(
    string domain,
    string category,
    JToken file,
    ISet<string> names
  ) {
    if (file is JArray array) {
      int before = array.Count;
      foreach (JToken entry in array.ToList())
        if (Drops(entry)) {
          RecordName(domain, category, entry, names);
          entry.Remove();
          Dropped++;
        }
      return array.Count == 0 && before > 0 ? null : array;
    }
    if (!Drops(file))
      return file;
    RecordName(domain, category, file, names);
    Dropped++;
    return null;
  }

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
      if (OnlyWithheld(code))
        return true;
      if (reference["allowedVariants"] is not JArray { Count: > 0 } allowed)
        continue;
      foreach (JToken value in allowed.ToList())
        if (OnlyWithheld(Placeholder.Replace(code, (string?)value ?? "")))
          value.Remove();
      if (allowed.Count == 0)
        return true;
    }
    return false;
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
  private bool OnlyWithheld(string code) {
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
