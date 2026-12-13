using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>
/// Guards the form of a refusal: the value of every <c>ingameerror-*</c> and <c>placefailure-*</c>
/// lang key is one reason in one sentence of at most <see cref="MaxLength"/> visible characters in
/// English, with no terminal period, at most one colon, no hyphen chain, no person word, no key
/// word outside <c>&lt;hk&gt;</c> and no exclamation mark. The rule is
/// exdocs/exlib/design/mechanics/player-text.md, Refusals.
/// </summary>
public static class RefusalText {
  /// <summary>The most visible characters an English refusal may hold.</summary>
  [CheckHelper("the limit Rows holds an English refusal to")]
  public const int MaxLength = 80;

  /// <summary>The characters one placeholder counts for in the length.</summary>
  [CheckHelper("the width Rows counts a placeholder as")]
  public const int PlaceholderWidth = 8;

  /// <summary>The locales <see cref="Check"/> reads, English first.</summary>
  [CheckHelper("the locales Check reads")]
  public static readonly IReadOnlyList<string> Locales = ["en", "ru", "uk"];

  private static readonly Regex RefusalKey = new(
    @"^(?:[^:]+:)?(?:ingameerror|placefailure)-",
    RegexOptions.Compiled
  );
  private static readonly Regex Hk = new(
    @"<hk>.*?</hk>",
    RegexOptions.Compiled | RegexOptions.Singleline
  );
  private static readonly Regex Tags = new("<[^>]*>", RegexOptions.Compiled);
  private static readonly Regex Placeholder = new(
    @"\{[^}]*\}",
    RegexOptions.Compiled
  );
  private static readonly Regex EnPerson = new(
    @"\b(?:[Yy]ou(?:r|rs|rself)?|I)\b",
    RegexOptions.Compiled
  );
  private static readonly Regex EnKeyWord = new(
    @"(?<![\p{L}\p{N}-])(?:click|clicks|right-click|left-click|sneak|shift|ctrl|let go|hold)(?![\p{L}\p{N}-])",
    RegexOptions.Compiled | RegexOptions.IgnoreCase
  );

  private static readonly Dictionary<string, Regex> Person = new() {
    ["ru"] = new Regex(
      @"(?<!\p{L})(?:ты|тебя|тебе|твой|твоя|твоё|твои|вы|вас|вам|ваш\p{L}*|я|мне)(?!\p{L})",
      RegexOptions.Compiled | RegexOptions.IgnoreCase
    ),
    ["uk"] = new Regex(
      @"(?<!\p{L})(?:ти|тебе|тобі|твій|твоя|твоє|твої|ви|вас|вам|ваш\p{L}*|я|мені)(?!\p{L})",
      RegexOptions.Compiled | RegexOptions.IgnoreCase
    ),
  };

  private static readonly Dictionary<string, string[]> KeyStems = new() {
    ["ru"] = ["щёлк", "щелк", "клик", "удерж", "присе", "отпуст", "ПКМ", "ЛКМ"],
    ["uk"] = ["клац", "клік", "утрим", "присі", "відпуст", "ПКМ", "ЛКМ"],
  };

  /// <summary>The rows one refusal value breaks.</summary>
  /// <param name="locale">The value's locale: <c>en</c>, <c>ru</c> or <c>uk</c>. Only English is held to
  /// <see cref="MaxLength"/>.</param>
  /// <param name="value">The lang value, VTML tags allowed.</param>
  /// <returns>The rows broken, among <c>over 80 characters</c>, <c>not one sentence</c>,
  /// <c>second colon</c>, <c>hyphen chain</c>, <c>person word</c>, <c>key word</c> and
  /// <c>exclamation mark</c>; empty for a clean value.</returns>
  public static IReadOnlyList<string> Rows(string locale, string value) {
    var rows = new List<string>();
    string withoutHk = Hk.Replace(value, "");
    string visible = Tags.Replace(withoutHk, "").Trim();
    string counted = Placeholder.Replace(
      Tags.Replace(value, ""),
      new string('x', PlaceholderWidth)
    );
    if (locale == "en" && counted.Trim().Length > MaxLength)
      rows.Add($"over {MaxLength} characters");
    string bare = Placeholder.Replace(visible, "");
    if (bare.Contains(". ") || bare.EndsWith('.'))
      rows.Add("not one sentence");
    if (bare.Count(c => c == ':') > 1)
      rows.Add("second colon");
    if (bare.Contains(" - "))
      rows.Add("hyphen chain");
    if (
      locale == "en"
        ? EnPerson.IsMatch(bare)
        : Person.TryGetValue(locale, out Regex? person) && person.IsMatch(bare)
    )
      rows.Add("person word");
    if (
      locale == "en"
        ? EnKeyWord.IsMatch(bare)
        : KeyStems.TryGetValue(locale, out string[]? stems)
          && stems.Any(s =>
            bare.Contains(s, StringComparison.OrdinalIgnoreCase)
          )
    )
      rows.Add("key word");
    if (bare.Contains('!'))
      rows.Add("exclamation mark");
    return rows;
  }

  /// <summary>Applies <see cref="Rows"/> to every <c>ingameerror-*</c> and <c>placefailure-*</c>
  /// value of the lang files of <see cref="Locales"/>; a key carries its own domain prefix when it
  /// is written as <c>game:ingameerror-...</c>.</summary>
  /// <param name="langDir">The folder of the mod's <c>{locale}.json</c> files; a locale with no file is
  /// skipped (see <see cref="LangCoverage"/> for that).</param>
  /// <returns>One finding per locale, key and row, as <c>{locale}: {key}: {row}</c>, in file order;
  /// empty when clean.</returns>
  /// <exception cref="IOException">A lang file cannot be read.</exception>
  /// <exception cref="Newtonsoft.Json.JsonException">A lang file is not JSON.</exception>
  public static IReadOnlyList<string> Check(string langDir) {
    var findings = new List<string>();
    foreach (string locale in Locales) {
      string path = Path.Combine(langDir, locale + ".json");
      if (!File.Exists(path))
        continue;
      foreach (
        JProperty entry in JObject.Parse(File.ReadAllText(path)).Properties()
      ) {
        if (
          !RefusalKey.IsMatch(entry.Name)
          || entry.Value.Type != JTokenType.String
        )
          continue;
        foreach (string row in Rows(locale, entry.Value.Value<string>()!))
          findings.Add($"{locale}: {entry.Name}: {row}");
      }
    }
    return findings;
  }
}
