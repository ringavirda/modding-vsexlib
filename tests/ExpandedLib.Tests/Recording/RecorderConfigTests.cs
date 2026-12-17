#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Config;
using ExpandedLib.Recording;
using ExpandedLib.DevTools;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the config notice and the <c>config</c> and <c>settings</c> entries: which changes raise it, which
/// half writes it, the watchers the client half adds and removes, and that a recording outlives the recorder switch
/// being turned off.</summary>
public sealed class RecorderConfigTests : IDisposable
{
  private const string Section = "recordercfg";

  private readonly RecorderRig _rig = new();
  private readonly List<ExConfigChange> _seen = [];

  public RecorderConfigTests() => ExConfigChanges.Changed += Seen;

  public void Dispose()
  {
    ExConfigChanges.Changed -= Seen;
    _rig.Dispose();
  }

  private void Seen(ExConfigChange change)
  {
    if (change.Section == Section)
      lock (_seen)
        _seen.Add(change);
  }

  private static ExConfigRegister<EditableConfig> Register() =>
    new("recordercfg.json", Section);

  private static ISettings Settings(RecorderRig rig) =>
    rig.World.ClientApi.Settings;

  private void BeginServerFed()
  {
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns("Test");
    Settings(_rig).String["language"].Returns("en");
    Settings(_rig).Float["guiScale"].Returns(1f);
    _rig.StartClient();
    _rig.Begin();
  }

  private JObject[] Written(IEnumerable<JObject> entries, string kind) =>
    [
      .. entries.Where(e =>
        (string?)e["kind"] == kind && ((string?)e["section"] is null or Section)
      ),
    ];

  private JObject[] InZip(string kind)
  {
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    return Written(doc.Entries, kind);
  }

  // Fails when Set stops raising the notice, or raises it with another side, key or text.
  [Fact]
  public void A_set_that_changes_a_value_notices_on_the_server()
  {
    Register().Set("count", "11");

    ExConfigChange change = Assert.Single(_seen);
    Assert.Equal(
      new ExConfigChange(Section, "Count", "10", "11", EnumAppSide.Server),
      change
    );
  }

  // Fails when Set raises the notice without comparing the formatted text.
  [Fact]
  public void A_set_to_the_same_text_notices_nothing()
  {
    ExConfigRegister<EditableConfig> register = Register();

    register.Set("Count", "10");
    register.Set("Rate", "1.50");

    Assert.Empty(_seen);
  }

  // Fails when a value that does not parse still raises the notice.
  [Fact]
  public void A_set_that_does_not_parse_notices_nothing()
  {
    Register().Set("Count", "many");

    Assert.Empty(_seen);
  }

  // Fails when a value outside its range still raises the notice.
  [Fact]
  public void A_set_out_of_range_notices_nothing()
  {
    ExConfigEditResult result = Register().Set("Ratio", "2");

    Assert.Equal(ExConfigEditStatus.OutOfRange, result.Status);
    Assert.Empty(_seen);
  }

  // Fails when ImportJson stops raising, or raises on the server side.
  [Fact]
  public void An_import_that_changes_a_value_notices_on_the_client()
  {
    Register().ImportJson("{\"Label\":\"other\"}");

    ExConfigChange change = Assert.Single(_seen);
    Assert.Equal(
      new ExConfigChange(
        Section,
        "Label",
        "normal",
        "other",
        EnumAppSide.Client
      ),
      change
    );
  }

  // Fails when ImportJson raises a notice for each value instead of each change.
  [Fact]
  public void An_import_that_changes_nothing_notices_nothing()
  {
    ExConfigRegister<EditableConfig> register = Register();

    register.ImportJson(register.ExportJson());

    Assert.Empty(_seen);
  }

