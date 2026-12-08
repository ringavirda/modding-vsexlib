using ExpandedLib.Assembling;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.DevTools;

/// <summary>The hand-assembly server's way into the play recorder.</summary>
internal static class RecorderAssembly {
  /// <summary>Tells the recorder of <paramref name="player"/> a gesture was done; nothing when the player is not recording or the game is older than the recorder.</summary>
  /// <param name="gesture">The gesture: fix, takeoff, fit, cap, captakeoff or key.</param>
  /// <param name="cell">The cell the gesture was done at.</param>
  /// <param name="code">The code of the part it was done with; null for none.</param>
  /// <param name="refusal">The refusal the gesture got; null when it was done.</param>
  internal static void Gesture(
    IWorldAccessor world,
    IPlayer player,
    string gesture,
    BlockPos cell,
    string? code,
    AssemblyResult? refusal
  ) {
#if GAME_GE_1_22
    if (
      player is IServerPlayer server
      && world.Api.ModLoader.GetModSystem<PlayRecorderModSystem>()
        is { } recorder
    )
      recorder.Assembled(server, gesture, cell, code, refusal?.Code ?? "ok");
#endif
  }
}
