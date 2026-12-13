using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>
/// Guards the form of an item or block description: at most <see cref="MaxSentences"/> sentences of
/// at most <see cref="MaxLength"/> visible characters in all, no <c>you</c>, and none of the words
/// the generated item lines own (a gauge, a pass or feed, a count of steps, strokes or passes, a
/// station the caller names). The rule is exdocs/exlib/design/mechanics/player-text.md, Description.
/// </summary>
public static class DescriptionText {
  /// <summary>The most sentences a description may hold.</summary>
  [CheckHelper("the limit Rows holds a description to")]
  public const int MaxSentences = 2;

  /// <summary>The most visible characters a description may hold.</summary>
  [CheckHelper("the limit Rows holds a description to")]
  public const int MaxLength = 200;

  private static readonly Regex DescriptionKey = new(
    @"^(?:[^:]+:)?(?:itemdesc|blockdesc)-",
    RegexOptions.Compiled
  );
  private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);
  private static readonly Regex SentenceEnd = new(
    @"(?<=[.!?])\s+(?=\S)",
    RegexOptions.Compiled
  );
  private static readonly Regex Second = new(
    @"\b(?:you|your|yours|yourself)\b",
    RegexOptions.Compiled | RegexOptions.IgnoreCase
  );
  private static readonly Regex Count = new(
    @"\b(?:\d+|one|two|three|four|five|six|seven|eight|nine|ten|twelve)\s+(?:steps?|strokes?|passes)\b",
    RegexOptions.Compiled | RegexOptions.IgnoreCase
  );
  private static readonly string[] LintWords = ["gauge", "passes", "feeds"];

  /// <summary>The rows one description breaks.</summary>
  /// <param name="value">The lang value, VTML tags allowed.</param>
  /// <param name="stations">Station names the description may not use, matched as whole words
  /// without regard to case; null or empty for none.</param>
  /// <returns>The rows broken, among <c>over 200 characters</c>, <c>over 2 sentences</c>,
  /// <c>person word</c>, <c>names a gauge, pass or feed</c>, <c>counts steps, strokes or passes</c> and
  /// <c>names station {name}</c>; empty for a clean value.</returns>
  public static IReadOnlyList<string> Rows(
    string value,
    IReadOnlyCollection<string>? stations = null
  ) {
    var rows = new List<string>();
    string visible = Tags.Replace(value, "").Trim();
    if (visible.Length > MaxLength)
      rows.Add($"over {MaxLength} characters");
    if (SentenceEnd.Split(visible).Length > MaxSentences)
      rows.Add($"over {MaxSentences} sentences");
    if (Second.IsMatch(visible))
      rows.Add("person word");
    if (LintWords.Any(w => HasWord(visible, w)))
      rows.Add("names a gauge, pass or feed");
    if (Count.IsMatch(visible))
      rows.Add("counts steps, strokes or passes");
    foreach (string station in stations ?? [])
      if (station.Length > 0 && HasWord(visible, station))
        rows.Add($"names station {station}");
    return rows;
  }

  private static bool HasWord(string text, string word) =>
    Regex.IsMatch(
      text,
      $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])",
      RegexOptions.IgnoreCase
    );

  /// <summary>Applies <see cref="Rows"/> to every <c>itemdesc-*</c> and <c>blockdesc-*</c> value of
  /// the English lang file.</summary>
  /// <param name="langDir">The folder holding <c>en.json</c>.</param>
  /// <param name="stations">Station names the descriptions may not use; null for none.</param>
  /// <returns>One finding per key and row, as <c>en: {key}: {row}</c>, in file order; empty when clean.</returns>
  /// <exception cref="IOException">The file cannot be read.</exception>
  /// <exception cref="FileNotFoundException"><c>en.json</c> is not in <paramref name="langDir"/>.</exception>
  /// <exception cref="Newtonsoft.Json.JsonException">The file is not JSON.</exception>
  public static IReadOnlyList<string> Check(
    string langDir,
    IReadOnlyCollection<string>? stations = null
  ) {
    var findings = new List<string>();
    foreach (
      JProperty entry in JObject
        .Parse(File.ReadAllText(Path.Combine(langDir, "en.json")))
        .Properties()
    ) {
      if (
        !DescriptionKey.IsMatch(entry.Name)
        || entry.Value.Type != JTokenType.String
      )
        continue;
      foreach (string row in Rows(entry.Value.Value<string>()!, stations))
        findings.Add($"en: {entry.Name}: {row}");
    }
    return findings;
  }
}
