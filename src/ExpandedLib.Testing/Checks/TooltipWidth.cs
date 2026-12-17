using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using static ExpandedLib.Testing.TooltipWidthTable;

namespace ExpandedLib.Testing;

/// <summary>
/// Wraps a tooltip's text the way the game's item info box does, from Arial's advance widths and kerning
/// at 16 px (Latin, Cyrillic and the punctuation the lang files use), so a guard can count the rows a
/// tooltip takes at a given GUI scale without a client.
/// </summary>
public static class TooltipWidth {
  /// <summary>The font size, in GUI units, the info box sets its text in.</summary>
  [CheckHelper("the size Advance scales its widths by")]
  public const double FontSize = 16;

  private const int UnitsPerEm = 2048;

  private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);

  private static readonly Lazy<Dictionary<char, int>> Advances = new(() => {
    var map = new Dictionary<char, int>();
    for (int i = 0; i < Ascii.Length; i++)
      map[(char)(AsciiFirst + i)] = Ascii[i];
    for (int i = 0; i < Latin.Length; i++)
      map[(char)(LatinFirst + i)] = Latin[i];
    for (int i = 0; i < Cyrillic.Length; i++)
      map[(char)(CyrillicFirst + i)] = Cyrillic[i];
    foreach ((char c, ushort width) in Other)
      map[c] = width;
    return map;
  });

  private static readonly Lazy<Dictionary<(char, char), int>> Pairs = new(() =>
    Kerning.ToDictionary(k => (k.First, k.Second), k => (int)k.Kern)
  );

  /// <summary>The width of the text column the info box wraps at.</summary>
  /// <param name="guiScale">The client's GUI scale, such as 1.0 or 1.5.</param>
  /// <returns>GUI units. The box takes its unscaled width less three scaled paddings, so the column
  /// narrows as the scale rises.</returns>
  [CheckHelper("the column width Rows is given by a rule that counts rows")]
  public static double Column(double guiScale) =>
    415 - 40 - 25.6 * guiScale * 3 - 10;

  /// <summary>The width of one line of text.</summary>
  /// <param name="text">A single line; markup tags are not counted. A character the table does not hold takes the
  /// font's missing-glyph width.</param>
  /// <returns>GUI units at <see cref="FontSize"/>, with the font's pair kerning.</returns>
  public static double Advance(string text) {
    string plain = Tags.Replace(text, "");
    long units = 0;
    for (int i = 0; i < plain.Length; i++) {
      units += Advances.Value.GetValueOrDefault(plain[i], Missing);
      if (i > 0 && Pairs.Value.TryGetValue((plain[i - 1], plain[i]), out int k))
        units += k;
    }
    return units * FontSize / UnitsPerEm;
  }

  /// <summary>The rows a tooltip's text breaks into.</summary>
  /// <param name="text">The info text; lines end at a line feed, a carriage return is dropped and trailing line
  /// feeds are ignored. A line breaks only at a space, so a word wider than the column stands whole on its row.</param>
  /// <param name="width">The column, in GUI units; see <see cref="Column"/>.</param>
  /// <returns>One entry per row, an empty line being one empty row.</returns>
  public static IReadOnlyList<string> Rows(string text, double width) {
    var rows = new List<string>();
    foreach (string line in text.Replace("\r", "").TrimEnd('\n').Split('\n')) {
      string current = "";
      foreach (string word in line.Split(' ')) {
        string joined = current.Length > 0 ? current + " " + word : word;
        if (current.Length > 0 && Advance(joined) > width) {
          rows.Add(current);
          current = word;
        } else
          current = joined;
      }
      rows.Add(current);
    }
    return rows;
  }
}
