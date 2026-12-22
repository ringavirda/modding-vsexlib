using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ExpandedLib.Testing;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Testing;

/// <summary>The game's own <see cref="TranslationService"/> loaded with the game's language files
/// and every mod's in the repository, so <see cref="Lang"/> answers as it does in the client:
/// an exact entry, else a wildcard entry, else the key. <see cref="TestLang"/> echoes every key
/// instead, which hides a key that has no entry.</summary>
public static class RealLang {
  /// <summary>Makes <paramref name="locale"/> the current language with a service loaded from
  /// the game's lang folders and the repository's mod asset trees. The default language is the same
  /// service, so a key of a mod the language lacks echoes itself instead of falling back to English;
  /// the game's own files are read in English first, as the game's fallback gives its gaps.
  /// <see cref="IDisposable.Dispose"/> puts the previous services and locale back.</summary>
  /// <param name="locale">A language code with a file in the folders read: en, ru or uk.</param>
  /// <exception cref="InvalidOperationException">The game install is not found.</exception>
  public static IDisposable Use(string locale) {
    string game =
      VsAssemblyResolver.InstallPath
      ?? throw new InvalidOperationException("The game install is not found.");
    TestLang.Init();
    var before = Lang.AvailableLanguages.ToDictionary(p => p.Key, p => p.Value);
    string previous = Lang.CurrentLocale;
    ITranslationService service = Load(locale, game);
    Lang.AvailableLanguages["en"] = service;
    Lang.AvailableLanguages[locale] = service;
    Lang.ChangeLanguage(locale);
    return new Restore(before, previous);
  }

  /// <summary>The English of the game, of exlib and of the mods in <paramref name="modFolders"/>. The
  /// current language is left alone.</summary>
  /// <param name="modFolders">Folders that hold a mod's <c>assets</c>.</param>
  /// <exception cref="InvalidOperationException">The game install is not found.</exception>
  internal static ITranslationService English(IEnumerable<string> modFolders) {
    string game =
      VsAssemblyResolver.InstallPath
      ?? throw new InvalidOperationException("The game install is not found.");
    return Load(
      "en",
      game,
      modFolders
        .Select(f => Path.Combine(f, "assets"))
        .Where(Directory.Exists)
        .SelectMany(Directory.GetDirectories)
    );
  }

  private static ITranslationService Load(
    string locale,
    string game,
    IEnumerable<string>? trees = null
  ) {
    var service = new TranslationService(locale, new RecordingLogger());
    Type type = typeof(TranslationService);
    object Field(string name) =>
      type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!
        .GetValue(service)!;
    MethodInfo load = type.GetMethod(
      "LoadEntries",
      BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance
    )!;
    var folders = new List<(string Domain, string Dir, string Locale)>();
    foreach (string tree in new[] { "game", "survival", "creative" })
      foreach (string from in new[] { "en", locale }.Distinct())
        folders.Add(("game", Path.Combine(game, "assets", tree, "lang"), from));
    foreach (
      string tree in (trees ?? RepoPaths.AllAssetTrees()).Append(
        RepoPaths.Assets("exlib")
      )
    )
      folders.Add((Path.GetFileName(tree), Path.Combine(tree, "lang"), locale));
    folders.Add(
      (
        "game",
        Path.Combine(RepoPaths.Assets("exlib"), "..", "game", "lang"),
        locale
      )
    );
    foreach ((string domain, string dir, string from) in folders.Distinct()) {
      string file = Path.Combine(dir, from + ".json");
      if (!File.Exists(file))
        continue;
      var entries = JsonConvert.DeserializeObject<Dictionary<string, string>>(
        File.ReadAllText(file)
      )!;
      load.Invoke(
        load.IsStatic ? null : service,
        [
          Field("entryCache"),
          Field("regexCache"),
          Field("wildcardCache"),
          entries,
          domain,
        ]
      );
    }
    type.GetField("loaded", BindingFlags.NonPublic | BindingFlags.Instance)!
      .SetValue(service, true);
    return service;
  }

  private sealed class Restore(
    Dictionary<string, ITranslationService> services,
    string locale
  ) : IDisposable {
    public void Dispose() {
      Lang.AvailableLanguages.Clear();
      foreach (var p in services)
        Lang.AvailableLanguages[p.Key] = p.Value;
      Lang.ChangeLanguage(locale);
    }
  }
}
