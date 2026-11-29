#if GAME_GE_1_22
using System;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace ExpandedLib.Registries;

/// <summary>
/// Adds <c>/exmod record start|mark|stop</c>: records the player's actions and the world around them on
/// the server and the client (see <see cref="PlayRecorderModSystem"/>). Server-side; any player.
/// </summary>
internal static class RecordSubCommand
{
  /// <summary>The sub-command's name under <see cref="DevToolsCommands.Root"/>.</summary>
  internal const string Name = "record";

  /// <summary>Adds <c>record</c> and its <c>start</c>, <c>mark</c> and <c>stop</c> to <paramref name="root"/>.</summary>
  /// <param name="api">The server API whose chat commands carry the root.</param>
  /// <param name="recorder">The mod system the handlers drive.</param>
  /// <param name="root">The <c>/exmod</c> root.</param>
  internal static void Build(
    ICoreServerAPI api,
    PlayRecorderModSystem recorder,
    IChatCommand root
  )
  {
    var parsers = api.ChatCommands.Parsers;
    var pending = new RecordPending();

    root.BeginSubCommand(Name)
      .WithDescription(Lang.Get(RecorderLang.CommandRecordDesc))
      .BeginSubCommand("start")
      .WithDescription(Lang.Get(RecorderLang.CommandRecordStartDesc))
      .WithArgs(parsers.OptionalWord("choice"))
      .HandleWith(args =>
        args.Caller?.Player is IServerPlayer player
          ? DispatchStart(
            recorder,
            pending,
            player,
            (string?)args[0],
            PlayRecorderModSystem.Allowed(),
            api.World.ElapsedMilliseconds,
            args.LanguageCode
          )
          : Callerless(args.LanguageCode)
      )
      .EndSubCommand()
      .BeginSubCommand("mark")
      .WithDescription(Lang.Get(RecorderLang.CommandRecordMarkDesc))
      .WithArgs(parsers.OptionalAll("note"))
      .HandleWith(args =>
        args.Caller?.Player is IServerPlayer player
          ? DispatchMark(
            recorder,
            player,
            (string?)args[0] ?? "",
            args.LanguageCode
          )
          : Callerless(args.LanguageCode)
      )
      .EndSubCommand()
      .BeginSubCommand("stop")
      .WithDescription(Lang.Get(RecorderLang.CommandRecordStopDesc))
      .HandleWith(args =>
        args.Caller?.Player is IServerPlayer player
          ? DispatchStop(recorder, player, args.LanguageCode)
          : Callerless(args.LanguageCode)
      )
      .EndSubCommand()
      .EndSubCommand();
  }

  private static TextCommandResult Callerless(string lang) =>
    TextCommandResult.Success(
      Lang.GetL(lang, RecorderLang.CommandRecordPlayer)
    );

  /// <summary>The <c>start</c> logic with fluent arg parsing stripped, callable directly by a test.</summary>
  /// <param name="pending">The prompts shown by this command.</param>
  /// <param name="choice">For a player in creative mode or with <c>controlserver</c>, <c>touched</c> records touched
  /// blocks only and anything else everything, at once. For any other, <c>all</c> or <c>touched</c> begins within a
  /// minute of the prompt; anything else shows it.</param>
  /// <param name="allowed">The <c>AllowPlayRecorder</c> switch; false refuses.</param>
  /// <param name="nowMs">The world's elapsed milliseconds.</param>
  /// <param name="lang">Language of the reply.</param>
  internal static TextCommandResult DispatchStart(
    PlayRecorderModSystem recorder,
    RecordPending pending,
    IServerPlayer player,
    string? choice,
    bool allowed,
    long nowMs,
    string lang
  )
  {
    if (!allowed)
      return TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordOff)
      );
    if (recorder.IsRecording(player))
      return TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordRunning)
      );
    if (!MustBeAsked(player))
      choice =
        choice == RecordPrompt.Touched
          ? RecordPrompt.Touched
          : RecordPrompt.All;
    else if (
      !RecordPrompt.IsChoice(choice) || !pending.Take(player.PlayerUID, nowMs)
    )
    {
      pending.Arm(player.PlayerUID, nowMs);
      return TextCommandResult.Success(RecordPrompt.Build(lang));
    }
    if (!recorder.TryStart(player, choice!, out string failure))
      return TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordFailed, failure)
      );
    return TextCommandResult.Success(
      Lang.GetL(
        lang,
        choice == RecordPrompt.All
          ? RecorderLang.CommandRecordStartedAll
          : RecorderLang.CommandRecordStartedTouched
      )
    );
  }

  private static bool MustBeAsked(IServerPlayer player) =>
    player.WorldData.CurrentGameMode != EnumGameMode.Creative
    && !player.HasPrivilege(Privilege.controlserver);

  /// <summary>The <c>mark</c> logic with fluent arg parsing stripped, callable directly by a test.</summary>
  internal static TextCommandResult DispatchMark(
    PlayRecorderModSystem recorder,
    IServerPlayer player,
    string note,
    string lang
  ) =>
    recorder.IsRecording(player)
      ? TextCommandResult.Success(
        Lang.GetL(
          lang,
          RecorderLang.CommandRecordMarked,
          recorder.Mark(player, note)
        )
      )
      : TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordNone)
      );

  /// <summary>The <c>stop</c> logic with fluent arg parsing stripped, callable directly by a test. The
  /// file's path is reported by the client half, which writes it.</summary>
  internal static TextCommandResult DispatchStop(
    PlayRecorderModSystem recorder,
    IServerPlayer player,
    string lang
  )
  {
    if (!recorder.IsRecording(player))
      return TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordNone)
      );
    string? failure = recorder.Stop(player);
    return failure == null
      ? TextCommandResult.Success()
      : TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordFailed, failure)
      );
  }
}
#endif
