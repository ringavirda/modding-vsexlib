using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Tests;

/// <summary>A server half of the play recorder on a <see cref="TestWorld"/>, with its player at 100, 64, 200
/// and the entries it sent reassembled.</summary>
internal sealed class RecorderRig : IDisposable {
  public static readonly BlockPos Origin = new(100, 64, 200);

  public RecorderRig() {
    System.StartServerSide(World.Api);
    Channels = World.Channels("exlibRecorder");
    Player = Channels.Sender;
    Player.Entity.Pos.SetPos(100.5, 64, 200.5);
  }

  public TestWorld World { get; } = new();
  public PlayRecorderModSystem System { get; } = new();
  public TestChannels Channels { get; }
  public IServerPlayer Player { get; }
  public string Id { get; private set; } = "";

  public void Begin(string choice = "all") => Id = System.Start(Player, choice);

  public IReadOnlyList<JObject> Entries() {
    var assembler = new RecordingAssembler();
    assembler.Begin(Id);
    foreach (
      RecorderEntryPacket part in Channels.SentToClients.OfType<RecorderEntryPacket>()
    )
      assembler.Add(part);
    return assembler.Finish();
  }

  public JObject Last(string kind) =>
    Entries().Last(e => (string?)e["kind"] == kind);

  public static BlockSelection Sel(BlockPos pos) =>
    new() {
      Position = pos,
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.25),
    };

  public Block Put(BlockPos pos, string code, int id) {
    Block block = TestBlocks.Configure(new Block(), code, id);
    World.Place(pos, block);
    return block;
  }

  public void RaisePlaced(BlockPos pos) =>
    World.Api.Event.DidPlaceBlock += Raise.Event<BlockPlacedDelegate>(
      Player,
      0,
      Sel(pos),
      null
    );

  public void Dispose() {
    System.Dispose();
    World.Dispose();
  }
}
