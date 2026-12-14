#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ExpandedLib.Config;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Recording;
using ExpandedLib.DevTools;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Runs one harness recording; with <c>EXLIB_RECORDER_COST_OUT</c> set, writes the mean main-thread cost
/// of each entry kind to that file. Fails when a kind never appears in the recording.</summary>
public sealed class RecorderCostProbe : IDisposable
{
  private const string OutVariable = "EXLIB_RECORDER_COST_OUT";
  private const int Rounds = 5;
  private static readonly object OutLock = new();

  private static readonly string[] Kinds =
  [
    "action",
    "client",
    "shown",
    "shown-call",
    "chat",
    "mark",
    "shot",
    "shot-offthread",
    "schematic",
    "header",
    "header-client",
    "projection",
    "command",
    "world",
    "player",
    "damage",
    "config",
    "settings",
    "inventory",
    "blocks",
    "items",
    "tree",
    "networks",
    "motion",
    "crash",
  ];

  private sealed class TreeEntity : BlockEntity
  {
    public int Notch;

    public override void ToTreeAttributes(ITreeAttribute tree) =>
      tree.SetInt("notch", Notch);
  }

  private sealed class SpeedNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system),
      IRecordedRun
  {
    public override string NetworkType => "speedy";

    public float SpeedRadS { get; set; }

    public float TorqueNm => SpeedRadS * 2;

    public override void OnTick(
      IBlockAccessor blockAccessor,
      float dt,
      BlockNetworkModSystem manager
    ) { }

    public override void OnMerge(BlockNetwork other, IBlockAccessor world) { }

    public override void OnSplitFragment(
      BlockNetwork original,
      IBlockAccessor world
    ) { }
  }

  private sealed class Source : IPlacingProjection
  {
    public JObject? Now;

    public JObject? Drawn() => (JObject?)Now?.DeepClone();
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  [Fact]
  public void One_recording_writes_the_cost_of_every_kind()
  {
    ((IServerWorldAccessor)_rig.World.Api.World).WorldName.Returns("Probe");
    _rig.StartClient();
    _rig.World.Mods.Register(_rig.System);
    var source = new Source();
    PlacingProjections.Register(_rig.World.ClientApi, source);
    var chunk = Vintagestory.Server.ServerChunk.CreateNew(
      new Vintagestory.Common.ChunkDataPool(32, null)
    );
    _rig.BackChunk(3, 2, 6, chunk);
    var wheel = new TreeEntity();
    Block wheelBlock = _rig.Put(new BlockPos(110, 63, 205), "exlib:wheel", 60);
    wheelBlock.EntityClass = "TreeEntity";
    _rig.World.Place(new BlockPos(110, 63, 205), wheelBlock, wheel);
    _rig.World.RegisterNetwork("speedy", sys => new SpeedNetwork(sys));
    _rig.World.PlaceNode(new BlockPos(111, 63, 205), "speedy", "ew", 61);
    var run = (SpeedNetwork)_rig.World.NetworkAt(new BlockPos(111, 63, 205))!;
    run.SpeedRadS = 1f;
    _rig.Begin();
    Item ore = _rig.World.RegisterItem("game:ore-iron");
    var costs = Kinds.ToDictionary(k => k, _ => new List<double>());

    var hotKeys = new Vintagestory.API.Datastructures.OrderedDictionary<
      string,
      HotKey
    >();
    for (int k = 0; k < 120; k++)
      hotKeys.Add(
        $"key{k}",
        new HotKey
        {
          Code = $"key{k}",
          CurrentMapping = new KeyCombination
          {
            KeyCode = (int)GlKeys.A + k % 26,
          },
        }
      );
    _rig.World.ClientApi.Input.HotKeys.Returns(hotKeys);
    var hud = new HudElementBlockAndEntityInfo(_rig.World.ClientApi);
    var gui = NSubstitute.Substitute.For<Vintagestory.API.Client.IGuiAPI>();
    gui.LoadedGuis.Returns([hud]);
    _rig.World.ClientApi.Gui.Returns(gui);
    for (int i = 0; i < Rounds; i++)
    {
      var at = new Vintagestory.API.MathTools.BlockPos(102 + i, 63, 201);
      _rig.Put(at, "iiex:anvil-iron", 41 + i);
      _rig.RaisePlaced(at);
      _rig.World.FireBlockEntityTicks(0.3f);
      hud.Aim(
        i % 2 == 0 ? at : new Vintagestory.API.MathTools.BlockPos(0, 0, 0)
      );
      _rig.ClientClick(at);
      _rig.RunCallbacks();
      _rig.World.ClientApi.Event.ChatMessage +=
        NSubstitute.Raise.Event<Vintagestory.API.Client.ChatLineDelegate>(
          0,
          "line " + i,
          EnumChatType.Notification,
          ""
        );
      _rig.System.Mark(_rig.Player, "probe " + i);
      source.Now = new JObject
      {
        ["projection"] = "cap",
        ["code"] = "iiex:anvil-iron",
        ["state"] = "round " + i,
      };
      _rig.World.StepClientFrames(0.3f, 1);
      _rig.System.ServerCommand(_rig.Player, "time", "add 1")
        ?.Invoke(TextCommandResult.Success("hour added"));
      _rig.World.AdvanceHours(1);
      var changes = new ExConfigRegister<EditableConfig>(
        "probe.json",
        "probecfg"
      );
      changes.Set("Count", (20 + i).ToString(CultureInfo.InvariantCulture));
      changes.ImportJson($"{{\"Count\":{30 + i}}}");
      _rig.SettingChanges(
        _rig.World.ClientApi.Settings.Int,
        "viewDistance",
        100 + i
      );
      _rig.Damage(
        new DamageSource
        {
          Source = EnumDamageSource.Fall,
          Type = EnumDamageType.Gravity,
        },
        1
      );
      var hotbar = _rig.Player.InventoryManager.GetHotbarInventory();
      hotbar[i].Itemstack = new ItemStack(ore, 1 + i);
      hotbar[i].MarkDirty();
      for (int cell = 0; cell < 64; cell++)
        chunk.Data.SetFluid((i * 32 + cell / 21) * 32 + cell % 21, 900);
      _rig.PutFluid(new BlockPos(96, 64, 192), "game:water-still-7", 900);
      wheel.Notch = i + 1;
      run.SpeedRadS *= 1.1f;
      _rig.Dirty(RecorderRig.Origin);
      var water = _rig.ItemEntity(
        101.5,
        65,
        200.5,
        "game:ore-iron",
        1,
        500 + i
      );
      _rig.RaiseSpawned(water);
      _rig.RaiseDespawned(water, EnumDespawnReason.PickedUp);
      _rig.Pass(10);
      _rig.World.FireBlockEntityTicks(0.3f);
      var started = System.Diagnostics.Stopwatch.StartNew();
      RecorderHeaders.Build(
        _rig.World.Api,
        "all",
        DateTime.UtcNow,
        RecorderRig.Origin
      );
      costs["header"].Add(started.Elapsed.TotalMilliseconds);
      started.Restart();
      RecorderHeaders.Build(
        _rig.World.ClientApi,
        "all",
        DateTime.UtcNow,
        RecorderRig.Origin
      );
      costs["header-client"].Add(started.Elapsed.TotalMilliseconds);
    }
    var door = RecorderMotionTests.StandDoor(_rig, new BlockPos(105, 63, 201));
    for (int i = 0; i < 3; i++)
    {
      _rig.ClientClick(new BlockPos(105, 63, 201), EnumMouseButton.Right);
      _rig.RunCallbacks();
      RecorderMotionTests.Run(_rig, door, 25);
    }
    _rig.World.Log.Expect(EnumLogType.Fatal, "probe crash");
    try
    {
      throw new InvalidOperationException("probe crash");
    }
    catch (InvalidOperationException e)
    {
      _rig.World.Api.Logger.LogException(EnumLogType.Fatal, e);
    }
    string path = Assert.Single(_rig.Zips());

    var (doc, _) = RecordingReader.Read(path);
    foreach (JObject entry in doc.Entries)
    {
      string kind = (string)entry["kind"]!;
      if (kind == "shown" && (string?)entry["from"] == "call")
        kind = "shown-call";
      if (
        costs.TryGetValue(kind, out List<double>? list)
        && entry["costMs"] != null
      )
        list.Add((double)entry["costMs"]!);
      if ((string)entry["kind"]! == "shot")
      {
        Assert.NotNull(entry["offThreadMs"]);
        costs["shot-offthread"].Add((double)entry["offThreadMs"]!);
      }
    }

    foreach (JObject entry in _rig.Entries())
      if ((string?)entry["kind"] == "schematic")
        costs["schematic"].Add((double)entry["costMs"]!);

    Publish(
      "recorder cost ",
      Kinds.Select(k =>
        costs[k].Count == 0
          ? $"recorder cost {k} missing n=0"
          : string.Create(
            CultureInfo.InvariantCulture,
            $"recorder cost {k} {costs[k].Average():0.000} n={costs[k].Count}"
          )
      )
    );
    foreach (string kind in Kinds)
      Assert.NotEmpty(costs[kind]);
  }

  // Keeps the lines of the other probes in the file named by the output variable.
  private static void Publish(string prefix, IEnumerable<string> lines)
  {
    if (
      Environment.GetEnvironmentVariable(OutVariable)
      is not { Length: > 0 } target
    )
      return;
    lock (OutLock)
    {
      Directory.CreateDirectory(Path.GetDirectoryName(target)!);
      string[] kept = File.Exists(target)
        ? File.ReadAllLines(target)
          .Where(l => !l.StartsWith(prefix, StringComparison.Ordinal))
          .ToArray()
        : [];
      File.WriteAllLines(
        target,
        kept.Concat(lines).OrderBy(l => l, StringComparer.Ordinal)
      );
    }
  }

  private static (long ZipBytes, int Shots, long MotionBytes) Record(
    bool bursts
  )
  {
    using var rig = new RecorderRig();
    ((IServerWorldAccessor)rig.World.Api.World).WorldName.Returns("Size");
    rig.Shots.PictureBytes = 84_000;
    var at = new BlockPos(105, 63, 201);
    var door = RecorderMotionTests.StandDoor(rig, at);
    rig.StartClient();
    rig.System.Start("all", false);
    rig.System.ClientHalf!.Bursts = bursts;
    for (int i = 0; i < 25; i++)
    {
      rig.ClientClick(at, EnumMouseButton.Right);
      rig.RunCallbacks();
      RecorderMotionTests.Run(rig, door, 25);
    }
    rig.System.Stop();
    string path = Assert.Single(rig.Zips());
    var (doc, _) = RecordingReader.Read(path);
    return (
      new FileInfo(path).Length,
      doc.Entries.Count(e => (string?)e["kind"] == "shot"),
      doc.Entries.Where(e => (string?)e["kind"] == "motion")
        .Sum(e => (long)e.ToString(Newtonsoft.Json.Formatting.None).Length)
    );
  }

  [Fact]
  public void Bursts_add_pictures_and_motion_entries_to_a_recording()
  {
    var with = Record(true);
    var without = Record(false);

    Publish(
      "recorder size ",
      [
        string.Create(
          CultureInfo.InvariantCulture,
          $"recorder size bursts {with.ZipBytes / 1024} none {without.ZipBytes / 1024} shots {with.Shots}/{without.Shots} motion-json {with.MotionBytes / 1024}"
        ),
      ]
    );
    Assert.True(with.ZipBytes > without.ZipBytes);
    Assert.Equal(25 * 4, with.Shots);
    Assert.Equal(25, without.Shots);
    Assert.Equal(0, without.MotionBytes);
  }
}
#endif
