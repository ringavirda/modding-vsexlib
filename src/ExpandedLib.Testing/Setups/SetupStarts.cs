#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Scenarios;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Config;

namespace ExpandedLib.Testing;

/// <summary>
/// The start check of a folder of setup files: over one loaded world, whether every code, recipe,
/// control, stage, member and method a file names still exists. Nothing is placed or played
/// (setups.md, The start check).
/// </summary>
public sealed class SetupStarts : IDisposable
{
  private readonly SetupScene _loaded;
  private readonly SetupRunOptions _options;
  private readonly ITranslationService _lang;

  private SetupStarts(
    SetupScene loaded,
    SetupRunOptions options,
    ITranslationService lang
  )
  {
    _lang = lang;
    _loaded = loaded;
    _options = options;
  }

  /// <summary>Loads one world with the mods and every <c>game:</c> code the files of
  /// <paramref name="folder"/> name. A file the reader refuses adds nothing; <see cref="Faults"/>
  /// reports it.</summary>
  /// <param name="folder">A folder of setup files.</param>
  /// <param name="options">The mod folders and load hooks, as <see cref="SetupCases.Run"/> takes
  /// them.</param>
  /// <returns>The check; its world is released by <see cref="Dispose"/>.</returns>
  /// <exception cref="DirectoryNotFoundException"><paramref name="folder"/> does not exist.</exception>
  /// <exception cref="InvalidOperationException">The mods do not load.</exception>
  public static SetupStarts Load(string folder, SetupRunOptions options)
  {
    ArgumentNullException.ThrowIfNull(options);
    var mods = new List<string>();
    var codes = new SortedSet<string>(StringComparer.Ordinal);
    foreach (string path in Files(folder))
    {
      try
      {
        SetupFile file = SetupFile.Load(path);
        mods.AddRange(file.Mods.Except(mods));
      }
      catch (Exception e)
        when (e is InvalidOperationException or SetupFileException)
      {
        continue;
      }
      foreach (
        JToken token in JObject.Parse(File.ReadAllText(path)).Descendants()
      )
        if (
          (
            token is JProperty key ? key.Name
            : token is JValue { Value: string text } ? text
            : null
          )
            is { } code
          && code.StartsWith("game:", StringComparison.Ordinal)
        )
          codes.Add(code);
    }
    var all = new JObject
    {
      ["setup"] = "start-check",
      ["description"] = "The world of the start check.",
      ["mods"] = new JArray(mods),
      ["load"] = new JArray(codes),
      ["recipes"] = true,
      ["steps"] = new JArray(),
      ["seconds"] = 10,
      ["record"] = new JObject(),
    };
    string[] folders = [.. mods.Select(options.ModFolder)];
    return new SetupStarts(
      SetupScene.Build(
        SetupFile.Parse(all.ToString(), "start-check"),
        folders,
        options.AfterLoad,
        options.BeforeLoad
      ),
      options,
      RealLang.English(folders)
    );
  }

  /// <summary>One row per <c>*.json</c> file directly in <paramref name="folder"/>, in name order,
  /// whether or not the reader takes it.</summary>
  /// <param name="folder">A folder of setup files.</param>
  /// <returns>One argument array per row, holding the file name without its extension.</returns>
  /// <exception cref="DirectoryNotFoundException"><paramref name="folder"/> does not exist.</exception>
  public static IEnumerable<object[]> Rows(string folder) =>
    Files(folder)
      .Select(p => new object[] { Path.GetFileNameWithoutExtension(p) });

  /// <summary>Every fault of the file's main case and of each variant.</summary>
  /// <param name="path">The setup file.</param>
  /// <returns>The faults, each naming where in the file; empty when every case can start.</returns>
  /// <exception cref="IOException">The file cannot be read.</exception>
  public IReadOnlyList<string> Faults(string path)
  {
    var faults = new List<string>();
    try
    {
      SetupFile file = SetupFile.Load(path);
      faults.AddRange(Of(file, path));
      foreach (string variant in file.VariantNames)
        faults.AddRange(
          Of(file.ForVariant(variant), path)
            .Except(faults)
            .Select(f => $"{variant}: {f}")
        );
    }
    catch (Exception e)
      when (e is InvalidOperationException or SetupFileException)
    {
      faults.Add(e.Message);
    }
    return faults;
  }

  /// <summary>Releases the world.</summary>
  public void Dispose() => _loaded.Dispose();

  private IReadOnlyList<string> Of(SetupFile file, string path) =>
    SetupScene.StartFaults(
      file,
      _loaded,
      id => SetupCases.StageOf(id, path, _options),
      _options.DrawnControls ?? new HashSet<string>(),
      _lang
    );

  private static IEnumerable<string> Files(string folder) =>
    Directory
      .GetFiles(folder, "*.json")
      .OrderBy(p => p, StringComparer.Ordinal);
}
#endif
