using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Casting;

/// <summary>The fillings the loaded world's patterns press, each read once from its shape after the asset patches.
/// Process-wide: a singleplayer client reads its own server's
/// (<see cref="Registries.ExWorldState.ResetsOnLoad"/>).</summary>
public static class FillingShapes {
  private static readonly ConcurrentDictionary<
    string,
    (FillingShape? Shape, string? Error)
  > _read = new();

  /// <summary>Gives the text of a shape no world has loaded, or null; the harness reads the repository's
  /// assets here. Null in the game.</summary>
  internal static System.Func<AssetLocation, string?>? Fallback { get; set; }

  /// <summary>The shape asset of the filling that is fed from the right.</summary>
  /// <param name="shape">The filling's shape asset, as a pattern names it.</param>
  public static string RightOf(string shape) => shape + "-right";

  /// <summary>The metal of a filling.</summary>
  /// <param name="shape">The shape asset, as a pattern names it.</param>
  /// <param name="error">What is wrong with the file; null when the filling is returned, or when there is no such file.</param>
  /// <returns>Null when the file is missing or cannot be read.</returns>
  public static FillingShape? For(string shape, out string? error) {
    (FillingShape? read, error) = _read.GetOrAdd(
      At(shape).ToString(),
      _ => Read(At(shape), Fallback?.Invoke(At(shape)))
    );
    return read;
  }

  /// <summary>Reads the filling and the right twin of every station entry of <paramref name="collectibles"/>.</summary>
  internal static void Load(
    ICoreAPI api,
    IEnumerable<CollectibleObject?> collectibles
  ) {
    _read.Clear();
    string[] shapes =
    [
      .. collectibles
        .Where(CastingPatterns.IsPattern)
        .SelectMany(c =>
          c!.Attributes[MoldSpec.AttributeKey]["stations"].AsArray() ?? []
        )
        .Select(s => s["shape"].AsString(""))
        .Where(s => !string.IsNullOrWhiteSpace(s))
        .SelectMany(s => new[] { s, RightOf(s) })
        .Distinct(),
    ];
    Parallel.ForEach(
      shapes
        .Select(At)
        .Select(at => (At: at, Text: api.Assets.TryGet(at)?.ToText())),
      shape => _read[shape.At.ToString()] = Read(shape.At, shape.Text)
    );
  }

  /// <summary>Stands the text of a shape no file holds, or none with a null <paramref name="text"/>, until the next world loads.</summary>
  internal static void Declare(string shape, string? text) =>
    _read[At(shape).ToString()] = Read(At(shape), text);

  /// <summary>Drops the last world's fillings.</summary>
  internal static void ResetForWorld() => _read.Clear();

  private static AssetLocation At(string shape) =>
    new AssetLocation(shape)
      .WithPathPrefixOnce("shapes/")
      .WithPathAppendixOnce(".json");

  private static (FillingShape?, string?) Read(AssetLocation at, string? text) {
    if (text == null)
      return (null, null);
    FillingShape.TryRead(
      text,
      at.ToString(),
      out FillingShape? shape,
      out string? error
    );
    return (shape, error);
  }
}
