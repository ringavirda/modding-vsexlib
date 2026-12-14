#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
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
  /// <summary>Lists <paramref name="source"/> for the recorder, for as long as the client lives. Does nothing
  /// where the recorder's mod system is not loaded.</summary>
  internal static void Register(
    ICoreClientAPI capi,
    IPlacingProjection source
  ) =>
    capi
      .ModLoader?.GetModSystem<PlayRecorderModSystem>()
      ?.Projections.Add(source);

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
