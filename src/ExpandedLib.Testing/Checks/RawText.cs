using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ExpandedLib.Testing;

/// <summary>Finds what a player must never read in text the game prints: a lang key, a code with
/// its domain, a wildcard, or an argument slot nothing filled.</summary>
public static class RawText {
  private static readonly (string Why, Regex Pattern)[] Rules =
  [
    ("a wildcard", new Regex(@"\*")),
    (
      "a code with a domain",
      new Regex(@"(?<![\p{L}\d])(?:iiex|exlib|game|survival|creative):[a-z]")
    ),
    ("a bare station word", new Regex(@"(?:^|, )hand(?:,|$)")),
    ("an unfilled argument", new Regex(@"\{\d+\}")),
    (
      "a lang key",
      new Regex(
        @"(?<![\p{L}\d_/-])(?:item|block|itemdesc|blockdesc|blockhelp|blockinfo|material|rock|handbook|construction|processtext)-[a-z0-9]+(?:-[a-z0-9]+)*(?![\p{L}\d_-])"
      )
    ),
    ("a lang key", new Regex(@"^[a-z0-9]+(?:-[a-z0-9]+)+$")),
  ];

  /// <summary>The ways <paramref name="text"/> shows a raw code, one line each: the reason and
  /// the matched text.</summary>
  /// <param name="text">A name, a tooltip, a handbook line or a block's info, as the player
  /// reads it; its lines are judged one by one. Null or empty has none.</param>
  /// <returns>Empty when the text is clean.</returns>
  public static IReadOnlyList<string> In(string? text) {
    var found = new List<string>();
    foreach (string line in (text ?? "").Split('\n'))
      foreach ((string why, Regex pattern) in Rules) {
        Match m = pattern.Match(line.Trim());
        if (m.Success)
          found.Add($"{why} '{m.Value}' in \"{line.Trim()}\"");
      }
    return found;
  }
}
