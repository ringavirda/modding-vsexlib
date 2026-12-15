#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>The status findings of a setup case that its known list excuses, and the golden file of
/// the info keys the case's blocks printed.</summary>
internal static class SetupInfoKeys
{
  internal const string WriteVariable = "EXLIB_WRITE_GOLDENS";

  /// <summary>The findings no known entry excuses.</summary>
  /// <param name="findings">The status law's findings for the case.</param>
  /// <param name="setup">The case's setup id.</param>
  /// <param name="known">Known entries, <c>{setup}: {finding}</c> to the lane that empties it; null for none.</param>
  internal static IReadOnlyList<string> Unknown(
    IEnumerable<string> findings,
    string setup,
    IReadOnlyDictionary<string, string>? known
  ) =>
    [
      .. findings.Where(f =>
        known == null || !known.ContainsKey($"{setup}: {f}")
      ),
    ];

  /// <summary>Whether <c>EXLIB_WRITE_GOLDENS</c> asks goldens to be written.</summary>
  internal static bool Writing =>
    Environment.GetEnvironmentVariable(WriteVariable) == "1";

  /// <summary>Writes the golden of <paramref name="row"/> when <paramref name="write"/>, else compares
  /// the printed keys with it; a case with no golden file compares nothing.</summary>
  /// <exception cref="InvalidOperationException">The golden differs from the keys printed.</exception>
  /// <exception cref="IOException">The golden cannot be read or written.</exception>
  internal static void Settle(
    string folder,
    SetupCaseRow row,
    IReadOnlyDictionary<string, SortedSet<string>> printed,
    bool write
  )
  {
    string path = Path.Combine(
      folder,
      row.Setup + (row.Variant == null ? "" : "." + row.Variant) + ".json"
    );
    var now = new JObject(
      printed
        .OrderBy(p => p.Key, StringComparer.Ordinal)
        .Select(p => new JProperty(p.Key, new JArray(p.Value)))
    );
    string text = now.ToString(Formatting.Indented) + "\n";
    if (write)
    {
      Directory.CreateDirectory(folder);
      File.WriteAllText(path, text);
      return;
    }
    if (!File.Exists(path))
      return;
    if (File.ReadAllText(path).ReplaceLineEndings("\n") != text)
      throw new InvalidOperationException(
        $"{row}: info keys differ from {path}; rerun with {WriteVariable}=1 if the change is meant"
      );
  }
}
#endif
