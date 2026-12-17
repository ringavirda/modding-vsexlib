#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Config;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the crash entry of the play recorder: both halves read the two ways the game logs an unhandled
/// exception, write the stop and crash entries last, keep the stack to its cap, hide it from a player without
/// controlserver, and write the client's zip on the crashing thread.</summary>
public sealed class RecorderCrashTests : IDisposable
{
  private const string Report =
    "11/19/2026 8:13:57 PM: Critical error occurred in the following mods: iiex@0.1.0, exlib@0.8.3\n"
    + "Loaded Mods: game@1.22.7, iiex@0.1.0, exlib@0.8.3\n"
    + "Involved Harmony IDs: com.example.patch\n"
    + "System.InvalidOperationException: Missing axle stand shape iiex:shapes/axle-stand-west.json\n"
    + "   at Vintagestory.GameContent.Mechanics.BlockAxle.getStandFoot(ICoreAPI api, Boolean east) in BlockAxle.cs:line 99\n"
    + "   at Vintagestory.Server.ServerMain.Launch() in ServerMain.cs:line 602\n"
    + "Crash written to file at \"/logs/server-crash.log\"\n";

  private sealed class ShearingBlock : Block
  {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => throw new InvalidOperationException("axle shaft sheared");
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private void Begin()
  {
    _rig.StartClient();
    _rig.Begin();
  }

  private static Exception Thrown(string message)
  {
    try
    {
      throw new InvalidOperationException(message);
    }
    catch (InvalidOperationException e)
    {
      return e;
    }
  }

  private List<JObject> ZipEntries()
  {
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    return [.. doc.Entries];
  }

  // Fails when the crash entry is not written after the stop entry.
  [Fact]
  public void A_throw_inside_a_recorded_interaction_is_the_last_entry()
  {
    _rig.World.Log.Expect(EnumLogType.Fatal, "axle shaft sheared");
    _rig.Player.HasPrivilege(Privilege.controlserver).Returns(true);
    Begin();
    var block = new ShearingBlock();
    TestBlocks.Configure(block, "iiex:axle", 77);
    BlockPos at = new(102, 63, 201);
    _rig.World.Place(at, block);

    try
    {
      block.OnBlockInteractStart(
        _rig.World.Api.World,
        _rig.Player,
        RecorderRig.Sel(at)
      );
    }
    catch (InvalidOperationException e)
    {
      _rig.World.Api.Logger.LogException(EnumLogType.Fatal, e);
    }

    List<JObject> entries = ZipEntries();
    JObject crash = entries[^1];
    Assert.Equal("crash", (string?)crash["kind"]);
    Assert.Equal("server", (string?)crash["side"]);
    Assert.Equal("axle shaft sheared", (string?)crash["error"]);
    Assert.Contains(
      nameof(ShearingBlock.OnBlockInteractStart),
      (string?)crash["stack"]
    );
    Assert.Equal("stop", (string?)entries[^2]["kind"]);
    Assert.Equal("crash", (string?)entries[^2]["ended"]);
  }

  // Fails when the zip is written through Background.
  [Fact]
  public void A_client_crash_report_writes_the_zip_on_the_crashing_thread()
  {
    _rig.ClientLog.Expect(EnumLogType.Fatal, "Critical error occurred");
    _rig.StartClient();
    _rig.System.Start("all", false);
    _rig.System.Background = _ =>
      throw new InvalidOperationException("background used");
    var written = new List<string>();
    _rig.System.FileWritten += written.Add;

    _rig.World.ClientApi.Logger.Fatal("{0}", Report);

    Assert.Single(written);
    List<JObject> entries = ZipEntries();
    JObject crash = entries[^1];
    Assert.Equal("crash", (string?)crash["kind"]);
    Assert.Equal("client", (string?)crash["side"]);
    Assert.Equal(
      "System.InvalidOperationException: Missing axle stand shape iiex:shapes/axle-stand-west.json",
      (string?)crash["error"]
    );
    Assert.Equal(
      new[] { "iiex@0.1.0", "exlib@0.8.3" },
      crash["mods"]!.Select(m => (string)m!).ToArray()
    );
    Assert.DoesNotContain("Crash written", (string?)crash["stack"]);
    Assert.False(_rig.System.ClientRecordingActive);
  }

  // Fails when Read takes any Fatal line for a crash.
  [Fact]
  public void A_plain_fatal_line_is_a_log_entry_and_the_recording_goes_on()
  {
    _rig.ClientLog.Expect(EnumLogType.Fatal, "Already saving");
    _rig.StartClient();
    _rig.System.Start("all", false);

    _rig.World.ClientApi.Logger.Fatal(
      "Already saving, will ignore save this time"
    );
    _rig.ClientClick(new BlockPos(102, 63, 201));
    _rig.RunCallbacks();

    Assert.True(_rig.System.ClientRecordingActive);
    _rig.System.Stop();
    List<JObject> entries = ZipEntries();
    Assert.DoesNotContain(entries, e => (string?)e["kind"] == "crash");
    Assert.Contains(
      entries,
      e =>
        (string?)e["kind"] == "log"
        && (string?)e["level"] == "Fatal"
        && ((string?)e["message"])!.StartsWith("Already saving")
    );
    Assert.Contains(entries, e => (string?)e["kind"] == "shot");
  }

