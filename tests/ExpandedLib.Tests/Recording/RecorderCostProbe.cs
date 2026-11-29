#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Recording;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Runs one harness recording; with <c>EXLIB_RECORDER_COST_OUT</c> set, writes the mean main-thread cost
/// of each entry kind to that file. Fails when a kind never appears in the recording.</summary>
public sealed class RecorderCostProbe : IDisposable
{
  private const string OutVariable = "EXLIB_RECORDER_COST_OUT";
  private const int Rounds = 5;

  private static readonly string[] Kinds =
  [
    "action",
    "client",
    "shown",
    "chat",
    "mark",
    "shot",
    "shot-offthread",
    "schematic",
    "header",
    "projection",
    "command",
    "world",
    "player",
    "damage",
    "inventory",
    "blocks",
    "items",
  ];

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
    _rig.System.Projections.Add(source);
    _rig.Begin();
    Item ore = _rig.World.RegisterItem("game:ore-iron");
    var costs = Kinds.ToDictionary(k => k, _ => new List<double>());

    for (int i = 0; i < Rounds; i++)
    {
      var at = new Vintagestory.API.MathTools.BlockPos(102 + i, 63, 201);
      _rig.Put(at, "iiex:anvil-iron", 41 + i);
      _rig.RaisePlaced(at);
      _rig.World.FireBlockEntityTicks(0.3f);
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
        _rig.PutFluid(
          new Vintagestory.API.MathTools.BlockPos(
            96 + cell % 21,
            64 + i,
            192 + cell / 21
          ),
          "game:water-still-7",
          900
        );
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
      _rig.Pass();
      _rig.World.FireBlockEntityTicks(0.3f);
      var started = System.Diagnostics.Stopwatch.StartNew();
      RecorderHeaders.Build(
        _rig.World.Api,
        "all",
        DateTime.UtcNow,
        RecorderRig.Origin
      );
      costs["header"].Add(started.Elapsed.TotalMilliseconds);
    }
    _rig.System.Stop(_rig.Player);
    string path = Assert.Single(_rig.Zips());

    var (doc, _) = RecordingReader.Read(path);
    foreach (JObject entry in doc.Entries)
    {
      if (
        costs.TryGetValue((string)entry["kind"]!, out List<double>? list)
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

    if (
      Environment.GetEnvironmentVariable(OutVariable) is { Length: > 0 } target
    )
    {
      Directory.CreateDirectory(Path.GetDirectoryName(target)!);
      File.WriteAllLines(
        target,
        Kinds.Select(k =>
          costs[k].Count == 0
            ? $"recorder cost {k} missing n=0"
            : string.Create(
              CultureInfo.InvariantCulture,
              $"recorder cost {k} {costs[k].Average():0.000} n={costs[k].Count}"
            )
        )
      );
    }
    foreach (string kind in Kinds)
      Assert.NotEmpty(costs[kind]);
  }
}
#endif
