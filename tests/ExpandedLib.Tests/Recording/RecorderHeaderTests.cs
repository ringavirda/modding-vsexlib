#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.Config;
using ExpandedLib.Recording;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the header both halves write: loaded mods and config sections are listed, a method patched
/// under a held mod id is listed and one patched under a foreign id is not, and the Start control carries the
/// header. Fails when the owner filter is dropped from <c>RecorderHeaders.Patches</c>.</summary>
[Collection(ExHarmonyCollection.Name)]
public sealed class RecorderHeaderTests : IDisposable
{
  private const string HeldId = "exlibtest.recorderheader-held";
  private const string Category = "exlibtest.recorderheader-category";

  private static class HeldTarget
  {
    public static void Method() { }
  }

  [HarmonyPatchCategory(Category)]
  [HarmonyPatch(typeof(HeldTarget), nameof(HeldTarget.Method))]
  private static class HeldPatch
  {
    private static void Prefix() { }
  }

  private static class ForeignTarget
  {
    public static void Method() { }
  }

  private sealed class FakeConfig : IExConfigAccess
  {
    public string ModId => "exlibtest-recorder";
    public string FileName => "exlibtest-recorder.json";
    public IReadOnlyList<string> ValueNames => ["speed"];

    public bool TryGet(string name, out string canonicalName, out string value)
    {
      canonicalName = name;
      value = "3";
      return true;
    }

    public ExConfigEditResult Set(string name, string raw) =>
      throw new NotSupportedException();

    public string ExportJson() => """{"speed":3}""";

    public void ImportJson(string json) { }
  }

  private readonly RecorderRig _rig = new();
  private readonly HarmonyFixture _held = new(
    HeldId,
    typeof(RecorderHeaderTests).Assembly,
    Category
  );
  private readonly Harmony _foreign = new("exlibtest.recorderheader-foreign");

  public RecorderHeaderTests()
  {
    _foreign.Patch(
      typeof(ForeignTarget).GetMethod(nameof(ForeignTarget.Method)),
      prefix: new HarmonyMethod(
        typeof(RecorderHeaderTests).GetMethod(
          nameof(ForeignPrefix),
          BindingFlags.Static | BindingFlags.NonPublic
        )
      )
    );
    ExConfigProfiles.Register(new FakeConfig());
    _rig.World.Mods.Add("iiex", "2.0.0");
  }

  private static void ForeignPrefix() { }

  public void Dispose()
  {
    _foreign.UnpatchAll(_foreign.Id);
    _held.Dispose();
    ExConfigProfiles.ResetForWorld();
    _rig.Dispose();
  }

  private JObject Header() =>
    RecorderHeaders.Build(
      _rig.World.Api,
      "all",
      new DateTime(2026, 11, 29, 1, 2, 3, DateTimeKind.Utc),
      RecorderRig.Origin
    );

  private JObject ClientHeader()
  {
    ICoreClientAPI capi = _rig.World.ClientApi;
    capi.ModLoader.Returns(_rig.World.Mods);
    return RecorderHeaders.Build(
      capi,
      "all",
      new DateTime(2026, 11, 29, 1, 2, 3, DateTimeKind.Utc),
      null
    );
  }

  private static void Keys(
    ICoreClientAPI capi,
    params (string Code, KeyCombination Mapping)[] keys
  )
  {
    var map = new Vintagestory.API.Datastructures.OrderedDictionary<
      string,
      HotKey
    >();
    foreach ((string code, KeyCombination mapping) in keys)
      map.Add(code, new HotKey { Code = code, CurrentMapping = mapping });
    capi.Input.HotKeys.Returns(map);
  }

  // Fails when a key leaves RecorderClientSettings.Table or the value is read through the wrong accessor.
  [Fact]
  public void The_client_header_holds_every_listed_setting_with_its_value()
  {
    ISettings settings = _rig.World.ClientApi.Settings;
    settings.String["language"].Returns("uk");
    settings.Float["guiScale"].Returns(1.5f);
    settings.Int["viewDistance"].Returns(384);
    settings.Bool["smoothShadows"].Returns(true);
    settings.Int["mipmapLevel"].Returns(3);
    settings.Int["godRays"].Returns(2);
    settings.Bool["wavingStuff"].Returns(true);
    settings.Bool["showBlockInteractionHelp"].Returns(true);

    var values = (JObject)ClientHeader()["settings"]!;

    Assert.Equal("uk", (string?)values["language"]);
    Assert.Equal(1.5, (double)values["guiScale"]!);
    Assert.Equal(384, (int)values["viewDistance"]!);
    Assert.True((bool)values["smoothShadows"]!);
    Assert.Equal(3, (int)values["mipmapLevel"]!);
    Assert.Equal(2, (int)values["godRays"]!);
    Assert.True((bool)values["wavingStuff"]!);
    Assert.True((bool)values["showBlockInteractionHelp"]!);
    Assert.Equal(
      [
        "language",
        "guiScale",
        "viewDistance",
        "graphicsPresetId",
        "smoothShadows",
        "ssaoQuality",
        "shadowMapQuality",
        "lodBias",
        "lodBiasFar",
        "wavingStuff",
        "liquidFoamAndShinyEffect",
        "mipmapLevel",
        "occlusionculling",
        "highQualityAnimations",
        "renderMetaBlocks",
        "transparentRenderPass",
        "maxDynamicLights",
        "selectedBlockOutline",
        "ssaa",
        "fxaa",
        "bloom",
        "godRays",
        "showBlockInfoHud",
        "showBlockInteractionHelp",
      ],
      values.Properties().Select(p => p.Name)
    );
  }