  // Fails when Load stops diffing the values, or raises on the side of the other half.
  [Theory]
  [InlineData(EnumAppSide.Server)]
  [InlineData(EnumAppSide.Client)]
  public void A_load_that_changes_a_value_notices_on_the_side_of_its_api(
    EnumAppSide side
  )
  {
    var api = Substitute.For<ICoreAPI>();
    api.Logger.Returns(new RecordingLogger());
    api.Side.Returns(side);
    var modLoader = Substitute.For<IModLoader>();
    modLoader.GetMod(Section).Returns((Mod?)null);
    api.ModLoader.Returns(modLoader);
    api.LoadModConfig<JObject>("recordercfg.json")
      .Returns(new JObject { [Section] = new JObject { ["Count"] = 42 } });

    Register().Load(api);

    ExConfigChange change = Assert.Single(_seen);
    Assert.Equal(
      new ExConfigChange(Section, "Count", "10", "42", side),
      change
    );
  }

  // Fails when the server half writes a notice of the client side, or none of its own.
  [Fact]
  public void The_server_half_writes_the_server_notices_only()
  {
    BeginServerFed();
    ExConfigRegister<EditableConfig> register = Register();

    register.Set("Count", "11");
    register.ImportJson("{\"Count\":11,\"Rate\":3.5}");
    _rig.System.Stop(_rig.Player);

    JObject entry = Assert.Single(Written(_rig.Entries(), "config"));
    Assert.Equal(Section, (string?)entry["section"]);
    Assert.Equal("Count", (string?)entry["key"]);
    Assert.Equal("10", (string?)entry["old"]);
    Assert.Equal("11", (string?)entry["new"]);
    Assert.NotNull(entry["costMs"]);
  }

  // Fails when the client half writes a notice of the server side, or none of its own.
  [Fact]
  public void The_client_half_writes_the_client_notices_only()
  {
    BeginServerFed();
    ExConfigRegister<EditableConfig> register = Register();

    register.Set("Count", "11");
    register.ImportJson("{\"Count\":11,\"Rate\":3.5}");
    _rig.System.Stop(_rig.Player);

    JObject[] entries = InZip("config");
    Assert.Equal(
      ["Count", "Rate"],
      entries.Select(e => (string?)e["key"]).Order()
    );
    JObject own = entries.Single(e => (string?)e["key"] == "Rate");
    Assert.Equal("1.5", (string?)own["old"]);
    Assert.Equal("3.5", (string?)own["new"]);
    Assert.NotNull(own["costMs"]);
  }

  // Fails when the server half's handler stays on the notice after the stop.
  [Fact]
  public void The_server_half_leaves_the_notice_at_the_stop()
  {
    BeginServerFed();
    Assert.Contains(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession r && r.Side == EnumAppSide.Server
    );

    _rig.System.Stop(_rig.Player);

    Assert.DoesNotContain(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession r && r.Side == EnumAppSide.Server
    );
  }

  // Fails when the system's Dispose drops a running recording without detaching it (mutant: no Detach in
  // PlayRecorderModSystem.Dispose), so its handler outlives the world.
  [Fact]
  public void A_recording_still_running_leaves_the_notice_with_its_world()
  {
    BeginServerFed();

    _rig.System.Dispose();

    Assert.DoesNotContain(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession
    );
  }

  // Fails when the client half's handler stays on the notice after the stop.
  [Fact]
  public void The_client_half_leaves_the_notice_at_the_stop()
  {
    BeginServerFed();
    Assert.Contains(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession r && r.Side == EnumAppSide.Client
    );

    _rig.System.Stop(_rig.Player);

    Assert.DoesNotContain(
      ExConfigChanges.Subscribers(),
      s => s is ExlibRecordingSession r && r.Side == EnumAppSide.Client
    );
  }

