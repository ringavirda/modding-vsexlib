using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Helpers;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>The handbook text pages a repository ships: a descriptor at
/// <c>assets/&lt;domain&gt;/config/handbook/&lt;page&gt;.json</c> and, per language, its text at
/// <c>assets/&lt;domain&gt;/handbook/&lt;language&gt;/&lt;page&gt;.vtml</c>.</summary>
/// <remarks>A domain's languages are those of its <c>lang/</c> files and of its <c>handbook/</c>
/// folders.</remarks>
public static class HandbookFiles {
  private static readonly Regex PageLink = new(
    @"handbook://([^""'\\\s<>)]+)",
    RegexOptions.Compiled
  );

  #region Discovery

  /// <summary>Every mod asset domain that ships handbook descriptors or page files, in
  /// order.</summary>
  [CheckHelper("lists the domains that ship handbook pages")]
  public static IReadOnlyList<string> Domains() =>
    RepoPaths
      .AllAssetTrees()
      .Where(d =>
        Directory.Exists(Path.Combine(d, "config", "handbook"))
        || Directory.Exists(Path.Combine(d, HandbookPageFiles.Folder))
      )
      .Select(d => new DirectoryInfo(d).Name)
      .OrderBy(d => d, StringComparer.Ordinal)
      .ToList();

  /// <summary>The texts of <paramref name="domain"/>'s page files in
  /// <paramref name="language"/>, as the page shows them, keyed by page name. No English fallback:
  /// a page with no file in the language is absent.</summary>
  [CheckHelper("reads the page files of one language")]
  public static IReadOnlyDictionary<string, string> Texts(
    string domain,
    string language
  ) =>
    Files(domain, language)
      .ToDictionary(
        f => f.Key,
        f => HandbookPageFiles.Text(File.ReadAllText(f.Value))
      );

  #endregion

  #region Parity

  /// <summary>Everything wrong with <paramref name="domain"/>'s handbook pages.</summary>
  /// <remarks>Reported: a page missing in one of the domain's languages, a page file no descriptor
  /// names, a descriptor whose <c>text</c> key its page files replace, and a <c>handbook://</c> link
  /// to a page code no descriptor of the repository carries. Links to <c>item-</c> and <c>block-</c>
  /// pages are not read. A descriptor with a <c>text</c> key and no page file in any language is a
  /// lang page and needs none.</remarks>
  /// <param name="domain">The asset domain.</param>
  /// <param name="externalPages">Page codes a link may name that no mod of the repository ships,
  /// such as a dependency's or the game's.</param>
  /// <returns>Empty when the pages are whole.</returns>
  public static IReadOnlyList<string> Problems(
    string domain,
    params string[] externalPages
  ) {
    SortedDictionary<string, JObject> descriptors = Descriptors(domain);
    IReadOnlyList<string> languages = Languages(domain);
    var files = languages.ToDictionary(
      language => language,
      language => Files(domain, language)
    );
    var codes = new HashSet<string>(externalPages);
    foreach (string tree in RepoPaths.AllAssetTrees())
      codes.UnionWith(
        Descriptors(new DirectoryInfo(tree).Name)
          .Values.Select(d => (string?)d["pageCode"])
          .OfType<string>()
      );

    var problems = new List<string>();
    foreach ((string page, JObject descriptor) in descriptors) {
      bool filed = files.Values.Any(f => f.ContainsKey(page));
      if (descriptor["text"] != null) {
        if (!filed)
          continue;
        problems.Add(
          $"{domain}: page {page} declares a 'text' key its page files replace"
        );
      }
      problems.AddRange(
        languages
          .Where(language => !files[language].ContainsKey(page))
          .Select(language =>
            $"{domain}: page {page} has no {HandbookPageFiles.Folder}/{language}/{page}.vtml"
          )
      );
    }

    foreach (string language in languages)
      foreach ((string page, string path) in files[language]) {
        if (!descriptors.ContainsKey(page))
          problems.Add(
            $"{domain}: {HandbookPageFiles.Folder}/{language}/{page}.vtml has no config/handbook/{page}.json"
          );
        problems.AddRange(
          PageLink
            .Matches(File.ReadAllText(path))
            .Select(m => m.Groups[1].Value)
            .Where(target =>
              !target.StartsWith("item-", StringComparison.Ordinal)
              && !target.StartsWith("block-", StringComparison.Ordinal)
              && !codes.Contains(target)
            )
            .Select(target =>
              $"{domain}: {language}/{page}.vtml links handbook://{target}, which no page has"
            )
        );
      }

    return problems;
  }

  #endregion

  #region Paths

  private static IReadOnlyList<string> Languages(string domain) {
    string assets = RepoPaths.Assets(domain);
    string lang = Path.Combine(assets, "lang");
    string pages = Path.Combine(assets, HandbookPageFiles.Folder);
    IEnumerable<string> languages = Directory.Exists(lang)
      ? Directory
        .EnumerateFiles(lang, "*.json")
        .Select(f => Path.GetFileNameWithoutExtension(f))
        .Where(n => !n.StartsWith("worldconfig-", StringComparison.Ordinal))
      : [];
    if (Directory.Exists(pages))
      languages = languages.Concat(
        Directory.EnumerateDirectories(pages).Select(d => Path.GetFileName(d))
      );
    return [.. languages.Distinct().Order(StringComparer.Ordinal)];
  }

  private static SortedDictionary<string, string> Files(
    string domain,
    string language
  ) =>
    ByName(
      Path.Combine(
        RepoPaths.Assets(domain),
        HandbookPageFiles.Folder,
        language
      ),
      ".vtml"
    );

  private static SortedDictionary<string, JObject> Descriptors(string domain) =>
    new(
      ByName(
          Path.Combine(RepoPaths.Assets(domain), "config", "handbook"),
          ".json"
        )
        .ToDictionary(
          f => f.Key,
          f => JObject.Parse(File.ReadAllText(f.Value))
        ),
      StringComparer.Ordinal
    );

  // Files under `dir` with `extension`, keyed by their '/'-separated path below it without it.
  private static SortedDictionary<string, string> ByName(
    string dir,
    string extension
  ) {
    var byName = new SortedDictionary<string, string>(StringComparer.Ordinal);
    if (!Directory.Exists(dir))
      return byName;

    foreach (
      string file in Directory.EnumerateFiles(
        dir,
        "*" + extension,
        SearchOption.AllDirectories
      )
    )
      byName[
        Path.GetRelativePath(dir, file)[..^extension.Length].Replace('\\', '/')
      ] = file;
    return byName;
  }

  #endregion
}
