using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>
/// Guards the form of an item or block name in English: sentence case with proper nouns from a
/// list, no <c> - &lt;Metal&gt;</c>, the material word first or in a bracketed family, no digit outside
/// a size or bundle form and no bare kind word. The rule is
/// exdocs/exlib/design/mechanics/player-text.md, Item and block names.
/// </summary>
public static class NameForm {
  /// <summary>The material words a name carries in front or in a bracket, longest first.</summary>
  [CheckHelper("the material words Rows reads by default")]
  public static readonly IReadOnlyList<string> Materials =
  [
    "wrought iron",
    "cast iron",
    "shear steel",
    "crucible steel",
    "blister steel",
    "steel",
    "iron",
    "copper",
    "bronze",
    "brass",
    "tin",
    "zinc",
    "lead",
    "nickel",
    "bismuth",
    "silver",
    "gold",
  ];

  /// <summary>The kind words that close a name and may not stand alone.</summary>
  [CheckHelper("the kind words Rows refuses bare")]
  public static readonly IReadOnlyList<string> Kinds =
  [
    "pattern",
    "casting",
    "core",
    "core box",
    "diagram",
    "blank",
  ];

  private static readonly Regex NameKey = new(
    @"^(?:[^:]+:)?(?:item|block)-",
    RegexOptions.Compiled
  );
  private static readonly Regex Bracketed = new(
    @"\([^()]*\)",
    RegexOptions.Compiled
  );
  private static readonly Regex Allowed = new(
    @"\bsize \d+\b|\b\d+ x \d+\b|\(\d+\)\s*$",
    RegexOptions.Compiled | RegexOptions.IgnoreCase
  );
  private static readonly Regex Word = new(
    @"[\p{L}][\p{L}'-]*",
    RegexOptions.Compiled
  );

  /// <summary>The rows one name breaks.</summary>
  /// <param name="name">The lang value of the name.</param>
  /// <param name="properNouns">The words that keep their capital in the middle of a name, as
  /// <c>Cornish</c> or <c>Watt</c>; null for none.</param>
  /// <param name="materials">The material words, defaulting to <see cref="Materials"/>.</param>
  /// <returns>The rows broken, among <c>not sentence case</c>, <c>dash metal</c>,
  /// <c>material not first</c>, <c>digit</c> and <c>bare kind word</c>; empty for a clean name.</returns>
  public static IReadOnlyList<string> Rows(
    string name,
    IReadOnlyCollection<string>? properNouns = null,
    IReadOnlyList<string>? materials = null
  ) {
    var rows = new List<string>();
    string text = name.Trim();
    string unbracketed = Bracketed.Replace(text, " ").Trim();
    string[] words = [.. Word.Matches(unbracketed).Select(m => m.Value)];
    if (
      (text.Length > 0 && !char.IsUpper(text[0]))
      || words
        .Skip(1)
        .Any(w => char.IsUpper(w[0]) && !(properNouns?.Contains(w) ?? false))
    )
      rows.Add("not sentence case");
    if (text.Contains(" - "))
      rows.Add("dash metal");
    string lower = unbracketed.ToLowerInvariant();
    IReadOnlyList<string> own = materials ?? Materials;
    bool leads = own.Any(m =>
      lower == m || lower.StartsWith(m + " ", StringComparison.Ordinal)
    );
    if (!leads && own.Any(m => HasWord(lower, m)))
      rows.Add("material not first");
    if (Allowed.Replace(text, "").Any(char.IsDigit))
      rows.Add("digit");
    if (Kinds.Contains(unbracketed.ToLowerInvariant()))
      rows.Add("bare kind word");
    return rows;
  }

  private static bool HasWord(string text, string word) =>
    Regex.IsMatch(
      text,
      $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])"
    );

  /// <summary>Applies <see cref="Rows"/> to every <c>item-*</c> and <c>block-*</c> value of the
  /// English lang file.</summary>
  /// <param name="langDir">The folder holding <c>en.json</c>.</param>
  /// <param name="properNouns">The words that keep their capital in the middle of a name.</param>
  /// <returns>One finding per key and row, as <c>en: {key}: {row}</c>, in file order; empty when clean.</returns>
  /// <exception cref="IOException">The file cannot be read.</exception>
  /// <exception cref="FileNotFoundException"><c>en.json</c> is not in <paramref name="langDir"/>.</exception>
  /// <exception cref="Newtonsoft.Json.JsonException">The file is not JSON.</exception>
  public static IReadOnlyList<string> Check(
    string langDir,
    IReadOnlyCollection<string>? properNouns = null
  ) {
    var findings = new List<string>();
    foreach (
      JProperty entry in JObject
        .Parse(File.ReadAllText(Path.Combine(langDir, "en.json")))
        .Properties()
    ) {
      if (!NameKey.IsMatch(entry.Name) || entry.Value.Type != JTokenType.String)
        continue;
      foreach (string row in Rows(entry.Value.Value<string>()!, properNouns))
        findings.Add($"en: {entry.Name}: {row}");
    }
    return findings;
  }
}
