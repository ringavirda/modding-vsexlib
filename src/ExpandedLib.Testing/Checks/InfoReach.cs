using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>Guards that every info line a blocktype declares is shown by some setup: the setups
/// write the keys each block code printed to golden files (<see cref="SetupRunOptions.InfoKeys"/>),
/// and a declared key no golden of that block code holds is a line no state of the block reaches.</summary>
public static class InfoReach {
  /// <summary>Compares the declared keys of each block code with the goldens.</summary>
  /// <param name="goldensDir">The folder of golden files, each a JSON object of block code to the array
  /// of lang keys that code printed in the setup; searched without recursion.</param>
  /// <param name="declared">Each blocktype's <c>infoLines</c>, by block code; a code may end in a
  /// <c>*</c> wildcard that stands for any variant suffix.</param>
  /// <returns>One finding per declared code and key that no golden of a matching block code holds, as
  /// <c>{code} declares {key}: no setup shows it</c>; empty when every key is reached.</returns>
  /// <exception cref="DirectoryNotFoundException"><paramref name="goldensDir"/> does not exist.</exception>
  /// <exception cref="IOException">A golden cannot be read.</exception>
  /// <exception cref="Newtonsoft.Json.JsonException">A golden is not a JSON object of arrays.</exception>
  public static IReadOnlyList<string> Check(
    string goldensDir,
    IReadOnlyDictionary<string, IReadOnlyList<string>> declared
  ) {
    var shown = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
    foreach (
      string path in Directory
        .EnumerateFiles(goldensDir, "*.json")
        .Order(StringComparer.Ordinal)
    )
      foreach (
        JProperty block in JObject.Parse(File.ReadAllText(path)).Properties()
      ) {
        if (!shown.TryGetValue(block.Name, out HashSet<string>? keys))
          shown[block.Name] = keys = new(StringComparer.Ordinal);
        keys.UnionWith(block.Value.Values<string>()!);
      }

    var findings = new List<string>();
    foreach (
      (string code, IReadOnlyList<string> keys) in declared.OrderBy(
        d => d.Key,
        StringComparer.Ordinal
      )
    ) {
      var pattern = new Regex(
        "^" + Regex.Escape(code).Replace(@"\*", ".*") + "$",
        RegexOptions.Compiled
      );
      HashSet<string> held =
      [
        .. shown.Where(s => pattern.IsMatch(s.Key)).SelectMany(s => s.Value),
      ];
      foreach (string key in keys.Where(k => !held.Contains(k)))
        findings.Add($"{code} declares {key}: no setup shows it");
    }
    return findings;
  }
}
