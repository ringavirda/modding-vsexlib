using System.ComponentModel;
using Vintagestory.API.Client;
using Vintagestory.API.Server;

namespace ExpandedLib.Helpers;

/// <summary>A one-line message on the screen where the game's error line sits, in the parchment colour
/// of its discovery text: for what a player was told rather than refused ("Made 2x ...", "Next: ...").
/// A new line replaces the one showing at once, with no shake and no queue, and stays about five seconds.
/// It blanks the game's error line while it shows, and the game's next error line clears it.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ExNotice {
  /// <summary>Shows <paramref name="text"/> to <paramref name="player"/> as a notice line. Runs on the
  /// server; does nothing when the player has no entity in a world, or exlib's notice system is not loaded.</summary>
  /// <param name="player">The player to show the line to.</param>
  /// <param name="code">What the line is about, as the code of <c>SendIngameError</c>; carried to the client with the text.</param>
  /// <param name="text">The line, already in the player's language.</param>
  public static void Send(IServerPlayer player, string code, string text) =>
    player
      .Entity?.World?.Api.ModLoader.GetModSystem<ExNoticeModSystem>()
      ?.SendTo(player, code, text);

  /// <summary>Shows <paramref name="text"/> as a notice line on this client, replacing the one showing.
  /// Runs on the client; does nothing when exlib's notice system is not loaded.</summary>
  /// <param name="capi">The client api.</param>
  /// <param name="code">What the line is about.</param>
  /// <param name="text">The line, already in the player's language.</param>
  public static void Show(ICoreClientAPI capi, string code, string text) {
    ExNoticeModSystem? system =
      capi.ModLoader.GetModSystem<ExNoticeModSystem>();
    if (system == null)
      return;
    capi.TriggerIngameError(system, "", "");
    system.Line.Set(code, text, capi.InWorldEllapsedMilliseconds);
  }
}
