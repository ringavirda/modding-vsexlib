using System;
using System.IO;
using System.Linq;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the client half of the play recorder and the file: a server-fed recording writes one zip
/// holding both headers and the entries of both halves, the world part of the name comes from the server
/// header or the savegame, a client entry carries the client's block entity tree, log lines below Debug are
/// skipped, and leaving the world writes the file. Fails when the LeaveWorld write is skipped.</summary>
public sealed class RecorderClientTests : IDisposable {
  private static readonly BlockPos At = new(102, 63, 201);

  private sealed class CounterEntity : BlockEntity {
    public int Count;

    public override void ToTreeAttributes(ITreeAttribute tree) {
      tree.SetInt("count", Count);
    }
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private void BeginServerFed(string worldName = "Test World") {
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns(worldName);
    _rig.StartClient();
    _rig.Begin();
  }

  private (
    RecordingDocument Doc,
    System.Collections.Generic.IReadOnlyList<byte[]> Shots
  ) ReadOnly() => RecordingReader.Read(Assert.Single(_rig.Zips()));

  [Fact]
  public void A_server_fed_recording_writes_one_zip_with_both_headers_and_both_halves_entries() {
    BeginServerFed();
    _rig.Put(At, "iiex:anvil-iron", 41);
    _rig.RaisePlaced(At);
    _rig.World.FireBlockEntityTicks(0.3f);
    _rig.ClientClick(At);
    _rig.RunCallbacks();
    _rig.World.FireBlockEntityTicks(0.3f);

    _rig.System.Stop(_rig.Player);

    var (doc, shots) = ReadOnly();
    Assert.Equal("Client", (string?)doc.Client["side"]);
    Assert.Equal("Server", (string?)doc.Server!["side"]);
    Assert.NotNull(doc.Schematic);
    string[] kinds = doc.Entries.Select(e => (string)e["kind"]!).ToArray();
    Assert.Equal(new[] { "action", "shot", "shown", "client", "stop" }, kinds);
    Assert.Equal(new byte[] { 1 }, Assert.Single(shots));
    Assert.Equal(
      "shots/001.png",
      (string?)doc.Entries.Single(e => (string)e["kind"]! == "shot")["file"]
    );
    Assert.False(_rig.System.ClientRecordingActive);
    Assert.True(_rig.Shots.Disposed);
  }

  [Fact]
  public void The_file_is_named_by_the_server_headers_world() {
    BeginServerFed("Test World");

    _rig.System.Stop(_rig.Player);

    Assert.StartsWith(
      "TestWorld-",
      Path.GetFileName(Assert.Single(_rig.Zips()))
    );
  }

  [Fact]
  public void A_recording_with_no_server_has_no_server_header_or_schematic_and_is_named_by_the_savegame() {
    _rig.StartClient("0123456789abcdef");
    _rig.System.Start("all", false);
    _rig.World.FireBlockEntityTicks(0.3f);
    _rig.System.Mark("check the anvil");

    string path = _rig.System.Stop();

    Assert.StartsWith("01234567-", Path.GetFileName(path));
    var (doc, _) = ReadOnly();
    Assert.Null(doc.Server);
    Assert.Null(doc.Schematic);
    JObject mark = doc.Entries.Single(e => (string)e["kind"]! == "mark");
    Assert.Equal("check the anvil", (string?)mark["note"]);
    Assert.Equal("stop", (string?)doc.Entries.Last()["ended"]);
  }

  [Fact]
  public void A_client_entry_carries_the_client_block_entity_tree() {
    BeginServerFed();
    _rig.Put(At, "iiex:anvil-iron", 41);
    _rig.World.ClientApi.World.BlockAccessor.GetBlockEntity(At)
      .Returns(new CounterEntity { Count = 7 });

    _rig.ClientClick(At);
    _rig.RunCallbacks();
    _rig.System.Stop(_rig.Player);

    var (doc, _) = ReadOnly();
    JObject copy = doc.Entries.Single(e => (string)e["kind"]! == "client");
    Assert.Equal(7, (int)copy["tree"]!["count"]!);
    Assert.Equal(new[] { 102, 63, 201 }, copy["abs"]!.Select(v => (int)v));
  }

  [Fact]
  public void Log_lines_below_debug_are_skipped() {
    _rig.StartClient();
    _rig.System.Start("all", false);

    _rig.World.ClientApi.Logger.VerboseDebug("too chatty");
    _rig.World.ClientApi.Logger.Debug("kept debug");
    _rig.System.Stop();

    var (doc, _) = ReadOnly();
    string[] messages = doc
      .Entries.Where(e => (string)e["kind"]! == "log")
      .Select(e => (string)e["message"]!)
      .ToArray();
    Assert.Equal(new[] { "kept debug" }, messages);
  }

  [Fact]
  public void Leaving_the_world_writes_the_file_with_ended_left() {
    _rig.StartClient();
    _rig.System.Start("all", false);

    _rig.ClientLeaves();

    Assert.False(_rig.System.ClientRecordingActive);
    var (doc, _) = ReadOnly();
    Assert.Equal("left", (string?)doc.Entries.Last()["ended"]);
  }

  [Fact]
  public void A_failed_write_on_leaving_is_logged_and_ends_the_recording() {
    _rig.World.Log.Expect(EnumLogType.Error, "Play recording not written");
    _rig.StartClient();
    File.WriteAllText(_rig.Folder, "in the way");
    try {
      _rig.System.Start("all", false);

      _rig.ClientLeaves();

      Assert.False(_rig.System.ClientRecordingActive);
    } finally {
      File.Delete(_rig.Folder);
    }
  }

  [Fact]
  public void The_server_tick_summary_joins_the_server_header_and_chat_is_recorded() {
    BeginServerFed();
    _rig.World.ClientApi.Event.ChatMessage +=
      NSubstitute.Raise.Event<Vintagestory.API.Client.ChatLineDelegate>(
        0,
        "hello there",
        EnumChatType.Notification,
        ""
      );

    _rig.System.Stop(_rig.Player);

    var (doc, _) = ReadOnly();
    Assert.NotNull(doc.Server!["tick"]!["samples"]);
    JObject chat = doc.Entries.Single(e => (string)e["kind"]! == "chat");
    Assert.Equal("hello there", (string?)chat["text"]);
  }

  // Fails when OnControl lets a throwing write escape.
  [Fact]
  public void A_stop_control_whose_write_throws_is_logged_and_ends_the_recording() {
    _rig.World.Log.Expect(EnumLogType.Error, "Play recording failed");
    BeginServerFed();
    File.WriteAllText(_rig.Folder, "in the way");
    try {
      string? failure = _rig.System.Stop(_rig.Player);

      Assert.Null(failure);
      Assert.False(_rig.System.ClientRecordingActive);
      Assert.Single(
        _rig.World.Log.Errors,
        e => e.Contains("Play recording failed")
      );
    } finally {
      File.Delete(_rig.Folder);
    }
  }

  // Fails when Observe lets a throwing shot escape.
  [Fact]
  public void A_click_whose_shot_throws_is_logged_and_ends_the_recording() {
    _rig.World.Log.Expect(
      EnumLogType.Error,
      "Play recording failed: no screen"
    );
    _rig.StartClient();
    _rig.System.Start("all", false);
    _rig.Shots.Throws = true;
    _rig.ClientClick(At);

    _rig.RunCallbacks();

    Assert.False(_rig.System.ClientRecordingActive);
    Assert.True(_rig.Shots.Disposed);
  }
}
