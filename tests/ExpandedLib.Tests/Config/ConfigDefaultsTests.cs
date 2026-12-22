using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ExpandedLib.Config;
using ExpandedLib.Industry;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Untouched values following coded defaults across loads, and values moving between
/// sections.</summary>
public class ConfigDefaultsTests {
  private const string FileName = "fake.json";
  private const string ModId = "fakemod";

  // The coded default stands for the build that runs; a test changes it to update the mod.
  internal sealed class Updated : IExVersionedConfig {
    public static int Default = 50;
    public string? ConfigVersion { get; set; }
    public int ValueA { get; set; } = Default;
    public float Rate { get; set; } = 1.5f;
    public List<string> Names { get; set; } = ["a"];
  }

  private sealed class Disk {
    public JObject? Stored;
    public readonly RecordingLogger Logger = new();

    public JObject Section(string id = ModId) => (JObject)Stored![id]!;

    public ICoreAPI Api(EnumAppSide side = EnumAppSide.Server) {
      var api = Substitute.For<ICoreAPI>();
      api.Logger.Returns(Logger);
      api.Side.Returns(side);
      var mod = Substitute.For<Mod>();
      typeof(Mod)
        .GetProperty("Info")!
        .SetValue(mod, new ModInfo { Version = "1.0.0" });
      api.ModLoader.GetMod("exlib").Returns(mod);
      api.LoadModConfig<JObject>(Arg.Any<string>())
        .Returns(_ => (JObject?)Stored?.DeepClone());
      api.When(a => a.StoreModConfig(Arg.Any<JObject>(), Arg.Any<string>()))
        .Do(ci => Stored = (JObject)ci.Arg<JObject>().DeepClone());
      return api;
    }
  }

  private static Disk With(string json) =>
    new() { Stored = JObject.Parse(json) };

  private static Updated Load(
    Disk disk,
    int coded,
    bool resetUnrecorded = false,
    EnumAppSide side = EnumAppSide.Server
  ) {
    Updated.Default = coded;
    var store = new ExConfigRegister<Updated>(FileName, ModId) {
      ResetUnrecorded = resetUnrecorded,
    };
    store.Load(disk.Api(side));
    return store.Config;
  }

  [Fact]
  public void An_untouched_value_takes_the_new_coded_default() {
    var disk = new Disk();
    Load(disk, coded: 50);

    Assert.Equal(100, Load(disk, coded: 100).ValueA);
    Assert.Equal(100, (int)disk.Section()["$defaults"]!["ValueA"]!);
  }

  [Fact]
  public void A_tuned_value_stays_and_records_the_new_coded_default() {
    var disk = new Disk();
    Load(disk, coded: 50);
    disk.Section()["ValueA"] = 7;

    Assert.Equal(7, Load(disk, coded: 100).ValueA);
    Assert.Equal(100, (int)disk.Section()["$defaults"]!["ValueA"]!);
  }

  [Fact]
  public void A_value_tuned_back_to_the_old_default_follows() {
    var disk = new Disk();
    Load(disk, coded: 50);
    disk.Section()["ValueA"] = 7;
    Load(disk, coded: 50);
    disk.Section()["ValueA"] = 50;

    Assert.Equal(100, Load(disk, coded: 100).ValueA);
  }

  [Fact]
  public void A_number_written_without_its_fraction_is_still_untouched() {
    Disk disk = With(
      """{ "fakemod": { "Rate": 2, "$defaults": { "Rate": 2.0 } } }"""
    );

    Assert.Equal(1.5f, Load(disk, coded: 50).Rate);
  }

  [Fact]
  public void A_section_without_a_record_keeps_its_values_and_gains_one() {
    Disk disk = With("""{ "fakemod": { "ValueA": 7 } }""");

    Assert.Equal(7, Load(disk, coded: 100).ValueA);
    Assert.Equal(100, (int)disk.Section()["$defaults"]!["ValueA"]!);
  }

  [Fact]
  public void A_section_without_a_record_is_reset_once_where_asked() {
    Disk disk = With("""{ "fakemod": { "ValueA": 7 } }""");

    Assert.Equal(100, Load(disk, coded: 100, resetUnrecorded: true).ValueA);
    disk.Section()["ValueA"] = 9;

    Assert.Equal(9, Load(disk, coded: 100, resetUnrecorded: true).ValueA);
  }

  [Theory]
  [InlineData("""{ "ValueA": 7 }""", 7)]
  [InlineData("""{ "ValueA": 50, "$defaults": { "ValueA": 50 } }""", 50)]
  public void A_client_reads_its_file_as_stored(string section, int value) {
    Disk disk = With($$"""{ "fakemod": {{section}} }""");

    Updated config = Load(
      disk,
      coded: 100,
      resetUnrecorded: true,
      side: EnumAppSide.Client
    );

    Assert.Equal(value, config.ValueA);
  }

