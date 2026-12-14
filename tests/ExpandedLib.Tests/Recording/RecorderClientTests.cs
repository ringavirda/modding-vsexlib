#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.DevTools;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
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
public sealed class RecorderClientTests : IDisposable
{
  private static readonly BlockPos At = new(102, 63, 201);

  private sealed class CounterEntity : BlockEntity
  {
    public int Count;

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
      tree.SetInt("count", Count);
    }
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private void BeginServerFed(
    string worldName = "Test World",
    string choice = "all"
  )
  {
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns(worldName);
    _rig.StartClient();
    _rig.Begin(choice);
  }

  private (
    RecordingDocument Doc,
    System.Collections.Generic.IReadOnlyList<byte[]> Shots
  ) ReadOnly() => RecordingReader.Read(Assert.Single(_rig.Zips()));

  [Fact]
  public void A_server_fed_recording_writes_one_zip_with_both_headers_and_both_halves_entries()
  {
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
    string[] kinds = doc
      .Entries.Select(e => (string)e["kind"]!)
      .Where(kind => kind != "config")
      .ToArray();
    Assert.Equal(new[] { "action", "shot", "shown", "client", "stop" }, kinds);
    Assert.Equal(new byte[] { 1 }, Assert.Single(shots));
    Assert.Equal(
      "shots/001.jpg",
      (string?)doc.Entries.Single(e => (string)e["kind"]! == "shot")["file"]
    );
    Assert.False(_rig.System.ClientRecordingActive);
    Assert.True(_rig.Shots.Disposed);
  }

  // Fails when OnMouseUp registers its callback while the game is paused: the game throws there.
  [Fact]
  public void A_click_while_paused_is_not_observed_and_one_after_unpause_is()
  {
    BeginServerFed();
    _rig.Put(At, "iiex:anvil-iron", 41);
    var capi = _rig.World.ClientApi;
    capi.Event.When(e =>
        e.RegisterCallback(Arg.Any<Action<float>>(), Arg.Any<int>())
      )
      .Do(_ =>
      {
        if (capi.IsGamePaused)
          throw new InvalidOperationException("paused");
      });

    capi.IsGamePaused.Returns(true);
    _rig.ClientClick(At);
    capi.IsGamePaused.Returns(false);
    _rig.ClientClick(At);
    _rig.RunCallbacks();
    _rig.System.Stop(_rig.Player);

    var (doc, _) = ReadOnly();
    Assert.Single(doc.Entries, e => (string)e["kind"]! == "shown");
  }

  [Fact]
  public void The_file_is_named_by_the_server_headers_world()
  {
    BeginServerFed("Test World");

    _rig.System.Stop(_rig.Player);

    Assert.StartsWith(
      "TestWorld-",
      Path.GetFileName(Assert.Single(_rig.Zips()))
    );
  }

  [Fact]
  public void A_recording_with_no_server_has_no_server_header_or_schematic_and_is_named_by_the_savegame()
  {
    _rig.StartClient("0123456789abcdef");
    _rig.System.Start("all", false);
    _rig.World.FireBlockEntityTicks(0.3f);
    _rig.System.Mark("check the anvil");

    _rig.System.Stop();

    Assert.StartsWith(
      "01234567-",
      Path.GetFileName(Assert.Single(_rig.Zips()))
    );
    var (doc, _) = ReadOnly();
    Assert.Null(doc.Server);
    Assert.Null(doc.Schematic);
    JObject mark = doc.Entries.Single(e => (string)e["kind"]! == "mark");
    Assert.Equal("check the anvil", (string?)mark["note"]);
    Assert.Equal("stop", (string?)doc.Entries.Last()["ended"]);
  }

