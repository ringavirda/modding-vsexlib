using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.Server;

namespace ExpandedLib.Testing.Live;

/// <summary>The in-game errors the server sends the scenario player, recorded by a postfix on
/// <c>ServerPlayer.SendIngameError</c> and cleared before each step that is no <c>expect</c>.</summary>
[HarmonyPatch(typeof(ServerPlayer), nameof(ServerPlayer.SendIngameError))]
internal static class ScenarioRefusals {
  private static readonly object Gate = new();
  private static readonly List<(string Code, string? Message)> Sent = [];

  /// <summary>The errors sent since the last <see cref="Clear"/>, in order.</summary>
  public static IReadOnlyList<(string Code, string? Message)> Since {
    get {
      lock (Gate)
        return [.. Sent];
    }
  }

  /// <summary>Forgets every error recorded so far.</summary>
  public static void Clear() {
    lock (Gate)
      Sent.Clear();
  }

  [HarmonyPostfix]
  private static void Record(
    ServerPlayer __instance,
    string code,
    string? message
  ) {
    if (__instance.PlayerUID != ScenarioPlayer.Uid)
      return;
    lock (Gate)
      Sent.Add((code, message));
  }
}
