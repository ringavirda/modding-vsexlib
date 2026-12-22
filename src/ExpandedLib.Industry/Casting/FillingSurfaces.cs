using System;
using System.Threading;
using ExpandedLib.Rendering;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Casting;

/// <summary>The one surfaces file every filling's metal is drawn by, read once per world. Process-wide: a singleplayer client reads its own server's (<see cref="Registries.ExWorldState.ResetsOnLoad"/>).</summary>
internal static class FillingSurfaces {
  /// <summary>The surfaces file's asset location.</summary>
  public static readonly AssetLocation File = new(
    "exlib",
    "surfaces/casting/filling.json"
  );

  /// <summary>The region of the castings, one index to a piece.</summary>
  public const string Piece = "piece";

  /// <summary>The region of the cuts the metal runs through.</summary>
  public const string Feed = "feed";

  // The elements are the parts every filling with metal has.
  private static readonly SurfaceContext Context = new(
    ["level", "metal", "temperature"],
    [Piece, Feed],
    [
      FillingShape.MetalGroup,
      $"{FillingShape.MetalGroup}/Piece1",
      $"{FillingShape.MetalGroup}/Tap",
    ]
  );

  private static volatile Lazy<(SurfaceAsset? Read, string? Fault)> _file =
    Unread();

  /// <summary>Reads the loaded world's file.</summary>
  /// <returns>What is wrong with it, or null.</returns>
  public static string? Load() {
    ResetForWorld();
    return _file.Value.Fault;
  }

  /// <summary>The height in voxels at which a region draws metal of a level.</summary>
  /// <param name="region"><see cref="Piece"/> or <see cref="Feed"/>.</param>
  /// <param name="level">The height the metal stands at, in voxels of the filling's frame.</param>
  /// <returns><paramref name="level"/> itself when the file cannot be read.</returns>
  public static float Stand(string region, float level) =>
    _file.Value.Read?.Region(region).Fill is { } fill
      ? fill.From + fill.Rise * level
      : level;

  /// <summary>Drops the last world's file.</summary>
  public static void ResetForWorld() => _file = Unread();

  private static Lazy<(SurfaceAsset?, string?)> Unread() =>
    new(
      () => {
        try {
          return (ShapeSurfaces.Read(File, Context), null);
        } catch (SurfaceException failure) {
          return (null, failure.Message);
        }
      },
      LazyThreadSafetyMode.ExecutionAndPublication
    );
}
