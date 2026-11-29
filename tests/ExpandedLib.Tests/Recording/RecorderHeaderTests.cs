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
