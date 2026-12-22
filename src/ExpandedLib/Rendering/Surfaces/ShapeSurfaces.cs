using System.Collections.Concurrent;
using System.Collections.Generic;
using ExpandedLib.Helpers;
using Vintagestory.API.Common;

namespace ExpandedLib.Rendering;

/// <summary>A block whose renderers read surface files. Each use it returns is checked once the assets are
/// loaded.</summary>
public interface ISurfaceSource {
  /// <summary>The surface files this block variant reads, each with what its code supplies and asks of it.</summary>
  IEnumerable<SurfaceUse> SurfaceUses();
}

/// <summary>One shape's surfaces as a block reads them.</summary>
/// <param name="Shape">The shape, as a blocktype names it.</param>
/// <param name="Context">The names the code supplies and reads; its <c>Elements</c> are filled from the
/// shape by the load check.</param>
/// <param name="File">The surfaces file when the shape's own path does not name it, or null.</param>
public sealed record SurfaceUse(
  AssetLocation Shape,
  SurfaceContext Context,
  AssetLocation? File = null
);

/// <summary>The surfaces of the loaded world's shapes, read from <c>surfaces/</c> after the asset patches.
/// Process-wide: a singleplayer client reads its own server's
/// (<see cref="Registries.ExWorldState.ResetsOnLoad"/>).</summary>
public static class ShapeSurfaces {
  private const string Folder = "surfaces";

  private static volatile Dictionary<string, string> _texts = [];
  private static readonly ConcurrentDictionary<string, SurfaceAsset> _read =
    new();

  /// <summary>Gives the text of a file no world has loaded, or null; the harness reads the repository's
  /// assets here. Null in the game.</summary>
  internal static System.Func<AssetLocation, string?>? Fallback { get; set; }

  /// <summary>The surfaces of <paramref name="shape"/>. The same object until the next world.</summary>
  /// <param name="shape">The shape, as a blocktype names it.</param>
  /// <param name="file">The surfaces file's asset location, or null for the one at the shape's path.</param>
  /// <exception cref="SurfaceException">There is no such file, or it is not a surface file.</exception>
  public static SurfaceAsset For(
    AssetLocation shape,
    AssetLocation? file = null
  ) {
    AssetLocation at = file ?? SurfaceLoader.Locate(shape);
    return _read.GetOrAdd(at.ToString(), _ => Read(at, null));
  }

  /// <summary>Reads a surfaces file of the loaded world and checks it against <paramref name="context"/>, afresh at each call.</summary>
  /// <param name="at">The file's asset location.</param>
  /// <param name="context">The names the code supplies and reads, or null to check the file's form alone.</param>
  /// <exception cref="SurfaceException">There is no such file, it is not a surface file, or a name of it or of <paramref name="context"/> has no counterpart in the other.</exception>
  internal static SurfaceAsset Read(
    AssetLocation at,
    SurfaceContext? context
  ) =>
    SurfaceLoader.Load(
      Text(at) ?? throw new SurfaceException(at.ToString(), "", "is missing"),
      at.ToString(),
      context
    );

  private static string? Text(AssetLocation at) =>
    _texts.TryGetValue(at.ToString(), out string? text)
      ? text
      : Fallback?.Invoke(at);

  /// <summary>Registers the asset category of <c>surfaces/</c>, loaded on both sides.</summary>
  internal static AssetCategory Category() =>
    AssetCategory.categories.TryGetValue(Folder, out AssetCategory? known)
      ? known
      : new AssetCategory(Folder, false, EnumAppSide.Universal);

  internal static void Load(ICoreAPI api) {
    var texts = new Dictionary<string, string>();
    foreach (IAsset asset in api.Assets.GetMany($"{Folder}/") ?? [])
      texts[asset.Location.ToString()] = asset.ToText();
    _texts = texts;
    _read.Clear();
  }

  /// <summary>Checks the surface file of every <see cref="ISurfaceSource"/> block against the block's names
  /// and the shape's elements, and logs each failure once. A shape whose asset is not loaded has its elements
  /// unchecked.</summary>
  internal static void Check(ICoreAPI api) {
    var logged = new HashSet<string>();
    foreach (Block block in api.World.Blocks ?? []) {
      if (block is not ISurfaceSource source || block.Code == null)
        continue;
      foreach (SurfaceUse use in source.SurfaceUses()) {
        AssetLocation at = use.File ?? SurfaceLoader.Locate(use.Shape);
        AssetLocation shapeAt = use
          .Shape.Clone()
          .WithPathPrefixOnce("shapes/")
          .WithPathAppendixOnce(".json");
        try {
          Read(
            at,
            ExMeshCache.LoadShape(api, shapeAt) is { } shape
              ? use.Context with {
                Elements = SurfaceContext.ElementsOf(shape),
              }
              : use.Context
          );
        } catch (SurfaceException failure) {
          if (logged.Add(failure.Message))
            api.Logger.Error("[exlib] {0}: {1}", block.Code, failure.Message);
        }
      }
    }
  }

  /// <summary>Drops the last world's files and what was read of them.</summary>
  internal static void ResetForWorld() {
    _texts = [];
    _read.Clear();
  }
}