  [Fact]
  public void A_stored_list_replaces_the_coded_one() {
    Disk disk = With("""{ "fakemod": { "Names": ["b"] } }""");
    Load(disk, coded: 50);

    Assert.Equal(["b"], Load(disk, coded: 50).Names);
  }

  [Fact]
  public void A_synced_list_replaces_the_coded_one() {
    var store = new ExConfigRegister<Updated>(FileName, ModId);

    store.ImportJson("""{ "Names": ["b"] }""");

    Assert.Equal(["b"], store.Config.Names);
  }

  [Fact]
  public void A_key_the_config_does_not_declare_is_kept_unless_it_differs_only_in_case() {
    Disk disk = With("""{ "fakemod": { "Other": 3, "valuea": 7 } }""");
    Load(disk, coded: 50);

    Assert.Equal(3, (int)disk.Section()["Other"]!);
    Assert.Null(disk.Section().Property("valuea"));
    Assert.Equal(7, (int)disk.Section()["ValueA"]!);
  }

  #region Key migration

  private static readonly string[] CoreValues =
  [
    "AmbientTemperature",
    "FastForwardBudgetMs",
    "FastForwardExactSeconds",
    "RunChecksOnLoad",
    "AllowPlayRecorder",
  ];

  private static JObject Preview6() =>
    JObject.Parse(
      File.ReadAllText(
        Path.Combine(
          AppContext.BaseDirectory,
          "Config",
          "Fixtures",
          "ex_values_preview6.json"
        )
      )
    );

  private static object Store(Type accessor) =>
    accessor
      .GetField("_store", BindingFlags.NonPublic | BindingFlags.Static)!
      .GetValue(null)!;

  // The stores the two generated accessors declare, loaded in the order the mod systems run.
  private static (ExlibConfig, IndustryConfig) LoadBoth(Disk disk) {
    var declared = (ExConfigRegister<IndustryConfig>)
      Store(typeof(IndustryValues));
    var core = new ExConfigRegister<ExlibConfig>("ex_values.json", "exlib");
    var industry = new ExConfigRegister<IndustryConfig>(
      declared.FileName,
      declared.ModId
    ) {
      MovedKeysFrom = declared.MovedKeysFrom,
    };
    ICoreAPI api = disk.Api();
    core.Load(api);
    industry.Load(api);
    return (core.Config, industry.Config);
  }

  [Fact]
  public void A_preview_file_reads_into_the_same_values_after_the_keys_move() {
    var disk = new Disk { Stored = Preview6() };
    var old = (JObject)Preview6()["exlib"]!;

    (ExlibConfig core, IndustryConfig industry) = LoadBoth(disk);

    Assert.Equal(150, industry.MoltenFlowRate);
    Assert.False(industry.MpShaftFailure);
    Assert.True(core.AllowPlayRecorder);
    var read = JObject.FromObject(industry);
    var moved = old.Properties()
      .Where(p => p.Name != "ConfigVersion" && !CoreValues.Contains(p.Name))
      .ToList();
    Assert.Equal(42, moved.Count);
    Assert.All(
      moved,
      p => {
        Assert.Equal((double)p.Value, (double)read[p.Name]!, 4);
        Assert.Null(disk.Section("exlib")[p.Name]);
        Assert.NotNull(disk.Section("exlib.industry")[p.Name]);
      }
    );
    Assert.Equal("1.0.0", industry.ConfigVersion);
  }

  [Fact]
  public void Moved_keys_move_once() {
    var disk = new Disk { Stored = Preview6() };
    LoadBoth(disk);
    JObject first = (JObject)disk.Stored!.DeepClone();
    disk.Logger.Clear();

    (_, IndustryConfig industry) = LoadBoth(disk);

    Assert.Equal(150, industry.MoltenFlowRate);
    Assert.True(JToken.DeepEquals(first, disk.Stored));
    Assert.DoesNotContain(
      disk.Logger.Entries,
      e => e.Message.Contains("Moved")
    );
  }

  [Fact]
  public void A_value_already_in_the_new_section_wins_over_the_old_key() {
    Disk disk = With(
      """
      { "exlib": { "MoltenFlowRate": 150 }, "exlib.industry": { "MoltenFlowRate": 70 } }
      """
    );

    (_, IndustryConfig industry) = LoadBoth(disk);

    Assert.Equal(70, industry.MoltenFlowRate);
    Assert.Null(disk.Section("exlib")["MoltenFlowRate"]);
  }

  #endregion
}
