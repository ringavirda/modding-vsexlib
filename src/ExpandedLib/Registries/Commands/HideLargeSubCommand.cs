using System.Linq;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Registries;

/// <summary>
/// Attaches <c>.exmod hidelarge [off|on]</c> to the shared <c>.exmod</c> root: shows or sets whether large
/// objects are hidden in the hand, persisted through <see cref="ExPreferences"/>. Client-only.
/// </summary>
[SubCommandRegister(Side = EnumAppSide.Client)]
internal sealed class HideLargeSubCommand : IExSubCommand {
  public string ParentName => "exmod";

  public void Register(ICoreAPI api, Mod mod, IChatCommand parent) {
    var capi = (ICoreClientAPI)api;
    var pref = ExPreferences.Find("hidelarge") ?? new HideLargePreference();

    parent
      .BeginSubCommand(pref.Key)
      .WithDescription(Lang.Get("exlib:command-hidelarge-desc"))
      .WithArgs(capi.ChatCommands.Parsers.OptionalWord("value"))
      .HandleWith(args =>
        Dispatch(capi.World.Player.PlayerUID, pref, args[0] as string)
      )
      .EndSubCommand();
  }

  /// <summary>The command's logic with fluent arg parsing stripped, callable directly by a test.</summary>
  internal static TextCommandResult Dispatch(
    string playerUid,
    IExPreference pref,
    string? rawWord
  ) {
    string? word = rawWord?.ToLowerInvariant();
    string label = Lang.Get("exlib:pref-hidelarge-label");

    if (string.IsNullOrEmpty(word))
      return TextCommandResult.Success(
        Lang.Get(
          "exlib:command-pref-current",
          label,
          Lang.Get(
            "exlib:pref-hidelarge-"
              + ExPreferences.GetForPlayer(playerUid, pref.Key)
          )
        )
      );

    if (!pref.Options.Contains(word))
      return TextCommandResult.Error(
        Lang.Get(
          "exlib:command-pref-invalid",
          word,
          label,
          string.Join(", ", pref.Options)
        )
      );

    ExPreferences.SetForPlayer(playerUid, pref.Key, word);
    return TextCommandResult.Success(
      Lang.Get(
        "exlib:command-pref-set",
        label,
        Lang.Get("exlib:pref-hidelarge-" + word)
      )
    );
  }
}