  [Fact]
  public void A_client_entry_carries_the_client_block_entity_tree()
  {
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
  public void Log_lines_below_debug_are_skipped()
  {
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
  public void Leaving_the_world_writes_the_file_with_ended_left()
  {
    _rig.StartClient();
    _rig.System.Start("all", false);

    _rig.ClientLeaves();

    Assert.False(_rig.System.ClientRecordingActive);
    var (doc, _) = ReadOnly();
    Assert.Equal("left", (string?)doc.Entries.Last()["ended"]);
  }

  // Fails when the server half sends no schematic at start or no tick summary while it runs, or the client
  // drops the summary it was sent.
  [Fact]
  public void A_server_fed_recording_ended_by_leaving_holds_the_schematic_and_the_tick()
  {
    _rig.Put(At, "iiex:anvil-iron", 41);
    BeginServerFed();
    _rig.World.AdvanceBlockEntityTime(1200);

    _rig.ClientLeaves();

    var (doc, _) = ReadOnly();
    Assert.Single((JArray)doc.Schematic!["Indices"]!);
    Assert.Equal(11, (int)doc.Server!["tick"]!["samples"]!);
    Assert.Equal(100.0, (double)doc.Server!["tick"]!["meanMs"]!);
    Assert.DoesNotContain(doc.Entries, e => (string?)e["kind"] == "schematic");
  }

  // Fails when a newly touched cell does not make the server send the schematic again.
  [Fact]
  public void A_touched_only_recording_ended_by_leaving_holds_the_touched_cells()
  {
    _rig.Put(At, "iiex:anvil-iron", 41);
    _rig.Put(At.EastCopy(), "game:rock-granite", 42);
    BeginServerFed(choice: "touched");
    _rig.RaisePlaced(At);
    _rig.World.AdvanceBlockEntityTime(200);

    _rig.ClientLeaves();

    var (doc, _) = ReadOnly();
    Assert.Single((JArray)doc.Schematic!["Indices"]!);
  }

  // Fails when a sent schematic stays marked as owed, or an everything recording owes one for a touched cell.
  [Theory]
  [InlineData("all", 1)]
  [InlineData("touched", 2)]
  public void The_schematic_is_sent_again_only_for_a_new_touched_only_cell(
    string choice,
    int sent
  )
  {
    _rig.Put(At, "iiex:anvil-iron", 41);
    BeginServerFed(choice: choice);
    _rig.RaisePlaced(At);
    _rig.World.AdvanceBlockEntityTime(300);
    _rig.RaisePlaced(At);
    _rig.World.AdvanceBlockEntityTime(300);

    Assert.Equal(
      sent,
      _rig.Entries().Count(e => (string?)e["kind"] == "schematic")
    );
  }

  // Fails when leaving the world hands the write to the background runner.
  [Fact]
  public void Leaving_the_world_writes_before_it_returns_and_reports_the_file_once()
  {
    _rig.StartClient();
    var queued = new List<Action>();
    var written = new List<string>();
    _rig.System.Background = queued.Add;
    _rig.System.FileWritten += written.Add;
    _rig.System.Start("all", false);

    _rig.ClientLeaves();

    Assert.Empty(queued);
    Assert.Equal(_rig.Zips(), written);
  }

  // Fails when Stop writes the zip before it returns.
  [Fact]
  public void Stop_returns_before_the_zip_is_written_and_the_file_is_reported_once()
  {
    _rig.StartClient();
    var queued = new List<Action>();
    var written = new List<string>();
    _rig.System.Background = queued.Add;
    _rig.System.FileWritten += written.Add;
    _rig.System.Start("all", false);

    _rig.System.Stop();

    Assert.False(_rig.System.ClientRecordingActive);
    Assert.Empty(_rig.Zips());
    Assert.Empty(written);
    queued.Single()();
    Assert.Equal(_rig.Zips(), written);
    Assert.Empty(RecordingFolders());
  }

  private string[] RecordingFolders() =>
    Directory.Exists(_rig.Folder)
      ? Directory.GetDirectories(_rig.Folder, ".recording-*")
      : [];

  // Fails when a picture is kept in memory instead of streamed to the temporary folder.
  [Fact]
  public void A_shot_is_on_disk_before_the_stop_and_its_entry_carries_the_off_thread_time()
  {
    BeginServerFed();

    _rig.System.Mark(_rig.Player, "look");

    string folder = Assert.Single(RecordingFolders());
    Assert.Equal(".recording-" + _rig.Id, Path.GetFileName(folder));
    Assert.Equal(
      new byte[] { 1 },
      File.ReadAllBytes(Path.Combine(folder, "001.jpg"))
    );
    _rig.System.Stop(_rig.Player);
    var (doc, shots) = ReadOnly();
    JObject shot = doc.Entries.Single(e => (string)e["kind"]! == "shot");
    Assert.Equal(2.5, (double)shot["offThreadMs"]!);
    Assert.Equal(new byte[] { 1 }, Assert.Single(shots));
    Assert.Empty(RecordingFolders());
  }

  // Fails when the shots in flight at the stop are dropped without an entry, or when one that completes
  // after the close is still written.
  [Fact]
  public void A_shot_in_flight_at_the_stop_is_entered_as_pending_and_a_late_one_is_dropped()
  {
    BeginServerFed();
    _rig.Shots.Holds = true;
    _rig.System.Mark(_rig.Player, "look");

    _rig.System.Stop(_rig.Player);
    _rig.Shots.Release();

    var (doc, shots) = ReadOnly();
    JObject shot = doc.Entries.Single(e => (string)e["kind"]! == "shot");
    Assert.Equal("pending at stop", (string?)shot["error"]);
    Assert.Null(shot["file"]);
    Assert.Empty(shots);
    Assert.Empty(RecordingFolders());
  }

  // Fails when a picture that cannot be written escapes instead of becoming an error entry.
  [Fact]
  public void A_picture_that_cannot_be_written_becomes_an_error_entry()
  {
    BeginServerFed();
    Directory.CreateDirectory(_rig.Folder);
    File.WriteAllText(
      Path.Combine(_rig.Folder, ".recording-" + _rig.Id),
      "in the way"
    );

    _rig.System.Mark(_rig.Player, "look");

    _rig.System.Stop(_rig.Player);
    var (doc, shots) = ReadOnly();
    JObject shot = doc.Entries.Single(e => (string)e["kind"]! == "shot");
    Assert.False(string.IsNullOrEmpty((string?)shot["error"]));
    Assert.Null(shot["file"]);
    Assert.Empty(shots);
  }

  [Fact]
  public void A_failed_write_on_leaving_is_logged_and_ends_the_recording()
  {
    _rig.ClientLog.Expect(EnumLogType.Error, "Play recording not written");
    _rig.StartClient();
    File.WriteAllText(_rig.Folder, "in the way");
    try
    {
      _rig.System.Start("all", false);

      _rig.ClientLeaves();

      Assert.False(_rig.System.ClientRecordingActive);
    }
    finally
    {
      File.Delete(_rig.Folder);
    }
  }

  [Fact]
  public void The_server_tick_summary_joins_the_server_header_and_chat_is_recorded()
  {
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

  // Fails when a throwing write escapes the writer or raises FileWritten.
  [Fact]
  public void A_stop_control_whose_write_throws_is_logged_and_ends_the_recording()
  {
    _rig.ClientLog.Expect(EnumLogType.Error, "Play recording not written");
    BeginServerFed();
    var written = new List<string>();
    _rig.System.FileWritten += written.Add;
    File.WriteAllText(_rig.Folder, "in the way");
    try
    {
      string? failure = _rig.System.Stop(_rig.Player);

      Assert.Null(failure);
      Assert.False(_rig.System.ClientRecordingActive);
      Assert.Empty(written);
      Assert.Single(
        _rig.ClientLog.Errors,
        e => e.Contains("Play recording not written")
      );
    }
    finally
    {
      File.Delete(_rig.Folder);
    }
  }

  // Fails when Observe lets a throwing shot escape.
  [Fact]
  public void A_click_whose_shot_throws_is_logged_and_ends_the_recording()
  {
    _rig.ClientLog.Expect(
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

  // Fails when a chunk load counts as a redraw (mutant: OnChunkDirty takes every reason), light changes are not read
  // (mutant: AddLoad reports 0), or an empty window writes an entry (mutant: the empty-window return out).
  [Fact]
  public void A_second_with_light_changes_and_chunk_redraws_writes_one_load_entry()
  {
    _rig.StartClient();
    _rig.System.Start("all", false);
    var events = _rig.World.ClientApi.Event;
    var chunk = Substitute.For<IWorldChunk>();
    foreach (
      var reason in new[]
      {
        EnumChunkDirtyReason.MarkedDirty,
        EnumChunkDirtyReason.MarkedDirty,
        EnumChunkDirtyReason.MarkedDirty,
        EnumChunkDirtyReason.NewlyLoaded,
      }
    )
      events.ChunkDirty += Raise.Event<ChunkDirtyDelegate>(
        new Vec3i(3, 2, 6),
        chunk,
        reason
      );
    RecorderLoad.CountLightChange();
    RecorderLoad.CountLightChange();

    for (int second = 0; second < 3; second++)
    {
      _rig.Pass(12);
      _rig.World.StepClientFrames(0.1f, 1);
    }
    _rig.System.Stop();

    var (doc, _) = ReadOnly();
    JObject load = Assert.Single(
      doc.Entries,
      e => (string)e["kind"]! == "load"
    );
    Assert.Equal(2, (int)load["lightChanges"]!);
    Assert.Equal(3, (int)load["chunkRedraws"]!);
  }

  // Fails when the key keeps the engine's common frames or Harmony's, takes more or fewer than two callers, or drops
  // the block code or the cell (mutants: the SkippedFrames list empty, Take(3), the block or the position out of the join).
  [Fact]
  public void A_light_change_is_keyed_by_method_two_outside_callers_and_block()
  {
    string key = RecorderLoad.KeyOf(
      "UpdateLighting",
      [
        "ExpandedLib.DevTools.RecorderLoad+ClientLight.Postfix",
        "Vintagestory.Client.NoObf.ClientWorldMap.UpdateLighting",
        "HarmonyLib.Something.Run",
        "Vintagestory.Common.BlockAccessorRelaxed.ExchangeBlock",
        "Vintagestory.Client.NoObf.ClientSystemBlockSimulation.HandleExchangeBlock",
        "Vintagestory.Client.NoObf.ClientMain.Dispatch",
        "Vintagestory.Client.NoObf.ClientMain.Run",
      ],
      "iiex:chargepile-1",
      new BlockPos(3, -12, -9)
    );

    Assert.Equal(
      "UpdateLighting|Vintagestory.Client.NoObf.ClientSystemBlockSimulation.HandleExchangeBlock"
        + "|Vintagestory.Client.NoObf.ClientMain.Dispatch|iiex:chargepile-1|3,-12,-9",
      key
    );
  }

  // Fails when the load entry drops the counts by key (mutant: AddLoad leaves lightBy out) or counts a change under a
  // key other than the one given (mutant: CountLightChange(key) adds under a constant).
  [Fact]
  public void A_second_with_keyed_light_changes_writes_their_counts_by_key()
  {
    _rig.StartClient();
    _rig.System.Start("all", false);
    for (int i = 0; i < 3; i++)
      RecorderLoad.CountLightChange("RemoveBlockLight|a|b|iiex:one");
    RecorderLoad.CountLightChange("UpdateLighting|c|d|iiex:two");

    for (int second = 0; second < 3; second++)
    {
      _rig.Pass(12);
      _rig.World.StepClientFrames(0.1f, 1);
    }
    _rig.System.Stop();

    var (doc, _) = ReadOnly();
    JObject load = Assert.Single(
      doc.Entries,
      e => (string)e["kind"]! == "load"
    );
    var by = (JObject)load["lightBy"]!;
    Assert.Equal(2, by.Count);
    Assert.Equal(3, (int)by["RemoveBlockLight|a|b|iiex:one"]!);
    Assert.Equal(1, (int)by["UpdateLighting|c|d|iiex:two"]!);
    Assert.Equal(4, (int)load["lightChanges"]!);
  }
}
#endif