  // Fails when the stack is dropped, or when the cut is not marked.
  [Fact]
  public void The_stack_is_kept_and_cut_at_its_cap()
  {
    string format = "Exception: {0}\n{1}{2}";

    JObject cut = RecorderCrash.Read(
      EnumLogType.Fatal,
      format,
      ["boom", "", new string('s', 20000)]
    )!;
    JObject whole = RecorderCrash.Read(
      EnumLogType.Fatal,
      format,
      ["boom", "inner ", "   at Here()"]
    )!;

    Assert.Equal(RecorderCrash.StackChars, ((string)cut["stack"]!).Length);
    Assert.True((bool)cut["stackCut"]!);
    Assert.Equal("inner    at Here()", (string?)whole["stack"]);
    Assert.Null(whole["stackCut"]);
  }

  private const string TickStack =
    "   at Vintagestory.GameContent.BlockAxle.Tick() in BlockAxle.cs:line 9\n"
    + "   at Vintagestory.Server.ServerMain.Process() in ServerMain.cs:line 1557";
  private const string OtherStack =
    "   at Vintagestory.GameContent.BlockAxle.Tick() in BlockAxle.cs:line 9\n"
    + "   at Vintagestory.Server.ServerMain.HandlePacket() in ServerMain.cs:line 20";
  private const string ThreadLine =
    "Caught unhandled exception in thread '{0}'. Shutting down";

  // Fails when the ServerMain.Process check is dropped.
  [Fact]
  public void A_server_tick_exception_is_a_crash()
  {
    JObject crash = RecorderCrash.Read(
      EnumLogType.Error,
      "Exception: {0}\n{1}{2}",
      ["tick failed", "", TickStack]
    )!;

    Assert.Equal("tick failed", (string?)crash["error"]);
    Assert.Equal(TickStack, (string?)crash["stack"]);
  }

  // Fails when the thread mark check is dropped.
  [Fact]
  public void A_thread_crash_line_and_its_exception_are_a_crash()
  {
    Assert.Null(RecorderCrash.Read(EnumLogType.Fatal, ThreadLine, ["Worker"]));

    JObject crash = RecorderCrash.Read(
      EnumLogType.Error,
      "Exception: {0}\n{1}{2}",
      ["worker failed", "", OtherStack]
    )!;

    Assert.Equal("worker failed", (string?)crash["error"]);
  }

  // Fails when every Error exception line is read as a crash.
  [Fact]
  public void A_plain_error_exception_is_a_log_entry_and_the_recording_goes_on()
  {
    _rig.ClientLog.Expect(EnumLogType.Error, "other mod failed");
    _rig.StartClient();
    _rig.System.Start("all", false);

    _rig.World.ClientApi.Logger.Error(
      "Exception: {0}\n{1}{2}",
      "other mod failed",
      "",
      OtherStack
    );
    _rig.ClientClick(new BlockPos(102, 63, 201));
    _rig.RunCallbacks();

    Assert.True(_rig.System.ClientRecordingActive);
    _rig.System.Stop();
    List<JObject> entries = ZipEntries();
    Assert.DoesNotContain(entries, e => (string?)e["kind"] == "crash");
    Assert.Contains(
      entries,
      e =>
        (string?)e["kind"] == "log"
        && (string?)e["level"] == "Error"
        && ((string?)e["message"])!.Contains("other mod failed")
    );
  }

  // Fails when the mark is a plain static.
  [Fact]
  public async System.Threading.Tasks.Task The_thread_mark_holds_for_its_own_thread_only()
  {
    RecorderCrash.Read(EnumLogType.Fatal, ThreadLine, ["Worker"]);

    JObject? other = await System.Threading.Tasks.Task.Run(() =>
      RecorderCrash.Read(
        EnumLogType.Error,
        "Exception: {0}\n{1}{2}",
        ["elsewhere", "", OtherStack]
      )
    );

    Assert.Null(other);
    Assert.NotNull(
      RecorderCrash.Read(
        EnumLogType.Error,
        "Exception: {0}\n{1}{2}",
        ["here", "", TickStack]
      )
    );
    RecorderCrash.Read(EnumLogType.Fatal, ThreadLine, ["Worker"]);
    Assert.NotNull(
      RecorderCrash.Read(
        EnumLogType.Error,
        "Exception: {0}\n{1}{2}",
        ["own", "", OtherStack]
      )
    );
  }

