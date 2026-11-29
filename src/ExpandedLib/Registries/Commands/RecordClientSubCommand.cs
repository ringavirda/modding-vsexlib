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
internal sealed class RecordClientSubCommand : IExSubCommand {
  private readonly RecordPending _pending = new();

  public string ParentName => "exmod";

  public void Register(ICoreAPI api, Mod mod, IChatCommand parent) {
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
    ) => {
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
      .WithArgs(parsers.OptionalWord("choice"))
      .HandleWith(args =>
        DispatchStart(
          Recorder(),
          _pending,
          (string?)args[0],
          api.World.ElapsedMilliseconds,
          args.LanguageCode
        )
      )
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
  ) {
    if (!recorder.ClientRecordingActive || recorder.ClientRecordingHasServer)
      return null;
    string[] words = message
      .Trim()
      .Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
    if (words.Length < 3 || words[0] != "/exmod" || words[1] != "record")
      return null;
    return words[2] switch {
      "start" => Lang.GetL(lang, ExlibLang.CommandRecordRunning),
      "mark" or "stop" => Lang.GetL(lang, ExlibLang.CommandRecordOtherClient),
      _ => null,
    };
  }

  /// <summary>The <c>start</c> logic with fluent arg parsing stripped, callable directly by a test.</summary>
  /// <param name="pending">The prompts shown by this command.</param>
  /// <param name="choice"><c>all</c> or <c>touched</c> to begin after a prompt; anything else shows the prompt.</param>
  /// <param name="nowMs">The world's elapsed milliseconds.</param>
  /// <param name="lang">Language of the reply.</param>
  internal static TextCommandResult DispatchStart(
    PlayRecorderModSystem recorder,
    RecordPending pending,
    string? choice,
    long nowMs,
    string lang
  ) {
    if (recorder.ClientRecordingActive)
      return TextCommandResult.Error(
        Lang.GetL(lang, ExlibLang.CommandRecordRunning)
      );
    if (!RecordPrompt.IsChoice(choice) || !pending.Take("client", nowMs)) {
      pending.Arm("client", nowMs);
      return TextCommandResult.Success(RecordPrompt.Build(lang, "."));
    }
    recorder.Start(choice!, false);
    return TextCommandResult.Success(
      Lang.GetL(
        lang,
        choice == RecordPrompt.All
          ? ExlibLang.CommandRecordStartedAll
          : ExlibLang.CommandRecordStartedTouched
      )
    );
  }

  /// <summary>The <c>mark</c> logic with fluent arg parsing stripped, callable directly by a test.</summary>
  internal static TextCommandResult DispatchMark(
    PlayRecorderModSystem recorder,
    string note,
    string lang
  ) {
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
  ) {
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
      ? TextCommandResult.Error(Lang.GetL(lang, ExlibLang.CommandRecordNone))
    : recorder.ClientRecordingHasServer
      ? TextCommandResult.Error(
        Lang.GetL(lang, ExlibLang.CommandRecordOtherServer)
      )
    : null;
}
