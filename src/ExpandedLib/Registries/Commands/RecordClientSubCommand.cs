#if GAME_GE_1_22
using ExpandedLib.Recording;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Registries;

/// <summary>
/// Adds <c>.exmod record start|mark|stop</c>: records the client half alone. Always available. Also
/// answers a <c>/exmod record</c> typed while such a recording runs, since the server knows nothing of it.
/// </summary>
[SubCommandRegister(Side = EnumAppSide.Client)]
internal sealed class RecordClientSubCommand : IExSubCommand
{
  public string ParentName => "exmod";

  public void Register(ICoreAPI api, Mod mod, IChatCommand parent)
  {
    var capi = (ICoreClientAPI)api;
    var parsers = api.ChatCommands.Parsers;
    PlayRecorderModSystem Recorder() =>
      api.ModLoader.GetModSystem<PlayRecorderModSystem>();

    if (Recorder() is { } recorder)
      recorder.FileWritten += path =>
        capi.Event.EnqueueMainThreadTask(
          () =>
            capi.ShowChatMessage(
              Lang.GetL(Lang.CurrentLocale, ExlibLang.CommandRecordSaved, path)
            ),
          "exlib-recorder-saved"
        );

    capi.Event.OnSendChatMessage += (
      int groupId,
      ref string message,
      ref EnumHandling handled
    ) =>
    {
      string? reply = ServerFormReply(Recorder(), message, Lang.CurrentLocale);
      if (reply == null)
        return;
      handled = EnumHandling.PreventDefault;
      capi.ShowChatMessage(reply);
    };

    parent
      .BeginSubCommand("record")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordDesc))
      .BeginSubCommand("start")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordStartDesc))
      .HandleWith(args => DispatchStart(Recorder(), args.LanguageCode))
      .EndSubCommand()
      .BeginSubCommand("mark")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordMarkDesc))
      .WithArgs(parsers.OptionalAll("note"))
      .HandleWith(args =>
        DispatchMark(Recorder(), (string?)args[0] ?? "", args.LanguageCode)
      )
      .EndSubCommand()
      .BeginSubCommand("stop")
      .WithDescription(Lang.Get(ExlibLang.CommandRecordStopDesc))
      .HandleWith(args => DispatchStop(Recorder(), args.LanguageCode))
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
      "start" => Lang.GetL(lang, ExlibLang.CommandRecordRunning),
      "mark" or "stop" => Lang.GetL(lang, ExlibLang.CommandRecordOtherClient),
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
        Lang.GetL(lang, ExlibLang.CommandRecordRunning)
      );
    recorder.Start(RecordPrompt.All, false);
    return TextCommandResult.Success(
      Lang.GetL(lang, ExlibLang.CommandRecordStartedAll)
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
        Lang.GetL(lang, ExlibLang.CommandRecordMarked, recorder.Mark(note))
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
      ? TextCommandResult.Success(Lang.GetL(lang, ExlibLang.CommandRecordNone))
    : recorder.ClientRecordingHasServer
      ? TextCommandResult.Success(
        Lang.GetL(lang, ExlibLang.CommandRecordOtherServer)
      )
    : null;
}
#endif
