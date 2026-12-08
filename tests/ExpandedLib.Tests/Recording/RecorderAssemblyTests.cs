#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.DevTools;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the hand-assembly gestures in the play recorder: each of the six server entry points writes one
/// action entry with its gesture, cell and result. Fails when an entry point stops telling the recorder, or the
/// result is not the refusal the player got.</summary>
public sealed class RecorderAssemblyTests : IDisposable
{
  private static readonly BlockPos Origin = new(100, 64, 200);
  private static readonly BlockPos At = new(102, 64, 201);

  private readonly TestWorld _world = new();
  private readonly PlayRecorderModSystem _system = new();
  private readonly TestChannels _channels;
  private readonly IServerPlayer _player;
  private string _id = "";

  public RecorderAssemblyTests()
  {
    _world.Api.ChatCommands.Parsers.Returns(
      new CommandArgumentParsers(_world.Api)
    );
    _system.StartServerSide(_world.Api);
    _world.Mods.Register(_system);
    _channels = _world.Channels("exlibRecorder");
    _player = _channels.Sender;
    _player.Entity.Pos.SetPos(Origin.X + 0.5, Origin.Y, Origin.Z + 0.5);
    _id = _system.Start(_player, "all");
  }

  public void Dispose()
  {
    _system.Dispose();
    _world.Dispose();
  }

  private IReadOnlyList<JObject> Assembled()
  {
    var assembler = new RecordingAssembler();
    assembler.Begin(_id);
    foreach (
      RecorderEntryPacket part in _channels.SentToClients.OfType<RecorderEntryPacket>()
    )
      assembler.Add(part);
    return
    [
      .. assembler
        .Finish()
        .Where(e => (string?)e["kind"] == "action")
        .Select(e => (JObject)e["step"]!["assemble"]!)
        .OfType<JObject>(),
    ];
  }

  [Fact]
  public void A_gesture_is_written_as_an_assemble_step_relative_to_the_origin()
  {
    RecorderAssembly.Gesture(
      _world.World,
      _player,
      "fit",
      At,
      "iiex:pulley",
      new AssemblyResult { Code = "iiex-refused" }
    );
    RecorderAssembly.Gesture(_world.World, _player, "fix", At, null, null);

    JObject[] steps = [.. Assembled()];
    Assert.Equal(
      """{"gesture":"fit","at":[2,0,1],"code":"iiex:pulley","result":"iiex-refused"}""",
      steps[0].ToString(Newtonsoft.Json.Formatting.None)
    );
    Assert.Equal(
      """{"gesture":"fix","at":[2,0,1],"result":"ok"}""",
      steps[1].ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Every_server_entry_point_writes_its_gesture_with_the_refusal_it_returned()
  {
    var results = new List<(string Gesture, string Code)>();
    void Note(string gesture, AssemblyResult? result) =>
      results.Add((gesture, result?.Code ?? "ok"));
    IWorldAccessor world = _world.World;
    var cell = new BlockPos(At.X, At.Y, At.Z, 0);

    Note(
      "fix",
      HandAssemblyServer.Fix(
        world,
        _player,
        new AssemblyFix
        {
          X = At.X,
          Y = At.Y,
          Z = At.Z,
        }
      )
    );
    Note(
      "takeoff",
      HandAssemblyServer.TakeOff(
        world,
        _player,
        new AssemblyTakeOff
        {
          X = At.X,
          Y = At.Y,
          Z = At.Z,
        }
      )
    );
    Note(
      "cap",
      HandAssemblyServer.FitCap(
        world,
        _player,
        new AssemblyCap
        {
          X = At.X,
          Y = At.Y,
          Z = At.Z,
        }
      )
    );
    Note("key", HandAssemblyServer.Key(world, _player, cell, BlockFacing.UP));
    Note(
      "fit",
      HandAssemblyServer.Fit(
        world,
        _player,
        new AssemblyFit
        {
          X = At.X,
          Y = At.Y,
          Z = At.Z,
        }
      )
    );
    Note(
      "captakeoff",
      HandAssemblyServer.Cap(world, _player, cell, new Vec3d(0.5, 0.5, 0.5))
    );

    JObject[] steps = [.. Assembled()];
    Assert.Equal(
      results.Select(r => r.Gesture),
      steps.Select(s => (string?)s["gesture"])
    );
    Assert.Equal(
      results.Select(r => r.Code),
      steps.Select(s => (string?)s["result"])
    );
    Assert.DoesNotContain("ok", results.Select(r => r.Code));
  }
}
#endif
