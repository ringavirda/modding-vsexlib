using System;
using ExpandedLib.Recording;
using ExpandedLib.Registries;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins <c>/exmod record</c> and <c>.exmod record</c>: the prompt carries both links, a choice begins
/// only after a prompt, the switch refuses the server command alone, a second start is refused, and a command
/// of the other kind names the right one. Fails when the switch check in the server <c>DispatchStart</c> is skipped.</summary>
public sealed class RecordCommandTests : IDisposable {
  private readonly RecorderRig _rig = new();
  private readonly RecordPending _pending = new();
  private readonly RecordPending _clientPending = new();

  public void Dispose() => _rig.Dispose();

  private TextCommandResult ServerStart(
    string? choice,
    bool allowed = true,
    long nowMs = 0
  ) =>
    RecordSubCommand.DispatchStart(
      _rig.System,
      _pending,
      _rig.Player,
      choice,
      allowed,
      nowMs,
      "en"
    );

  private TextCommandResult ClientStart(string? choice, long nowMs = 0) =>
    RecordClientSubCommand.DispatchStart(
      _rig.System,
      _clientPending,
      choice,
      nowMs,
      "en"
    );

  private void StartClientHalf() {
    (
      (Vintagestory.API.Server.IServerWorldAccessor)_rig.World.Api.World
    ).WorldName.Returns("Test World");
    _rig.StartClient();
  }

  [Fact]
  public void Start_prints_the_prompt_with_both_links() {
    TextCommandResult result = ServerStart(null);

    Assert.Equal(EnumCommandStatus.Success, result.Status);
    Assert.Contains("command-record-prompt", result.StatusMessage);
    Assert.Contains(
      "href=\"command:///exmod record start all\"",
      result.StatusMessage
    );
    Assert.Contains(
      "href=\"command:///exmod record start touched\"",
      result.StatusMessage
    );
    Assert.False(_rig.System.IsRecording(_rig.Player));
  }

  [Fact]
  public void The_client_prompt_links_run_the_dot_command() {
    StartClientHalf();

    TextCommandResult result = ClientStart(null);

    Assert.Contains(
      "href=\"command://.exmod record start all\"",
      result.StatusMessage
    );
    Assert.False(_rig.System.ClientRecordingActive);
  }

  [Fact]
  public void Start_all_without_a_prompt_prompts_again() {
    TextCommandResult result = ServerStart("all");

    Assert.Contains("command-record-prompt", result.StatusMessage);
    Assert.False(_rig.System.IsRecording(_rig.Player));
  }

  [Fact]
  public void Start_all_after_the_prompt_begins_and_start_touched_after_it_runs_out_prompts() {
    StartClientHalf();
    ServerStart(null, nowMs: 1000);

    TextCommandResult late = ServerStart("touched", nowMs: 1000 + 60_001);
    Assert.Contains("command-record-prompt", late.StatusMessage);
    Assert.False(_rig.System.IsRecording(_rig.Player));

    TextCommandResult started = ServerStart("all", nowMs: 2000);
    Assert.Contains("command-record-started-all", started.StatusMessage);
    Assert.True(_rig.System.IsRecording(_rig.Player));
  }

  [Fact]
  public void An_unknown_choice_after_the_prompt_prompts_again() {
    ServerStart(null);

    TextCommandResult result = ServerStart("everything");

    Assert.Contains("command-record-prompt", result.StatusMessage);
    Assert.False(_rig.System.IsRecording(_rig.Player));
  }

  [Fact]
  public void The_switch_off_refuses_the_server_command_and_leaves_the_client_command() {
    StartClientHalf();
    ServerStart(null);

    TextCommandResult refused = ServerStart("all", allowed: false);

    Assert.Equal(EnumCommandStatus.Error, refused.Status);
    Assert.Contains("command-record-off", refused.StatusMessage);
    Assert.False(_rig.System.IsRecording(_rig.Player));
    ClientStart(null);
    TextCommandResult client = ClientStart("touched");
    Assert.Contains("command-record-started-touched", client.StatusMessage);
    Assert.True(_rig.System.ClientRecordingActive);
  }

  [Fact]
  public void A_second_start_is_refused_on_both_sides() {
    StartClientHalf();
    ServerStart(null);
    ServerStart("all");

    TextCommandResult server = ServerStart("all");
    Assert.Equal(EnumCommandStatus.Error, server.Status);
    Assert.Contains("command-record-running", server.StatusMessage);
    TextCommandResult client = ClientStart("all");
    Assert.Contains("command-record-running", client.StatusMessage);
  }

