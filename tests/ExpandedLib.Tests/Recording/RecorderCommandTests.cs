#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Recording;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The recorder's <c>command</c> entries, taken from the game's own command dispatch, and its
/// <c>world</c> entries.</summary>
public sealed class RecorderCommandTests : IDisposable
{
  private readonly RecorderRig _rig = new();
  private readonly Harmony _harmony = new("exlibtest.recorder-commands");

  public RecorderCommandTests()
  {
    _rig.World.Mods.Register(_rig.System);
    foreach (
      Type patch in new[]
      {
        typeof(RecorderCommandPatches.Server),
        typeof(RecorderCommandPatches.Client),
      }
    )
      _harmony.CreateClassProcessor(patch).Patch();
    _rig.Player.HasPrivilege("time").Returns(true);
  }

  public void Dispose()
  {
    _harmony.UnpatchAll(_harmony.Id);
    _rig.Dispose();
  }

  private ChatCommandApi ServerCommands()
  {
    var commands = new ChatCommandApi(_rig.World.Api);
    commands
      .Create("time")
      .RequiresPrivilege("time")
      .WithArgs(commands.Parsers.OptionalAll("rest"))
      .HandleWith(_ =>
      {
        _rig.World.AdvanceHours(1);
        return TextCommandResult.Success("hour added");
      });
    commands
      .Create("exmod")
      .RequiresPrivilege("time")
      .WithArgs(commands.Parsers.OptionalAll("rest"))
      .HandleWith(_ => TextCommandResult.Success("done"));
    return commands;
  }

  private void Run(
    ChatCommandApi commands,
    string name,
    string args,
    Action<TextCommandResult>? then = null
  ) => commands.Execute(name, _rig.Player, 0, args, then);

  private void Tick(int times = 1)
  {
    for (int i = 0; i < times; i++)
      _rig.World.AdvanceBlockEntityTime(100);
  }

  private IReadOnlyList<JObject> Of(string kind) =>
    [.. _rig.Entries().Where(e => (string?)e["kind"] == kind)];

  // Fails when the server patch hands nothing to the recorder, or the tick does not read the world.
  [Fact]
  public void A_time_command_gives_a_command_entry_and_a_world_entry()
  {
    ChatCommandApi commands = ServerCommands();
    _rig.Begin();
    TextCommandResult? seen = null;

    Run(commands, "time", "add 1", result => seen = result);
    Tick();

    Assert.Equal("hour added", seen?.StatusMessage);
    JObject command = Assert.Single(Of("command"));
    Assert.Equal("/time add 1", (string?)command["text"]);
    Assert.Equal("server", (string?)command["side"]);
    Assert.Equal("Success", (string?)command["status"]);
    Assert.Equal(["hour added"], command["reply"]!.Values<string>());
    JObject world = Assert.Single(Of("world"));
    Assert.Equal(["time"], world["changed"]!.Values<string>());
    Assert.Equal(1.0, (double)world["skippedHours"]!, 1);
    Assert.Equal(1.0, (double)world["totalHours"]!, 1);
    Assert.Equal(60.0, (double)world["speed"]!);
  }

  // Fails when the reply keeps the result's message alone, without the line the game adds to a refusal.
  [Fact]
  public void A_refused_command_is_written_with_both_lines_of_its_reply()
  {
    ChatCommandApi commands = ServerCommands();
    _rig.Player.HasPrivilege("time").Returns(false);
    _rig.Begin();

    Run(commands, "time", "add 1");

    JObject command = Assert.Single(Of("command"));
    Assert.Equal("Error", (string?)command["status"]);
    Assert.Equal(2, command["reply"]!.Count());
  }

  // Fails when the recorder's own commands are written, or every exmod command is left out.
  [Fact]
  public void Only_the_recorders_own_command_is_left_out()
  {
    ChatCommandApi commands = ServerCommands();
    _rig.Begin();

    Run(commands, "exmod", "record mark here");
    Run(commands, "exmod", "verify");

    Assert.Equal(
      "/exmod verify",
      (string?)Assert.Single(Of("command"))["text"]
    );
  }

  // Fails when a time that only ran at its own speed reads as a jump, or weather is compared by reference.
  [Fact]
  public void An_unchanged_tick_gives_no_world_entry()
  {
    Weather("clearsky");
    _rig.Begin();

    for (int i = 0; i < 30; i++)
    {
      _rig.World.AdvanceHours(0.1 * 30 / 3600);
      Tick();
    }

    Assert.Empty(Of("world"));
  }

