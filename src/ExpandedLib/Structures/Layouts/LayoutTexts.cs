using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ExpandedLib.Structures;

/// <summary>The text of every layout file of the loaded world, read once after the asset patches, so a block
/// finds its layout with no api at hand. Process-wide: a singleplayer client reads its own server's
/// (<see cref="Registries.ExWorldState.ResetsOnLoad"/>).</summary>
internal static class LayoutTexts {
  private const string Folder = "layouts";

  private static volatile Dictionary<string, string> _texts = [];
  private static volatile ILogger? _logger;
  private static readonly ConcurrentDictionary<string, byte> _logged = new();

  /// <summary>Gives the text of a file no world has loaded, or null; the harness reads the repository's
  /// assets here. Null in the game.</summary>
  internal static System.Func<AssetLocation, string?>? Fallback { get; set; }

  /// <summary>The asset category of the <c>layouts/</c> folder, loaded on both sides and registered by the
  /// first call. The asset manager compares categories by reference, so it is never made twice. Called from
  /// <c>StartPre</c>, before the manager indexes the mods' assets.</summary>
  internal static AssetCategory Category() =>
    AssetCategory.FromCode(Folder)
    ?? new AssetCategory(Folder, true, EnumAppSide.Universal);

  /// <summary>Reads every layout file of every domain and keeps <paramref name="api"/>'s logger for the
  /// blocks that fail.</summary>
  internal static void Load(ICoreAPI api) {
    var texts = new Dictionary<string, string>();
    foreach (IAsset asset in api.Assets.GetMany(Folder + "/") ?? [])
      texts[asset.Location.ToString()] = asset.ToText();
    _logger = api.Logger;
    _texts = texts;
  }

  /// <summary>Forgets the files and the logged failures of the previous world.</summary>
  internal static void ResetForWorld() {
    _texts = [];
    _logger = null;
    _logged.Clear();
  }

  /// <returns>The file's text, or null when there is no such file.</returns>
  internal static string? Read(AssetLocation location) =>
    _texts.TryGetValue(location.ToString(), out string? text)
      ? text
      : Fallback?.Invoke(location);

  /// <summary>Logs a failure once per world, however many variants of the block share it.</summary>
  /// <param name="logger">Null for the logger of the world that loaded the files.</param>
  internal static void Log(
    Block block,
    LayoutException failure,
    ILogger? logger = null
  ) {
    if ((logger ?? _logger) is { } log && _logged.TryAdd(failure.Message, 0))
      log.Error("[exlib] {0}: {1}", block.Code, failure.Message);
  }
}
