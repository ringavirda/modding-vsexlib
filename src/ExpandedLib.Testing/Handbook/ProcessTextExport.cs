using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Catalogues;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>
/// The process text generator's lists as the file the wiki build reads: for each collectible of one
/// domain, the routes that make it and the routes it goes into, in the words of the handbook list.
/// </summary>
public static class ProcessTextExport {
  /// <summary>True when <c>EXLIB_EXPORT_PROCESS_TEXT=1</c>.</summary>
  public static bool ExportRequested =>
    Environment.GetEnvironmentVariable("EXLIB_EXPORT_PROCESS_TEXT") == "1";

  /// <summary>The export of <paramref name="text"/> for the collectibles of <paramref name="domain"/>.</summary>
  /// <param name="text">A generator whose edges are built.</param>
  /// <param name="words">The lookups the lines are printed with; their language is the export's.</param>
  /// <param name="domain">The asset domain; a collectible is exported when its code starts with it and a colon.</param>
  /// <returns>An object of <c>domain</c> and <c>items</c>, the items keyed by full code in ordinal order.
  /// A collectible with no route either way is left out.</returns>
  public static JObject Build(
    ProcessText text,
    ProcessWords words,
    string domain
  ) {
    string[] codes =
    [
      .. text
        .Edges.Where(e => e.Process.Length > 0)
        .SelectMany(e => new[] { e.Input, e.Output })
        .Where(c =>
          c.StartsWith(domain + ":", StringComparison.OrdinalIgnoreCase)
        )
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(c => c, StringComparer.Ordinal),
    ];
    var items = new JObject();
    foreach (string code in codes) {
      var item = new JObject {
        ["createdBy"] = Lines(text.CreatedBy(code, words)),
        ["ingredientFor"] = Lines(text.IngredientFor(code, words)),
      };
      items[code] = item;
    }
    return new JObject { ["domain"] = domain, ["items"] = items };
  }

  /// <summary>The file the wiki reads for <paramref name="modId"/>: <c>wiki/_generated/process-text.json</c>
  /// under the mod's docs folder, or under <see cref="RepoPaths.Wiki"/> for exlib.</summary>
  /// <param name="modId">The mod id; <c>exlib</c> is the framework.</param>
  public static string PathOf(string modId) =>
    System.IO.Path.Combine(
      modId == "exlib"
        ? RepoPaths.Wiki
        : System.IO.Path.Combine(RepoPaths.Docs(modId), "wiki"),
      "_generated",
      "process-text.json"
    );

  /// <summary>Writes <paramref name="built"/> to <paramref name="path"/> when <see cref="ExportRequested"/>,
  /// else compares it with the file.</summary>
  /// <returns>Null when the file was written or matches; otherwise the problem.</returns>
  public static string? Check(string path, JObject built) {
    if (!ExportRequested)
      return Compare(path, built);
    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
    File.WriteAllText(path, Render(built));
    return null;
  }

  /// <summary>Compares <paramref name="built"/> with the file at <paramref name="path"/>.</summary>
  /// <returns>Null when the file matches; otherwise the problem.</returns>
  public static string? Compare(string path, JObject built) {
    string text = Render(built);
    if (!File.Exists(path))
      return $"{path} is missing; run with EXLIB_EXPORT_PROCESS_TEXT=1 to write it.";
    return File.ReadAllText(path).ReplaceLineEndings("\n") == text
      ? null
      : $"{path} differs from what the generator writes; run with EXLIB_EXPORT_PROCESS_TEXT=1 to write it.";
  }

  private static string Render(JObject built) =>
    built.ToString(Formatting.Indented) + "\n";

  private static JArray Lines(IReadOnlyList<ProcessListEntry> entries) =>
    [
      .. entries.Select(e => new JObject
      {
        ["head"] = e.Head,
        ["details"] = new JArray(e.Details),
      }),
    ];
}
