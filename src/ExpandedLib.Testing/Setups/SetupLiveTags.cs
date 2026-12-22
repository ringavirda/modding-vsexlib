using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Scenarios;

namespace ExpandedLib.Testing;

/// <summary>Finds the setup files that neither the harness nor a default <c>exmod test live</c>
/// runs.</summary>
internal static class SetupLiveTags {
  /// <summary>One line per <c>*.json</c> file directly in <paramref name="folder"/> whose rows are
  /// skipped as live only and which has no <c>live</c> key, in file name order.</summary>
  public static IReadOnlyList<string> Untagged(string folder) =>
    [
      .. SetupCases
        .In(folder)
        .Select(r => (SetupCaseRow)r[0])
        .Where(r =>
          r.Skip?.StartsWith("live only:", StringComparison.Ordinal) == true
        )
        .DistinctBy(r => r.File)
        .Where(r => SetupFile.Load(r.File).Live == null)
        .Select(r =>
          $"{Path.GetFileName(r.File)}: the harness skips it ({r.Skip}); add the key \"live\" with one of "
          + $"\"{string.Join("\", \"", SetupFileModel.LiveReasons)}\"."
        ),
    ];
}