  // Fails when the header writes the hotkeys unsorted or as anything but the game's printed combination.
  [Fact]
  public void The_client_header_holds_every_hotkey_code_sorted_with_its_combination()
  {
    Keys(
      _rig.World.ClientApi,
      ("sprint", new KeyCombination { KeyCode = (int)GlKeys.LShift }),
      (
        "floorplan",
        new KeyCombination { KeyCode = (int)GlKeys.F, Ctrl = true }
      ),
      ("chat", new KeyCombination { KeyCode = (int)GlKeys.T })
    );

    var keys = (JObject)ClientHeader()["keys"]!;

    Assert.Equal(
      ["chat", "floorplan", "sprint"],
      keys.Properties().Select(p => p.Name)
    );
    Assert.Equal(
      new KeyCombination { KeyCode = (int)GlKeys.F, Ctrl = true }.ToString(),
      (string?)keys["floorplan"]
    );
    Assert.Equal("Shift", (string?)keys["sprint"]);
  }

  // Fails when the side check lets the settings and keys into the server's header.
  [Fact]
  public void The_server_header_holds_neither_settings_nor_keys()
  {
    JObject header = Header();

    Assert.Null(header["settings"]);
    Assert.Null(header["keys"]);
  }

  // Fails when a section is built outside Section, so one throwing read loses the header or the other section.
  [Fact]
  public void A_throwing_settings_read_gives_an_error_for_that_section_only()
  {
    ICoreClientAPI capi = _rig.World.ClientApi;
    capi.Settings.Int["viewDistance"]
      .Returns(_ => throw new InvalidOperationException("no settings"));
    Keys(capi, ("chat", new KeyCombination { KeyCode = (int)GlKeys.T }));

    JObject header = ClientHeader();

    Assert.Equal("no settings", (string?)header["settings"]!["error"]);
    Assert.Equal("T", (string?)header["keys"]!["chat"]);
    Assert.Equal("Client", (string?)header["side"]);
  }

  // Fails when a throwing hotkey read takes the settings section down with it.
  [Fact]
  public void A_throwing_hotkey_read_gives_an_error_for_that_section_only()
  {
    ICoreClientAPI capi = _rig.World.ClientApi;
    capi.Input.HotKeys.Returns(_ =>
      throw new InvalidOperationException("no keys")
    );

    JObject header = ClientHeader();

    Assert.Equal("no keys", (string?)header["keys"]!["error"]);
    Assert.NotNull(header["settings"]!["language"]);
  }

  // Fails when the header drops the state at the player.
  [Fact]
  public void The_header_holds_the_time_and_speed_at_the_start()
  {
    _rig.World.AdvanceHours(30);
    var state = (JObject)Header()["state"]!;
    Assert.Equal(30.0, (double)state["totalHours"]!, 3);
    Assert.Equal(60.0, (double)state["speed"]!);
    Assert.Equal(0.5, (double)state["speedMul"]!);
    Assert.IsType<JObject>(state["weather"]);
  }

  [Fact]
  public void HeldIds_lists_the_id_a_fixture_holds()
  {
    Assert.Contains(HeldId, ExHarmony.HeldIds());
  }

  [Fact]
  public void Header_lists_game_start_mods_and_config_sections()
  {
    JObject header = Header();

    Assert.Equal("2026-11-29T01:02:03Z", (string?)header["start"]);
    Assert.Equal("all", (string?)header["choice"]);
    Assert.Contains(
      header["mods"]!,
      m => (string?)m["id"] == "iiex" && (string?)m["version"] == "2.0.0"
    );
    JToken section = Assert.Single(
      header["config"]!,
      c => (string?)c["modId"] == "exlibtest-recorder"
    );
    Assert.Equal(3, (int)section["values"]!["speed"]!);
    Assert.Equal(
      typeof(RecorderHeaders).Assembly.ManifestModule.ModuleVersionId.ToString(),
      (string?)header["builds"]!.First()["mvid"]
    );
  }

  [Fact]
  public void Header_lists_a_method_patched_under_a_held_id()
  {
    var held = Assert.Single(
      Header()["harmony"]!,
      m => (string?)m["method"] == $"{nameof(HeldTarget)}.Method"
    );
    Assert.Equal(HeldId, (string?)held["prefix"]![0]!["owner"]);
  }

  [Fact]
  public void Header_leaves_out_a_method_patched_under_a_foreign_id()
  {
    Assert.DoesNotContain(
      Header()["harmony"]!,
      m => (string?)m["method"] == $"{nameof(ForeignTarget)}.Method"
    );
  }

  [Fact]
  public void Start_control_carries_the_server_header_with_the_world_and_origin()
  {
    _rig.Begin("touched");

    var control = _rig
      .Channels.SentToClients.OfType<RecorderControlPacket>()
      .First(c => c.Op == RecorderOp.Start);
    var header = JObject.Parse(control.HeaderJson);

    Assert.Equal("touched", (string?)header["choice"]);
    Assert.Equal("Server", (string?)header["side"]);
    Assert.NotNull(header["world"]);
    Assert.Equal(new[] { 100, 64, 200 }, header["origin"]!.Select(v => (int)v));
  }
}
#endif