  // Fails when the mark is never cleared.
  [Fact]
  public void The_thread_mark_holds_for_the_next_line_only()
  {
    RecorderCrash.Read(EnumLogType.Fatal, ThreadLine, ["Worker"]);
    Assert.Null(RecorderCrash.Read(EnumLogType.Warning, "between", []));

    Assert.Null(
      RecorderCrash.Read(
        EnumLogType.Error,
        "Exception: {0}\n{1}{2}",
        ["late", "", OtherStack]
      )
    );
  }

  // Fails when the try/catch around the crash write is removed.
  [Fact]
  public void A_failed_crash_write_logs_a_warning_and_never_throws()
  {
    _rig.ClientLog.Expect(EnumLogType.Fatal, "Critical error occurred");
    _rig.ClientLog.Expect(EnumLogType.Warning, "Play recording not written");
    _rig.StartClient();
    File.WriteAllText(_rig.Folder, "in the way");
    try
    {
      _rig.System.Start("all", false);

      _rig.World.ClientApi.Logger.Fatal("{0}", Report);

      Assert.Single(
        _rig.ClientLog.Warnings,
        w => w.Contains("Play recording not written")
      );
    }
    finally
    {
      File.Delete(_rig.Folder);
    }
  }

  // Fails when the stack is sent whatever the player's privilege.
  [Fact]
  public void A_player_without_controlserver_gets_the_error_without_the_stack()
  {
    _rig.World.Log.Expect(EnumLogType.Fatal, "axle shaft sheared");
    _rig.Player.HasPrivilege(Privilege.controlserver).Returns(false);
    Begin();

    _rig.World.Api.Logger.LogException(
      EnumLogType.Fatal,
      Thrown("axle shaft sheared")
    );

    JObject crash = ZipEntries()[^1];
    Assert.Equal("crash", (string?)crash["kind"]);
    Assert.Equal("axle shaft sheared", (string?)crash["error"]);
    Assert.Null(crash["stack"]);
    Assert.True((bool)crash["stackHidden"]!);
  }

  // Fails when the client's re-entry guard is removed.
  [Fact]
  public void A_second_crash_writes_nothing_more()
  {
    _rig.ClientLog.Expect(EnumLogType.Fatal, "Critical error occurred");
    _rig.StartClient();
    _rig.System.Start("all", false);
    var written = new List<string>();
    _rig.System.FileWritten += written.Add;

    _rig.World.ClientApi.Logger.Fatal("{0}", Report);
    _rig.World.ClientApi.Logger.Fatal("{0}", Report);

    Assert.Single(written);
    Assert.Single(ZipEntries(), e => (string?)e["kind"] == "crash");
  }

  // Fails when the system's Dispose leaves a crashed client half hooked (mutant: no DisposeCrashed in Dispose).
  [Fact]
  public void A_crashed_client_half_takes_its_hooks_off_with_its_world()
  {
    _rig.ClientLog.Expect(EnumLogType.Fatal, "Critical error occurred");
    _rig.StartClient();
    _rig.System.Start("all", false);
    _rig.World.ClientApi.Logger.Fatal("{0}", Report);

    _rig.System.Dispose();

    Assert.DoesNotContain(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession
    );
    Assert.False(RecorderLoad.Keying);
  }

  // Fails when a recording begun after a crash leaves the crashed half hooked beside it (mutant: no DisposeCrashed in
  // Start), so a config change is written to both.
  [Fact]
  public void A_recording_begun_after_a_crash_is_the_only_one_hooked()
  {
    _rig.ClientLog.Expect(EnumLogType.Fatal, "Critical error occurred");
    _rig.StartClient();
    _rig.System.Start("all", false);
    _rig.World.ClientApi.Logger.Fatal("{0}", Report);

    _rig.System.Start("all", false);

    Assert.Single(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession
    );
    Assert.True(RecorderLoad.Keying);
  }

  // Fails when an off-thread crash is sent at once, or never.
  [Fact]
  public async System.Threading.Tasks.Task An_off_thread_server_crash_is_sent_on_the_next_pass()
  {
    _rig.World.Log.Expect(EnumLogType.Fatal, "jammed off thread");
    Begin();
    Exception thrown = Thrown("jammed off thread");

    await System.Threading.Tasks.Task.Run(() =>
      _rig.World.Api.Logger.LogException(EnumLogType.Fatal, thrown)
    );

    Assert.DoesNotContain(_rig.Entries(), e => (string?)e["kind"] == "crash");
    _rig.Pass(1);
    JObject crash = _rig.Last("crash");
    Assert.Equal("jammed off thread", (string?)crash["error"]);
    Assert.Equal("server", (string?)crash["side"]);
  }
}
#endif