  // Fails when the weather is left out of what a tick compares.
  [Fact]
  public void A_weather_set_gives_a_world_entry()
  {
    WeatherSimulationRegion region = Weather("clearsky");
    _rig.Begin();
    Tick();

    region.NewWePattern = Pattern("heavyrain");
    Tick(2);

    JObject world = Assert.Single(Of("world"));
    Assert.Equal(["weather"], world["changed"]!.Values<string>());
    Assert.Equal("heavyrain", (string?)world["weather"]!["pattern"]);
    Assert.Null(world["skippedHours"]);
  }

  // Fails when the calendar's speed is not compared, or a new speed is not kept as the one reported.
  [Fact]
  public void A_speed_change_gives_one_world_entry()
  {
    _rig.Begin();
    Tick();

    _rig.World.Calendar.CalendarSpeedMul.Returns(2f);
    Tick(3);

    JObject world = Assert.Single(Of("world"));
    Assert.Equal(["speed"], world["changed"]!.Values<string>());
    Assert.Equal(2.0, (double)world["speedMul"]!);
  }

  private static WeatherPattern Pattern(string code)
  {
    var pattern = (WeatherPattern)
      RuntimeHelpers.GetUninitializedObject(typeof(WeatherPattern));
    pattern.config = new WeatherPatternConfig { Code = code };
    return pattern;
  }

  private WeatherSimulationRegion Weather(string code)
  {
    var system = new StillWeather();
    var region = (WeatherSimulationRegion)
      RuntimeHelpers.GetUninitializedObject(typeof(WeatherSimulationRegion));
    region.NewWePattern = Pattern(code);
    _rig.World.Api.World.BlockAccessor.RegionSize.Returns(512);
    system.weatherSimByMapRegion = new()
    {
      [
        system.MapRegionIndex2D(
          RecorderRig.Origin.X / 512,
          RecorderRig.Origin.Z / 512
        )
      ] = region,
    };
    _rig.World.Mods.Register(system);
    return region;
  }

  private sealed class StillWeather : WeatherSystemBase
  {
    public override float? OverridePrecipitation { get; set; }
  }

  // Fails when the client patch hands nothing to the recorder.
  [Fact]
  public void A_client_command_gives_a_client_command_entry()
  {
    _rig.StartClient();
    var commands = new ChatCommandApi(_rig.World.ClientApi);
    commands
      .Create("fog")
      .WithArgs(commands.Parsers.OptionalAll("rest"))
      .HandleWith(_ => TextCommandResult.Success("thick"));
    _rig.System.Start("all", false);

    commands.Execute("fog", _rig.World.ClientApi.World.Player, 0, "on");
    JObject command = Assert.Single(ClientEntries("command"));

    Assert.Equal(".fog on", (string?)command["text"]);
    Assert.Equal("client", (string?)command["side"]);
    Assert.Equal(["thick"], command["reply"]!.Values<string>());
  }

  // Fails when a client-only recording does not take the server commands sent, takes the recorder's own, or
  // keeps taking them after the stop.
  [Fact]
  public void With_no_server_half_a_sent_server_command_is_written()
  {
    var sent = new List<ClientChatLineDelegate>();
    _rig.World.ClientApi.Event.When(e =>
        e.OnSendChatMessage += Arg.Any<ClientChatLineDelegate>()
      )
      .Do(ci => sent.Add(ci.Arg<ClientChatLineDelegate>()));
    _rig.World.ClientApi.Event.When(e =>
        e.OnSendChatMessage -= Arg.Any<ClientChatLineDelegate>()
      )
      .Do(ci => sent.Remove(ci.Arg<ClientChatLineDelegate>()));
    _rig.StartClient();
    _rig.System.Start("all", false);
    ClientChatLineDelegate hook = Assert.Single(sent);

    foreach (
      string line in new[] { "/time add 1", "/exmod record mark x", "hello" }
    )
    {
      string message = line;
      EnumHandling handled = EnumHandling.PassThrough;
      hook(0, ref message, ref handled);
      Assert.Equal(line, message);
      Assert.Equal(EnumHandling.PassThrough, handled);
    }

    JObject command = Assert.Single(ClientEntries("command"));
    Assert.Equal("/time add 1", (string?)command["text"]);
    Assert.Equal("server", (string?)command["side"]);
    Assert.Null(command["reply"]);
    Assert.Empty(sent);
  }

  private IReadOnlyList<JObject> ClientEntries(string kind)
  {
    _rig.System.Stop();
    _rig.RunCallbacks();
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    return [.. doc.Entries.Where(e => (string?)e["kind"] == kind)];
  }
}
#endif
