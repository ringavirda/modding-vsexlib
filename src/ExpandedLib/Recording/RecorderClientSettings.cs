#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;

namespace ExpandedLib.Recording;

/// <summary>The client settings a recording holds: the language, the screen and the graphics options that
/// change how blocks draw, read through the public <see cref="ISettings"/>.</summary>
internal static class RecorderClientSettings
{
  /// <summary>Which <see cref="ISettings"/> accessor holds a key.</summary>
  public enum Kind
  {
    Bool,
    Int,
    Float,
    String,
  }

  /// <summary>The settings key and its kind; the keys are the game's own, the names its settings file
  /// uses.</summary>
  public static readonly IReadOnlyList<(string Key, Kind Kind)> Table =
  [
    ("language", Kind.String),
    ("guiScale", Kind.Float),
    ("viewDistance", Kind.Int),
    ("graphicsPresetId", Kind.Int),
    ("smoothShadows", Kind.Bool),
    ("ssaoQuality", Kind.Int),
    ("shadowMapQuality", Kind.Int),
    ("lodBias", Kind.Float),
    ("lodBiasFar", Kind.Float),
    ("wavingStuff", Kind.Bool),
    ("liquidFoamAndShinyEffect", Kind.Bool),
    ("mipmapLevel", Kind.Int),
    ("occlusionculling", Kind.Bool),
    ("highQualityAnimations", Kind.Bool),
    ("renderMetaBlocks", Kind.Bool),
    ("transparentRenderPass", Kind.Bool),
    ("maxDynamicLights", Kind.Int),
    ("selectedBlockOutline", Kind.Bool),
    ("ssaa", Kind.Float),
    ("fxaa", Kind.Bool),
    ("bloom", Kind.Bool),
    ("godRays", Kind.Int),
    ("showBlockInfoHud", Kind.Bool),
    ("showBlockInteractionHelp", Kind.Bool),
  ];

  /// <summary>Reads every key of <see cref="Table"/>.</summary>
  /// <param name="settings">The client's settings.</param>
  /// <returns>An object of key to value, in table order. A throwing read propagates.</returns>
  public static JObject Read(ISettings settings)
  {
    var result = new JObject();
    foreach ((string key, Kind kind) in Table)
      result[key] = kind switch
      {
        Kind.Bool => settings.Bool[key],
        Kind.Int => settings.Int[key],
        Kind.Float => settings.Float[key],
        _ => settings.String[key],
      };
    return result;
  }

  /// <summary>Watches every key of <see cref="Table"/>.</summary>
  /// <param name="settings">The client's settings.</param>
  /// <param name="changed">Called with the key and its new value each time the game raises a change; it may run on
  /// any thread and sees an equal value too.</param>
  /// <returns>The action that removes every watcher added.</returns>
  public static Action Watch(ISettings settings, Action<string, JToken> changed)
  {
    var removers = new List<Action>();
    foreach ((string key, Kind kind) in Table)
      removers.Add(
        kind switch
        {
          Kind.Bool => Watch(settings.Bool, key, changed),
          Kind.Int => Watch(settings.Int, key, changed),
          Kind.Float => Watch(settings.Float, key, changed),
          _ => Watch(settings.String, key, changed),
        }
      );
    return () => removers.ForEach(remove => remove());
  }

  private static Action Watch<T>(
    ISettingsClass<T> values,
    string key,
    Action<string, JToken> changed
  )
  {
    OnSettingsChanged<T> handler = value =>
      changed(key, new JValue((object?)value));
    values.AddWatcher(key, handler);
    return () => values.RemoveWatcher(key, handler);
  }
}
#endif