  // Fails when the entry leaves out the key, the old value held or the new one, or reads a kind through the wrong
  // accessor.
  [Fact]
  public void A_watcher_fire_that_changes_a_value_writes_a_settings_entry()
  {
    BeginServerFed();

    _rig.SettingChanges(Settings(_rig).String, "language", "uk");
    _rig.SettingChanges(Settings(_rig).Float, "guiScale", 1.5f);
    _rig.SettingChanges(Settings(_rig).Bool, "bloom", true);
    _rig.SettingChanges(Settings(_rig).Int, "viewDistance", 256);
    _rig.System.Stop(_rig.Player);

    JObject[] entries = InZip("settings");
    Assert.Equal(
      ["language", "guiScale", "bloom", "viewDistance"],
      entries.Select(e => (string?)e["which"])
    );
    Assert.Equal("en", (string?)entries[0]["old"]);
    Assert.Equal("uk", (string?)entries[0]["new"]);
    Assert.Equal(1.0, (double)entries[1]["old"]!);
    Assert.Equal(1.5, (double)entries[1]["new"]!);
    Assert.False((bool)entries[2]["old"]!);
    Assert.True((bool)entries[2]["new"]!);
    Assert.Equal(256, (int)entries[3]["new"]!);
    Assert.All(entries, e => Assert.NotNull(e["costMs"]));
  }

  // Fails when an equal value is written, or the value held is not the last one.
  [Fact]
  public void A_watcher_fire_of_an_equal_value_writes_nothing_and_the_old_is_the_last_held()
  {
    BeginServerFed();

    _rig.SettingChanges(Settings(_rig).String, "language", "en");
    _rig.SettingChanges(Settings(_rig).String, "language", "uk");
    _rig.SettingChanges(Settings(_rig).String, "language", "uk");
    _rig.SettingChanges(Settings(_rig).String, "language", "de");
    _rig.System.Stop(_rig.Player);

    JObject[] entries = InZip("settings");
    Assert.Equal(
      [("en", "uk"), ("uk", "de")],
      entries.Select(e => ((string?)e["old"], (string?)e["new"]))
    );
  }

  // Fails when a key of the table keeps its watcher after the stop, or one is removed under another handler.
  [Fact]
  public void Every_watcher_added_is_removed_at_the_stop()
  {
    BeginServerFed();
    ISettings settings = Settings(_rig);
    var added = Pairs(settings, "AddWatcher");
    Assert.Equal(RecorderClientSettings.Table.Count, added.Count);
    Assert.Empty(Pairs(settings, "RemoveWatcher"));

    _rig.System.Stop(_rig.Player);

    Assert.Equal(added, Pairs(settings, "RemoveWatcher"));
  }

  private static List<(string Key, object Handler)> Pairs(
    ISettings settings,
    string method
  ) =>
    [
      .. new object[]
      {
        settings.Bool,
        settings.Int,
        settings.Float,
        settings.String,
      }.SelectMany(values =>
        values
          .ReceivedCalls()
          .Where(call => call.GetMethodInfo().Name == method)
          .Select(call =>
            ((string)call.GetArguments()[0]!, call.GetArguments()[1]!)
          )
      ),
    ];

  // Fails when the recording refuses to stop or to save with the switch off, or leaves the change out.
  [Fact]
  public void The_switch_turned_off_mid_recording_is_written_and_the_recording_still_saves()
  {
    bool before = ExlibValues.AllowPlayRecorder;
    var server = new ExConfigRegister<ExlibConfig>("recordercfg.json", Section);
    var client = new ExConfigRegister<ExlibConfig>("recordercfg.json", Section);
    server.Set("AllowPlayRecorder", "true");
    client.ImportJson(server.ExportJson());
    BeginServerFed();
    try
    {
      ExlibValues.Edit(c => c.AllowPlayRecorder = false);
      server.Set("AllowPlayRecorder", "false");
      client.ImportJson(server.ExportJson());

      TextCommandResult stop = RecordSubCommand.DispatchStop(
        _rig.System,
        _rig.Player,
        "en"
      );

      Assert.Equal(EnumCommandStatus.Success, stop.Status);
      Assert.True(string.IsNullOrEmpty(stop.StatusMessage));
      Assert.False(_rig.System.IsRecording(_rig.Player));
      JObject[] entries = InZip("config");
      Assert.Equal(2, entries.Length);
      Assert.All(
        entries,
        e =>
        {
          Assert.Equal("AllowPlayRecorder", (string?)e["key"]);
          Assert.Equal("true", (string?)e["old"]);
          Assert.Equal("false", (string?)e["new"]);
        }
      );
    }
    finally
    {
      ExlibValues.Edit(c => c.AllowPlayRecorder = before);
    }
  }
}
#endif
