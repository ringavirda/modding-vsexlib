#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Recording;

/// <summary>Something on the client that draws a placing projection, as the play recorder reads it.</summary>
internal interface IPlacingProjection
{
  /// <summary>What is drawn now, as the fields of a <c>projection</c> entry; null when nothing is. Reads only,
  /// on the main thread, and changes nothing that is drawn.</summary>
  JObject? Drawn();
}

/// <summary>The registration and the shared fields of <see cref="IPlacingProjection"/>.</summary>
internal static class PlacingProjections
{
  private static readonly ConditionalWeakTable<
    ICoreClientAPI,
    List<IPlacingProjection>
  > Tables = new();
  private static readonly object Gate = new();

  /// <summary>Lists <paramref name="source"/> for the recorder, for as long as the client lives.</summary>
  internal static void Register(ICoreClientAPI capi, IPlacingProjection source)
  {
    lock (Gate)
      Tables.GetOrCreateValue(capi).Add(source);
  }

  /// <summary>The sources registered for <paramref name="capi"/>, in registration order; empty when none.</summary>
  internal static IReadOnlyList<IPlacingProjection> Of(ICoreClientAPI capi)
  {
    lock (Gate)
      return Tables.TryGetValue(capi, out List<IPlacingProjection>? list)
        ? [.. list]
        : [];
  }

  /// <summary>A cell as <c>[x, y, z]</c> in world coordinates.</summary>
  internal static JArray Cell(BlockPos pos) => new(pos.X, pos.Y, pos.Z);

  /// <summary>Cells as <see cref="Cell"/> writes them, in the order given.</summary>
  internal static JArray Cells(IEnumerable<BlockPos> cells) =>
    new(cells.Select(Cell));

  /// <summary><c>refused</c>, else <c>short</c>, else <c>fits</c>.</summary>
  internal static string State(bool refused, bool isShort = false) =>
    refused ? "refused"
    : isShort ? "short"
    : "fits";
}
#endif
