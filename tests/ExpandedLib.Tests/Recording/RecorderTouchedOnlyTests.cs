#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the schematic the server half sends last: <c>touched</c> keeps only the positions an action
/// named and no entities, <c>all</c> keeps the whole box, and a touched position outside the box is kept. Fails
/// when the touched filter is skipped at stop.</summary>
public sealed class RecorderTouchedOnlyTests : System.IDisposable
{
  private static readonly BlockPos[] Cells =
  [
    new(101, 64, 200),
    new(102, 64, 200),
    new(103, 64, 200),
    new(104, 64, 200),
    new(105, 64, 200),
  ];
  private static readonly BlockPos Far = new(150, 64, 200);

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private void Fill()
  {
    for (int i = 0; i < Cells.Length; i++)
      _rig.Put(Cells[i], $"game:rock-{i}", 700 + i);
    _rig.Put(Far, "game:rock-far", 760);
    Entity entity = Substitute.For<Entity>();
    _rig.World.World.GetEntitiesInsideCuboid(
        Arg.Any<BlockPos>(),
        Arg.Any<BlockPos>(),
        Arg.Any<ActionConsumable<Entity>>()
      )
      .Returns(call => call.ArgAt<BlockPos>(0).X <= 105 ? [entity] : []);
  }

  private JObject StopAndRead()
  {
    _rig.System.Stop(_rig.Player);
    JObject entry = _rig.Entries().Last();
    Assert.Null((string?)entry["schematicError"]);
    return entry;
  }

  private static int Blocks(JObject schematic) =>
    ((JArray)schematic["Indices"]!).Count;

  [Fact]
  public void Touched_keeps_only_the_touched_positions_and_no_entities()
  {
    Fill();
    _rig.Begin("touched");
    _rig.RaisePlaced(Cells[1]);
    _rig.RaisePlaced(Cells[3]);

    JObject entry = StopAndRead();

    Assert.Equal("schematic", (string?)entry["kind"]);
    var schematic = (JObject)entry["schematic"]!;
    Assert.Equal(2, Blocks(schematic));
    Assert.Empty((JArray)schematic["Entities"]!);
  }

  [Fact]
  public void All_keeps_the_whole_box_and_its_entities()
  {
    Fill();
    _rig.Begin("all");
    _rig.RaisePlaced(Cells[1]);

    var schematic = (JObject)StopAndRead()["schematic"]!;

    Assert.Equal(Cells.Length, Blocks(schematic));
    Assert.NotEmpty((JArray)schematic["Entities"]!);
  }

  [Fact]
  public void A_touched_position_outside_the_box_is_kept()
  {
    Fill();
    _rig.Begin("touched");
    _rig.RaisePlaced(Cells[0]);
    _rig.RaisePlaced(Far);

    var schematic = (JObject)StopAndRead()["schematic"]!;

    Assert.Equal(2, Blocks(schematic));
    Assert.Contains(
      "game:rock-far",
      ((JObject)schematic["BlockCodes"]!).Values().Select(v => (string?)v)
    );
  }

  // Fails when the cell is read after the break instead of at its start: the schematic then holds air.
  [Fact]
  public void A_broken_cell_is_in_the_schematic_as_it_stood_before_the_break()
  {
    Fill();
    _rig.Begin("touched");
    Block rock = _rig.World.GetBlock(Far);

    _rig.RaiseBreaking(Far);
    _rig.World.Place(Far, TestBlocks.Configure(new Block(), "game:air", 0));
    _rig.RaiseBroken(rock.BlockId, Far);

    var schematic = (JObject)StopAndRead()["schematic"]!;
    Assert.Contains(
      "game:rock-far",
      ((JObject)schematic["BlockCodes"]!).Values().Select(v => (string?)v)
    );
  }

  [Fact]
  public void The_schematic_is_the_last_entry_sent_before_the_stop_control()
  {
    Fill();
    _rig.Begin("all");

    _rig.System.Stop(_rig.Player);

    Assert.Equal("schematic", (string?)_rig.Entries().Last()["kind"]);
    Assert.IsType<ExpandedLib.DevTools.RecorderControlPacket>(
      _rig.Channels.SentToClients.Last()
    );
  }
}
#endif