  [Fact]
  public void Mark_and_stop_with_none_running_say_so() {
    TextCommandResult mark = RecordSubCommand.DispatchMark(
      _rig.System,
      _rig.Player,
      "",
      "en"
    );
    TextCommandResult stop = RecordSubCommand.DispatchStop(
      _rig.System,
      _rig.Player,
      "en"
    );
    TextCommandResult clientMark = RecordClientSubCommand.DispatchMark(
      _rig.System,
      "",
      "en"
    );
    TextCommandResult clientStop = RecordClientSubCommand.DispatchStop(
      _rig.System,
      "en"
    );

    foreach (
      TextCommandResult result in new[] { mark, stop, clientMark, clientStop }
    ) {
      Assert.Equal(EnumCommandStatus.Error, result.Status);
      Assert.Contains("command-record-none", result.StatusMessage);
    }
  }

  [Fact]
  public void A_server_recording_marks_and_stops_through_the_server_command_and_refuses_the_client_one() {
    StartClientHalf();
    ServerStart(null);
    ServerStart("all");

    TextCommandResult clientStop = RecordClientSubCommand.DispatchStop(
      _rig.System,
      "en"
    );
    TextCommandResult clientMark = RecordClientSubCommand.DispatchMark(
      _rig.System,
      "x",
      "en"
    );
    TextCommandResult mark = RecordSubCommand.DispatchMark(
      _rig.System,
      _rig.Player,
      "look",
      "en"
    );
    TextCommandResult stop = RecordSubCommand.DispatchStop(
      _rig.System,
      _rig.Player,
      "en"
    );

    Assert.Contains("command-record-other-server", clientStop.StatusMessage);
    Assert.Contains("command-record-other-server", clientMark.StatusMessage);
    Assert.Contains("command-record-marked", mark.StatusMessage);
    Assert.Equal(EnumCommandStatus.Success, stop.Status);
    Assert.False(_rig.System.IsRecording(_rig.Player));
    Assert.Single(_rig.Zips());
  }

  [Fact]
  public void A_client_only_recording_marks_and_stops_through_the_client_command_and_the_server_form_names_it() {
    StartClientHalf();
    ClientStart(null);
    ClientStart("all");

    string? startForm = RecordClientSubCommand.ServerFormReply(
      _rig.System,
      "/exmod record start",
      "en"
    );
    string? stopForm = RecordClientSubCommand.ServerFormReply(
      _rig.System,
      "/exmod record stop",
      "en"
    );
    string? other = RecordClientSubCommand.ServerFormReply(
      _rig.System,
      "/exmod heal",
      "en"
    );
    TextCommandResult mark = RecordClientSubCommand.DispatchMark(
      _rig.System,
      "look",
      "en"
    );
    var written = new System.Collections.Generic.List<string>();
    _rig.System.FileWritten += written.Add;
    TextCommandResult stop = RecordClientSubCommand.DispatchStop(
      _rig.System,
      "en"
    );

    Assert.Contains("command-record-running", startForm);
    Assert.Contains("command-record-other-client", stopForm);
    Assert.Null(other);
    Assert.Contains("command-record-marked", mark.StatusMessage);
    Assert.Equal(EnumCommandStatus.Success, stop.Status);
    Assert.True(string.IsNullOrEmpty(stop.StatusMessage));
    Assert.Equal(_rig.Zips(), written);
    Assert.False(_rig.System.ClientRecordingActive);
    Assert.Single(_rig.Zips());
  }

  [Fact]
  public void The_server_form_is_not_answered_by_the_client_while_a_server_half_feeds_the_recording() {
    StartClientHalf();
    ServerStart(null);
    ServerStart("all");

    Assert.Null(
      RecordClientSubCommand.ServerFormReply(
        _rig.System,
        "/exmod record stop",
        "en"
      )
    );
  }

  // Fails when the client ignores a Start without telling the server.
  [Fact]
  public void A_server_start_while_a_client_only_recording_runs_ends_the_server_half_and_tells_the_player() {
    StartClientHalf();
    ClientStart(null);
    ClientStart("all");

    ServerStart(null);
    ServerStart("all");

    Assert.False(_rig.System.IsRecording(_rig.Player));
    Assert.True(_rig.System.ClientRecordingActive);
    Assert.False(_rig.System.ClientRecordingHasServer);
    _rig.Player.Received()
      .SendMessage(
        Arg.Any<int>(),
        Arg.Is<string>(m => m.Contains("command-record-other-client")),
        Arg.Any<EnumChatType>(),
        Arg.Any<string>()
      );
  }
}
