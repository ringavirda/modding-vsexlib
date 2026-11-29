#if GAME_GE_1_22
using System;
using ExpandedLib.Recording;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace ExpandedLib.Registries;

/// <summary>
/// Adds <c>/exmod record start|mark|stop</c>: records the player's actions and the world around them on
/// the server and the client (see <see cref="PlayRecorderModSystem"/>). Server-side; any player.
/// </summary>
[SubCommandRegister(Side = EnumAppSide.Server)]
internal sealed class RecordSubCommand : IExSubCommand
{
  private readonly RecordPending _pending = new();

  public string ParentName => "exmod";

  public void Register(ICoreAPI api, Mod mod, IChatCommand parent)
  {
    var parsers = api.ChatCommands.Parsers;
    PlayRecorderModSystem Recorder() =>
      api.ModLoader.GetModSystem<PlayRecorderModSystem>();

    parent
      .BeginSubCommand("record")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordDesc))
      .BeginSubCommand("start")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordStartDesc))
      .WithArgs(parsers.OptionalWord("choice"))
      .HandleWith(args =>
        args.Caller?.Player is IServerPlayer player
          ? DispatchStart(
            Recorder(),
            _pending,
            player,
            (string?)args[0],
            ExlibValues.AllowPlayRecorder,
            api.World.ElapsedMilliseconds,
            args.LanguageCode
          )
          : Callerless(args.LanguageCode)
      )
      .EndSubCommand()
      .BeginSubCommand("mark")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordMarkDesc))
      .WithArgs(parsers.OptionalAll("note"))
      .HandleWith(args =>
        args.Caller?.Player is IServerPlayer player
          ? DispatchMark(
            Recorder(),
            player,
            (string?)args[0] ?? "",
            args.LanguageCode
          )
          : Callerless(args.LanguageCode)
      )
      .EndSubCommand()
      .BeginSubCommand("stop")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordStopDesc))
      .HandleWith(args =>
        args.Caller?.Player is IServerPlayer player
          ? DispatchStop(Recorder(), player, args.LanguageCode)
          : Callerless(args.LanguageCode)
      )
      .EndSubCommand()
      .EndSubCommand();
  }

  private static TextCommandResult Callerless(string lang) =>
    TextCommandResult.Success(Lang.GetL(lang, ExlibLang.CommandRecordPlayer));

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
        Lang.GetL(lang, ExlibLang.CommandRecordOff)
      );
    if (recorder.IsRecording(player))
      return TextCommandResult.Success(
        Lang.GetL(lang, ExlibLang.CommandRecordRunning)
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
        Lang.GetL(lang, ExlibLang.CommandRecordFailed, failure)
      );
    return TextCommandResult.Success(
      Lang.GetL(
        lang,
        choice == RecordPrompt.All
          ? ExlibLang.CommandRecordStartedAll
          : ExlibLang.CommandRecordStartedTouched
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
          ExlibLang.CommandRecordMarked,
          recorder.Mark(player, note)
        )
      )
      : TextCommandResult.Success(Lang.GetL(lang, ExlibLang.CommandRecordNone));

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
        Lang.GetL(lang, ExlibLang.CommandRecordNone)
      );
    string? failure = recorder.Stop(player);
    return failure == null
      ? TextCommandResult.Success()
      : TextCommandResult.Success(
        Lang.GetL(lang, ExlibLang.CommandRecordFailed, failure)
      );
  }
}
#endif
