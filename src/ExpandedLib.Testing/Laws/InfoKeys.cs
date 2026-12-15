using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Config;

namespace ExpandedLib.Testing;

/// <summary>Names the lang key of a printed info line: a line that is itself a key (the harness
/// language echoes keys), or one whose text fits the template of a key of a mod domain in the
/// loaded language.</summary>
internal static partial class InfoKeys {
  private const int MinLiteral = 4;

  private sealed record Index(
    IDictionary<string, string> Source,
    (string Key, string[] Parts)[] Templates,
    ConcurrentDictionary<string, string[]> Named
  );

  private static readonly object Gate = new();
  private static Index? _index;

  [GeneratedRegex(@"^[a-z0-9_]+:[a-z0-9_.\-]+$")]
  private static partial Regex KeyShape();

  [GeneratedRegex(@"<[^>]*>")]
  private static partial Regex Tag();

  [GeneratedRegex(@"\{[^}]*\}")]
  private static partial Regex Hole();

  /// <summary>The keys a visible line may be the text of.</summary>
  /// <param name="visible">The line with its VTML tags removed.</param>
  /// <returns>The line itself when it has the shape of a key; else every key of a domain other than
  /// <c>game</c> whose template the line fits, in ordinal order; empty when none does.</returns>
  internal static string[] Of(string visible) {
    if (KeyShape().IsMatch(visible))
      return [visible];
    IDictionary<string, string> entries = Lang.AvailableLanguages[
        Lang.CurrentLocale
      ]
      .GetAllEntries();
    Index index;
    lock (Gate) {
      if (_index is null || !ReferenceEquals(entries, _index.Source))
        _index = new Index(
          entries,
          [
            .. entries
              .Where(e => e.Key.Contains(':') && !e.Key.StartsWith("game:"))
              .Where(e => !e.Key.Contains('*'))
              .Select(e =>
                (Key: e.Key, Parts: Hole().Split(Tag().Replace(e.Value, "")))
              )
              .Where(t => t.Parts.Sum(p => p.Length) >= MinLiteral)
              .OrderBy(t => t.Key, StringComparer.Ordinal),
          ],
          new()
        );
      index = _index;
    }
    return index.Named.GetOrAdd(
      visible,
      text =>
        [.. index.Templates.Where(t => Fits(text, t.Parts)).Select(t => t.Key)]
    );
  }

  private static bool Fits(string text, string[] parts) {
    if (
      !text.StartsWith(parts[0], StringComparison.Ordinal)
      || !text.EndsWith(parts[^1], StringComparison.Ordinal)
    )
      return false;
    if (parts.Length == 1)
      return text == parts[0];
    int at = parts[0].Length;
    for (int i = 1; i < parts.Length - 1; i++) {
      int found = text.IndexOf(parts[i], at, StringComparison.Ordinal);
      if (found < 0)
        return false;
      at = found + parts[i].Length;
    }
    return text.Length - parts[^1].Length >= at;
  }
}
