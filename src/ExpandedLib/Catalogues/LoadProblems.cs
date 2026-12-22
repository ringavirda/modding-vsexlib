using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Checks;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>The errors of every catalogue loaded for the current world, by the domain of the file each names. Both
/// sides of a singleplayer game file here, so the same line is held once.</summary>
internal static class LoadProblems {
  private static readonly SortedDictionary<string, List<string>> ByDomain = new(
    StringComparer.Ordinal
  );

  /// <summary>Files a catalogue's errors; an error that opens with no asset location counts under <c>exlib</c>.</summary>
  internal static void Add(CatalogueLoadReport report) {
    lock (ByDomain)
      foreach (string error in report.Errors) {
        string domain = Domain(error);
        if (!ByDomain.TryGetValue(domain, out List<string>? held))
          ByDomain[domain] = held = [];
        if (!held.Contains(error))
          held.Add(error);
      }
  }

  /// <summary>The errors of one domain's files, in load order; those of every domain when null.</summary>
  internal static IReadOnlyList<string> Of(string? domain) {
    lock (ByDomain)
      return
      [
        .. ByDomain
          .Where(d => domain == null || d.Key == domain)
          .SelectMany(d => d.Value),
      ];
  }

  /// <summary>The errors as a check of <c>/exmod verify</c>.</summary>
  internal static CheckResult Check(string? domain) =>
    new("CatalogueLoad", domain ?? "all", Of(domain));

  /// <summary>Writes one Warning line with the count of each domain; nothing when there are no errors.</summary>
  internal static void LogCounts(ILogger logger) {
    string counts;
    lock (ByDomain)
      counts = string.Join(
        ", ",
        ByDomain.Select(d => $"{d.Key} {d.Value.Count}")
      );
    if (counts.Length > 0)
      logger.Warning(
        "[exlib] load problems: "
          + counts
          + "; list them with /exmod verify <domain>"
      );
  }

  /// <summary>Empties the list; run when a world starts loading.</summary>
  internal static void ResetForWorld() {
    lock (ByDomain)
      ByDomain.Clear();
  }

  private static string Domain(string error) =>
    error.IndexOf(':') is > 0 and var at && !error[..at].Any(char.IsWhiteSpace)
      ? error[..at]
      : "exlib";
}
