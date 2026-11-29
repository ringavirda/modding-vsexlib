#if GAME_GE_1_22
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Registries;

/// <summary>
/// Adds <c>.exmod record start|mark|stop</c>: records the client half alone. Always available. Also
/// answers a <c>/exmod record</c> typed while such a recording runs, since the server knows nothing of it.
/// </summary>
internal static class RecordClientSubCommand
{
  /// <summary>Adds <c>record</c> and its <c>start</c>, <c>mark</c> and <c>stop</c> to <paramref name="root"/>, and
  /// hooks the saved line and the <c>/exmod record</c> answer during a client-only recording.</summary>
  /// <param name="capi">The client API whose chat commands carry the root.</param>
  /// <param name="recorder">The mod system the handlers drive.</param>
  /// <param name="root">The <c>.exmod</c> root.</param>
  internal static void Build(
    ICoreClientAPI capi,
    PlayRecorderModSystem recorder,
    IChatCommand root
  )
  {
    var parsers = capi.ChatCommands.Parsers;

    recorder.FileWritten += path =>
      capi.Event.EnqueueMainThreadTask(
        () =>
          capi.ShowChatMessage(
            Lang.GetL(Lang.CurrentLocale, RecorderLang.CommandRecordSaved, path)
          ),
        "exlib-recorder-saved"
      );

    capi.Event.OnSendChatMessage += (
      int groupId,
      ref string message,
      ref EnumHandling handled
    ) =>
    {
      string? reply = ServerFormReply(recorder, message, Lang.CurrentLocale);
      if (reply == null)
        return;
      handled = EnumHandling.PreventDefault;
      capi.ShowChatMessage(reply);
    };

    root.BeginSubCommand(RecordSubCommand.Name)
      .WithDescription(Lang.Get(RecorderLang.CommandRecordDesc))
      .BeginSubCommand("start")
      .WithDescription(Lang.Get(RecorderLang.CommandRecordStartDesc))
      .HandleWith(args => DispatchStart(recorder, args.LanguageCode))
      .EndSubCommand()
      .BeginSubCommand("mark")
      .WithDescription(Lang.Get(RecorderLang.CommandRecordMarkDesc))
      .WithArgs(parsers.OptionalAll("note"))
      .HandleWith(args =>
        DispatchMark(recorder, (string?)args[0] ?? "", args.LanguageCode)
      )
      .EndSubCommand()
      .BeginSubCommand("stop")
      .WithDescription(Lang.Get(RecorderLang.CommandRecordStopDesc))
      .HandleWith(args => DispatchStop(recorder, args.LanguageCode))
      .EndSubCommand()
      .EndSubCommand();
  }

  /// <summary>The reply to <paramref name="message"/> when it is a <c>/exmod record</c> command typed during a
  /// client-only recording, which the server cannot see; null for any other chat line.</summary>
  /// <param name="message">The chat line as typed.</param>
  /// <param name="lang">Language of the reply.</param>
  internal static string? ServerFormReply(
    PlayRecorderModSystem recorder,
    string message,
    string lang
  )
  {
    if (!recorder.ClientRecordingActive || recorder.ClientRecordingHasServer)
      return null;
    string[] words = message
      .Trim()
      .Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
    if (words.Length < 3 || words[0] != "/exmod" || words[1] != "record")
      return null;
    return words[2] switch
    {
      "start" => Lang.GetL(lang, RecorderLang.CommandRecordRunning),
      "mark" or "stop" => Lang.GetL(
        lang,
        RecorderLang.CommandRecordOtherClient
      ),
      _ => null,
    };
  }

  /// <summary>The <c>start</c> logic with fluent arg parsing stripped, callable directly by a test. Begins at
  /// once, recording everything.</summary>
  /// <param name="lang">Language of the reply.</param>
  internal static TextCommandResult DispatchStart(
    PlayRecorderModSystem recorder,
    string lang
  )
  {
    if (recorder.ClientRecordingActive)
      return TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordRunning)
      );
    recorder.Start(RecordPrompt.All, false);
    return TextCommandResult.Success(
      Lang.GetL(lang, RecorderLang.CommandRecordStartedAll)
    );
  }

  /// <summary>The <c>mark</c> logic with fluent arg parsing stripped, callable directly by a test.</summary>
  internal static TextCommandResult DispatchMark(
    PlayRecorderModSystem recorder,
    string note,
    string lang
  )
  {
    TextCommandResult? refusal = Refusal(recorder, lang);
    return refusal
      ?? TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordMarked, recorder.Mark(note))
      );
  }

  /// <summary>The <c>stop</c> logic with fluent arg parsing stripped, callable directly by a test. The reply is
  /// empty: the saved line comes through <see cref="PlayRecorderModSystem.FileWritten"/> when the zip is
  /// written.</summary>
  internal static TextCommandResult DispatchStop(
    PlayRecorderModSystem recorder,
    string lang
  )
  {
    TextCommandResult? refusal = Refusal(recorder, lang);
    if (refusal != null)
      return refusal;
    recorder.Stop();
    return TextCommandResult.Success();
  }

  private static TextCommandResult? Refusal(
    PlayRecorderModSystem recorder,
    string lang
  ) =>
    !recorder.ClientRecordingActive
      ? TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordNone)
      )
    : recorder.ClientRecordingHasServer
      ? TextCommandResult.Success(
        Lang.GetL(lang, RecorderLang.CommandRecordOtherServer)
      )
    : null;
}
#endif
