using System;
using System.Collections.Generic;
using System.Linq;

namespace ExpandedLib.Catalogues;

/// <summary>Finds the known name a misspelt one most likely means.</summary>
internal static class NameHints {
  /// <summary>The question naming the known name nearest to <paramref name="given"/>, compared without domains when
  /// <paramref name="given"/> has none.</summary>
  /// <returns><c>; did you mean 'x'?</c>, or an empty string when none is within a third of its letters.</returns>
  internal static string DidYouMean(string given, IEnumerable<string> known) {
    string Seen(string name) =>
      given.Contains(':') ? name : name[(name.IndexOf(':') + 1)..];
    string? nearest = known
      .Select(k => (Name: k, Off: Distance(given, Seen(k))))
      .Where(k => k.Off * 3 <= Seen(k.Name).Length)
      .OrderBy(k => k.Off)
      .ThenBy(k => k.Name, StringComparer.Ordinal)
      .Select(k => k.Name)
      .FirstOrDefault();
    return nearest == null ? "" : $"; did you mean '{nearest}'?";
  }

  // Levenshtein distance, ignoring case.
  private static int Distance(string a, string b) {
    int[] row = [.. Enumerable.Range(0, b.Length + 1)];
    for (int i = 1; i <= a.Length; i++) {
      int corner = row[0];
      row[0] = i;
      for (int j = 1; j <= b.Length; j++) {
        int swap =
          corner
          + (
            char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1])
              ? 0
              : 1
          );
        corner = row[j];
        row[j] = Math.Min(swap, Math.Min(row[j], row[j - 1]) + 1);
      }
    }
    return row[^1];
  }
}
