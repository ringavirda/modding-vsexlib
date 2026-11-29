#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Tests;

/// <summary>A server half of the play recorder on a <see cref="TestWorld"/>, with its player at 100, 64, 200
/// and the entries it sent reassembled.</summary>
internal sealed class RecorderRig : IDisposable
{
  public static readonly BlockPos Origin = new(100, 64, 200);

  public RecorderRig()
  {
    System.StartServerSide(World.Api);
    Channels = World.Channels("exlibRecorder");
    Player = Channels.Sender;
    Player.Entity.Pos.SetPos(100.5, 64, 200.5);
    Vital("health", "currenthealth", 20);
    Vital("health", "maxhealth", 20);
    Vital("hunger", "currentsaturation", 1500);
    foreach (
      string level in new[]
      {
        "fruit",
        "vegetable",
        "protein",
        "grain",
        "dairy",
      }
    )
      Vital("hunger", level + "Level", 0);
    Vital("bodyTemp", "bodytemp", 37);
  }

  public TestWorld World { get; } = new();
  public PlayRecorderModSystem System { get; } = new();
  public TestChannels Channels { get; }
  public IServerPlayer Player { get; }
  public string Id { get; private set; } = "";

  /// <summary>Sets one float of the player entity's watched attribute tree <paramref name="tree"/>.</summary>
  public void Vital(string tree, string key, float value) =>
    Player
      .Entity.WatchedAttributes.GetOrAddTreeAttribute(tree)
      .SetFloat(key, value);

  /// <summary>The damage behaviour the server half added to the player entity, null when none is on it.</summary>
  public RecorderDamage? DamageHook =>
    Player
      .Entity.ReceivedCalls()
      .Where(call =>
        call.GetMethodInfo().Name
        == nameof(Vintagestory.API.Common.Entities.Entity.AddBehavior)
      )
      .Select(call => call.GetArguments()[0])
      .OfType<RecorderDamage>()
      .LastOrDefault();

  /// <summary>Delivers <paramref name="source"/> to the damage behaviour as the game does after the health
  /// behaviour: <c>currenthealth</c> is lowered by <paramref name="amount"/> first.</summary>
  public void Damage(DamageSource source, float amount)
  {
    float health = Player
      .Entity.WatchedAttributes.GetTreeAttribute("health")
      .GetFloat("currenthealth");
    Vital("health", "currenthealth", health - amount);
    DamageHook!.OnEntityReceiveDamage(source, ref amount);
  }

  public void Begin(string choice = "all") => Id = System.Start(Player, choice);

  public IReadOnlyList<JObject> Entries()
  {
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
    new()
    {
      Position = pos,
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.25),
    };

  public Block Put(BlockPos pos, string code, int id)
  {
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

  /// <summary>The folder the client half writes into; removed with the rig.</summary>
  public string Folder { get; } =
    Path.Combine(
      Path.GetTempPath(),
      "exlib-recorder-" + Guid.NewGuid().ToString("N")
    );

  public FakeShots Shots { get; } = new();

  private readonly List<Action<float>> _callbacks = [];

  /// <summary>Starts the client half's mod system on the world's client API, writing to <see cref="Folder"/>
  /// and taking screenshots from <see cref="Shots"/>. Delayed callbacks wait for <see cref="RunCallbacks"/>.</summary>
  public void StartClient(string savegameId = "0123456789abcdef")
  {
    ICoreClientAPI capi = World.ClientApi;
    capi.ModLoader.Returns(World.Mods);
    capi.World.SavegameIdentifier.Returns(savegameId);
    capi.Event.RegisterCallback(Arg.Any<Action<float>>(), Arg.Any<int>())
      .Returns(ci =>
      {
        _callbacks.Add(ci.Arg<Action<float>>());
        return (long)_callbacks.Count;
      });
    System.Folder = Folder;
    System.ShotSource = _ => Shots;
    System.Background = work => work();
    System.StartClientSide(capi);
  }

  /// <summary>Runs the delayed callbacks the client registered since the last run.</summary>
  public void RunCallbacks()
  {
    foreach (Action<float> callback in _callbacks.ToList())
      callback(0f);
    _callbacks.Clear();
  }

  /// <summary>Aims the client player at <paramref name="pos"/> and releases the left mouse button.</summary>
  public void ClientClick(BlockPos pos)
  {
    World.ClientApi.World.Player.CurrentBlockSelection.Returns(Sel(pos));
    World.ClientApi.Event.MouseUp += Raise.Event<MouseEventDelegate>(
      new MouseEvent(0, 0, 0, 0, EnumMouseButton.Left, 0)
    );
  }

  public void ClientLeaves() =>
    World.ClientApi.Event.LeaveWorld += Raise.Event<Action>();

  public string[] Zips() =>
    Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.zip") : [];

  public void Dispose()
  {
    System.Dispose();
    World.Dispose();
    if (Directory.Exists(Folder))
      Directory.Delete(Folder, true);
  }
}

/// <summary>A shot source that completes each request at once with one-byte pictures numbered from 1, or
/// holds them until <see cref="Release"/>.</summary>
internal sealed class FakeShots : IShotSource
{
  private readonly List<Action> held = [];

  public int Requests { get; private set; }
  public bool Disposed { get; private set; }

  /// <summary>Whether a request throws instead of completing.</summary>
  public bool Throws { get; set; }

  /// <summary>Whether requests wait for <see cref="Release"/>.</summary>
  public bool Holds { get; set; }

  /// <summary>The off-thread time each picture reports, in milliseconds.</summary>
  public double OffThreadMs { get; set; } = 2.5;

  public void Request(Action<byte[]?, string?, double> completed)
  {
    if (Throws)
      throw new InvalidOperationException("no screen to read");
    byte number = (byte)++Requests;
    void Complete() => completed([number], null, OffThreadMs);
    if (Holds)
      held.Add(Complete);
    else
      Complete();
  }

  /// <summary>Completes every held request.</summary>
  public void Release()
  {
    foreach (Action complete in held.ToList())
      complete();
    held.Clear();
  }

  public void Dispose() => Disposed = true;
}
#endif
