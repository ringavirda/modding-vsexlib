#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using System.Text.Json;
using ExpandedLib.Networks;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>What <c>SetupSceneDump</c> writes for a built scene (setups.md, Scene dumps).</summary>
[Collection("Setups")]
public class SetupSceneDumpTests : IDisposable
{
  public void Dispose() => SetupPlacers.Clear();

  private static string ModPath(string id) =>
    id == "setupgate"
      ? Path.Combine(
        RepoPaths.Root,
        "tests",
        "ExpandedLib.Tests",
        "Setups",
        "Fixtures",
        "SetupGate"
      )
      : Path.Combine(
        RepoPaths.Root,
        "samples",
        id == "rivetedpipes" ? "RivetedPipes" : "TwinTubBlower"
      );

  private static SetupScene Build(string? variant)
  {
    SetupFile file = SetupFile.Load(
      Path.Combine(
        RepoPaths.Root,
        "tests",
        "ExpandedLib.Tests",
        "Setups",
        "Files",
        "scene-dump.json"
      )
    );
    if (variant != null)
      file = file.ForVariant(variant);
    return SetupScene.Build(
      file,
      [.. file.Mods.Select(ModPath)],
      null,
      w =>
      {
        w.RegisterClass("SetupGateBlock", typeof(SetupGateBlock));
        w.RegisterClass("SetupSealedGateBlock", typeof(SetupSealedGateBlock));
      }
    );
  }

  private static JsonDocument Dump(SetupScene scene, string? variant = null) =>
    JsonDocument.Parse(SetupSceneDump.Of(scene, "scene-dump", variant));

  private static int[] At(JsonElement cell) =>
    [.. cell.GetProperty("at").EnumerateArray().Select(n => n.GetInt32())];

  private static JsonElement CellAt(JsonDocument dump, int x, int y, int z) =>
    dump
      .RootElement.GetProperty("cells")
      .EnumerateArray()
      .Single(c => At(c).SequenceEqual([x, y, z]));

  // Fails when the enumeration drops the fillers: the blowers' footprints stand as fillers, so
  // the listed cells fall short of the solid cells in the world.
  [Fact]
  public void Every_non_air_cell_is_listed_in_y_z_x_order()
  {
    using SetupScene scene = Build(null);
    using JsonDocument dump = Dump(scene);

    int[][] listed =
    [
      .. dump.RootElement.GetProperty("cells").EnumerateArray().Select(At),
    ];

    int[][] solid =
    [
      .. from y in Enumerable.Range(-6, 13)
      from z in Enumerable.Range(-6, 13)
      from x in Enumerable.Range(-6, 13)
      where scene.World.GetBlock(new BlockPos(x, y, z)).Id != 0
      select new[] { x, y, z },
    ];
    Assert.True(solid.Length > 12);
    Assert.Equal(solid, listed);
  }

  // Fails when a filler's principal is left out of the file.
  [Fact]
  public void Each_filler_names_its_blowers_principal()
  {
    using SetupScene scene = Build(null);
    using JsonDocument dump = Dump(scene);
    BlockPos first = scene.PositionOf("first");
    BlockPos second = scene.PositionOf("second");

    JsonElement[] fillers =
    [
      .. dump
        .RootElement.GetProperty("cells")
        .EnumerateArray()
        .Where(c => c.GetProperty("role").GetString() is "filler" or "port"),
    ];

    Assert.Equal(10, fillers.Length);
    Assert.All(
      fillers,
      c =>
      {
        Assert.False(c.TryGetProperty("id", out _));
        int[] principal =
        [
          .. c.GetProperty("principal")
            .EnumerateArray()
            .Select(n => n.GetInt32()),
        ];
        bool ofFirst = At(c)[0] == first.X;
        BlockPos owner = ofFirst ? first : second;
        Assert.Equal([owner.X, owner.Y, owner.Z], principal);
      }
    );
    Assert.Equal(
      "core",
      CellAt(dump, first.X, first.Y, first.Z).GetProperty("role").GetString()
    );
  }

  // Fails when keys follow BlockNetworkModSystem.AllNetworks order: the pipes are placed east
  // first, so that order calls the east pipe's network A.
  [Fact]
  public void Network_keys_follow_cell_order_not_creation_order()
  {
    using SetupScene scene = Build(null);
    using JsonDocument dump = Dump(scene);

    Assert.Equal("A", CellAt(dump, 2, 0, 0).GetProperty("network").GetString());
    Assert.Equal("B", CellAt(dump, 5, 0, 0).GetProperty("network").GetString());
    JsonElement[] networks =
    [
      .. dump.RootElement.GetProperty("networks").EnumerateArray(),
    ];
    Assert.Equal(
      ["A", "B"],
      networks.Take(2).Select(n => n.GetProperty("key").GetString())
    );
    Assert.Equal(
      ["low-west"],
      networks[0].GetProperty("ids").EnumerateArray().Select(i => i.GetString())
    );
    Assert.Equal(
      ["low-east"],
      networks[1].GetProperty("ids").EnumerateArray().Select(i => i.GetString())
    );
  }

  // Fails when the line keys are not written: the blowers back to back share one line, and the
  // cut variant's moved blower leaves each alone on none.
  [Fact]
  public void The_mechanical_line_gets_a_key_and_the_cut_variant_has_none()
  {
    using SetupScene whole = Build(null);
    using SetupScene cut = Build("cut");
    using JsonDocument wholeDump = Dump(whole);
    using JsonDocument cutDump = Dump(cut, "cut");

    JsonElement line = Assert.Single(
      wholeDump.RootElement.GetProperty("lines").EnumerateArray()
    );

    Assert.Equal("M1", line.GetProperty("key").GetString());
    Assert.Equal(2, line.GetProperty("members").GetInt32());
    Assert.Equal(
      ["first", "second"],
      line.GetProperty("ids")
        .EnumerateArray()
        .Select(i => i.GetString())
        .Order()
    );
    Assert.Empty(cutDump.RootElement.GetProperty("lines").EnumerateArray());
    Assert.Equal("cut", cutDump.RootElement.GetProperty("variant").GetString());
  }

  private static JsonElement PortOf(JsonElement cell) =>
    cell.GetProperty("port");

  private static string? Joins(JsonElement port) =>
    port.GetProperty("joins").GetString();

  private static string?[] Ids(JsonDocument dump, string key) =>
    [
      .. dump
        .RootElement.GetProperty("networks")
        .EnumerateArray()
        .Single(n => n.GetProperty("key").GetString() == key)
        .GetProperty("ids")
        .EnumerateArray()
        .Select(i => i.GetString()),
    ];

  private static void MakePort(
    SetupScene scene,
    BlockPos at,
    string face,
    string type
  )
  {
    scene.World.PlaceFiller(at, principal: scene.PositionOf("first"));
    var filler = (BlockEntityStructureFiller)scene.World.GetBlockEntity(at)!;
    filler.PortFace = face;
    filler.PortNetworkType = type;
  }

  // Fails when joins is read from the port's own cell: the filler stands on no network, so the
  // lone pipe's key is never found.
  [Fact]
  public void A_pipe_port_facing_a_pipe_that_points_at_it_joins_that_network()
  {
    using SetupScene scene = Build(null);
    MakePort(scene, new BlockPos(3, 0, 0), "w", "pipe");
    using JsonDocument dump = Dump(scene);

    JsonElement port = PortOf(CellAt(dump, 3, 0, 0));

    Assert.Equal("w", port.GetProperty("face").GetString());
    Assert.Equal("pipe", port.GetProperty("type").GetString());
    Assert.Equal(
      CellAt(dump, 2, 0, 0).GetProperty("network").GetString(),
      Joins(port)
    );
  }

  // Fails when the opposite-face connector check is dropped: the pipe's key is then named
  // although its connectors point east and west, not at the port.
  [Fact]
  public void A_pipe_port_facing_a_pipe_laid_across_it_joins_nothing()
  {
    using SetupScene scene = Build(null);
    MakePort(scene, new BlockPos(5, 0, 1), "n", "pipe");
    using JsonDocument dump = Dump(scene);

    Assert.Equal("B", CellAt(dump, 5, 0, 0).GetProperty("network").GetString());
    Assert.Null(Joins(PortOf(CellAt(dump, 5, 0, 1))));
  }

  // Fails when a typed port is walked for open faces: the port that joins nothing then lists its
  // face under open as well as under joins.
  [Fact]
  public void An_unjoined_port_is_not_also_listed_open()
  {
    using SetupScene scene = Build(null);
    MakePort(scene, new BlockPos(5, 0, 1), "n", "pipe");
    using JsonDocument dump = Dump(scene);

    Assert.False(CellAt(dump, 5, 0, 1).TryGetProperty("open", out _));
  }

  // Fails when PortFacing is read reversed: each port then faces its own blower's side and
  // finds no line there.
  [Fact]
  public void The_paired_blowers_mechanical_ports_join_the_line()
  {
    using SetupScene scene = Build(null);
    using JsonDocument dump = Dump(scene);

    JsonElement[] ports =
    [
      .. dump
        .RootElement.GetProperty("cells")
        .EnumerateArray()
        .Where(c => c.TryGetProperty("port", out _)),
    ];

    Assert.Equal(2, ports.Length);
    Assert.Equal(
      ["e", "w"],
      ports.Select(c => PortOf(c).GetProperty("face").GetString())
    );
    Assert.All(
      ports,
      c =>
      {
        Assert.Equal("mechanical", PortOf(c).GetProperty("type").GetString());
        Assert.Equal("M1", Joins(PortOf(c)));
      }
    );
  }

  // Fails when every connector face is counted open: the main case's joined run end would list
  // its face toward the blower too.
  [Fact]
  public void A_run_cut_short_lists_the_face_toward_the_gap()
  {
    using SetupScene whole = Build(null);
    using SetupScene cut = Build("cut");
    using JsonDocument wholeDump = Dump(whole);
    using JsonDocument cutDump = Dump(cut, "cut");

    JsonElement end = CellAt(cutDump, 1, 1, -4);

    Assert.Equal(
      ["s"],
      end.GetProperty("open").EnumerateArray().Select(f => f.GetString())
    );
    Assert.False(CellAt(wholeDump, 1, 1, -4).TryGetProperty("open", out _));
  }

  // Fails when the open-face pass walks network cells only: the gate stands on no network, so
  // its connector face is never listed.
  [Fact]
  public void A_connector_block_standing_alone_lists_its_face_open()
  {
    using SetupScene scene = Build(null);
    using JsonDocument dump = Dump(scene);

    JsonElement cell = CellAt(dump, 4, 1, -6);

    Assert.False(cell.TryGetProperty("network", out _));
    Assert.Equal(
      ["w"],
      cell.GetProperty("open").EnumerateArray().Select(f => f.GetString())
    );
  }

  // Fails when a node's IsValidNonNetworkConnection is not asked: the sealed gate's west face is
  // then listed open although the game counts it connected.
  [Fact]
  public void A_node_that_seals_against_its_neighbour_lists_no_open_face()
  {
    using SetupScene scene = Build(null);
    BlockPos at = new(12, 0, 0);
    scene.World.Accessor.SetBlock(
      scene
        .World.World.GetBlock(new AssetLocation("setupgate:gatesealed"))
        .BlockId,
      at
    );
    using JsonDocument dump = Dump(scene);

    JsonElement cell = CellAt(dump, 12, 0, 0);

    Assert.False(cell.TryGetProperty("open", out _));
  }

  // Fails when the cell's memberships are not read: the cell stands on one network, so the
  // other membership's type is never known and its north face is never listed.
  [Fact]
  public void A_second_membership_of_another_type_lists_its_face_open()
  {
    using SetupScene scene = Build(null);
    scene.World.RegisterBlockEntityBehaviorFactory(
      "test.MoltenMember",
      be => new TestMember(be, "molten", BlockFacing.WEST)
    );
    scene.World.RegisterBlockEntityBehaviorFactory(
      "test.PipeMember",
      be => new TestMember(be, "pipe", BlockFacing.NORTH)
    );
    scene.World.PlaceFiller(
      new BlockPos(8, 0, 0),
      [
        new FillerBehavior("test.MoltenMember", null, null),
        new FillerBehavior("test.PipeMember", null, null),
      ],
      scene.PositionOf("first")
    );
    using JsonDocument dump = Dump(scene);

    JsonElement cell = CellAt(dump, 8, 0, 0);

    Assert.Equal(
      ["n", "w"],
      cell.GetProperty("open").EnumerateArray().Select(f => f.GetString())
    );
  }

  // Fails when the ports' share of ids is dropped: the blower's filler stands on no network, so
  // only the pipe's own id is listed.
  [Fact]
  public void A_joined_port_adds_its_principal_to_the_networks_ids()
  {
    using SetupScene scene = Build(null);
    MakePort(scene, new BlockPos(3, 0, 0), "w", "pipe");
    using JsonDocument dump = Dump(scene);

    Assert.Equal(["low-west", "first"], Ids(dump, "A"));
  }

  // Fails when the fluid layer is left out of the enumeration, its role is not "fluid", or the
  // fluid entry sorts before the solid one at the same cell.
  [Fact]
  public void A_fluid_under_a_solid_cell_is_listed_after_it_with_the_fluid_role()
  {
    using SetupScene scene = Build(null);
    Block water = TestBlocks.Configure(
      new BlockForFluidsLayer(),
      "test:water",
      71
    );
    water.MatterState = EnumMatterState.Liquid;
    Block stone = TestBlocks.Configure(new Block(), "test:stone", 73);
    scene.World.Register(water).Register(stone);
    scene
      .World.Place(new BlockPos(9, 0, 0), water)
      .Place(new BlockPos(9, 0, 0), stone);
    using JsonDocument dump = Dump(scene);

    JsonElement[] entries =
    [
      .. dump
        .RootElement.GetProperty("cells")
        .EnumerateArray()
        .Where(c => At(c).SequenceEqual([9, 0, 0])),
    ];

    Assert.Equal(
      ["block", "fluid"],
      entries.Select(c => c.GetProperty("role").GetString())
    );
    Assert.Equal("test:stone", entries[0].GetProperty("code").GetString());
    Assert.Equal("test:water", entries[1].GetProperty("code").GetString());
    Assert.False(entries[1].TryGetProperty("id", out _));
  }

  // Fails when the smallest placement is not preferred (the order by cell count) or ties do
  // not break by ordinal id.
  [Fact]
  public void A_cell_held_by_two_placements_takes_the_smallest_then_the_first_id()
  {
    using SetupScene scene = Build(null);
    var placed = (Dictionary<string, SetupPlacement>)scene.Placements;
    BlockPos shared = new(5, 0, 0);
    placed["0-wide"] = new SetupPlacement(
      shared,
      [shared, new BlockPos(6, 0, 0)]
    );
    placed["b-tie"] = new SetupPlacement(shared, [shared]);
    placed["a-tie"] = new SetupPlacement(shared, [shared]);
    using JsonDocument dump = Dump(scene);

    Assert.Equal("a-tie", CellAt(dump, 5, 0, 0).GetProperty("id").GetString());
  }

  // Fails when a mechanical port with no face takes its line from the facing lookup instead of
  // the cell's own line, or is written with a face.
  [Fact]
  public void A_mechanical_port_with_no_face_joins_its_own_line()
  {
    using SetupScene scene = Build(null);
    scene.World.RegisterBlockEntityBehaviorFactory(
      "test.PlainMechanical",
      be => new PlainMechanical(be)
    );
    BlockPos at = new(8, 0, 0);
    scene.World.PlaceFiller(
      at,
      [new FillerBehavior("test.PlainMechanical", null, null)],
      scene.PositionOf("first")
    );
    using JsonDocument dump = Dump(scene);

    JsonElement cell = CellAt(dump, 8, 0, 0);
    JsonElement port = PortOf(cell);

    Assert.Equal("port", cell.GetProperty("role").GetString());
    Assert.Equal(JsonValueKind.Null, port.GetProperty("face").ValueKind);
    Assert.Equal("mechanical", port.GetProperty("type").GetString());
    Assert.Equal(cell.GetProperty("line").GetString(), Joins(port));
    Assert.NotNull(Joins(port));
  }

  // Fails when a cell's keys are written in another order (code before at).
  [Theory]
  [InlineData(null)]
  [InlineData("cut")]
  public void The_dump_equals_its_golden(string? variant)
  {
    using SetupScene scene = Build(variant);
    string name = variant == null ? "scene-dump" : "scene-dump@" + variant;
    string golden = File.ReadAllText(
      Path.Combine(
        RepoPaths.Root,
        "tests",
        "ExpandedLib.Tests",
        "Setups",
        "Expected",
        name + ".scene.json"
      )
    );

    Assert.Equal(
      MaskGame(golden),
      MaskGame(SetupSceneDump.Of(scene, "scene-dump", variant))
    );
  }

  // Fails when the dump writes the stand-in's own code for a cell completed from a wildcard legend,
  // a code no loaded asset has.
  [Fact]
  public void A_cell_completed_from_a_wildcard_legend_is_dumped_under_a_loaded_block_code()
  {
    SetupFile file = SetupFile.Load(
      Path.Combine(
        RepoPaths.Root,
        "tests",
        "ExpandedLib.Tests",
        "Setups",
        "Files",
        "smoke-stack.json"
      )
    );
    using SetupScene scene = SetupScene.Build(
      file,
      [Path.Combine(RepoPaths.Root, "samples", "SmokeStack")],
      w =>
      {
        w.Register(
          TestBlocks.Configure(new Block(), "game:brickcourse-plain", 5003)
        );
        w.Register(
          TestBlocks.Configure(new Block(), "game:claybricks-good-fire", 5004)
        );
        w.Register(
          TestBlocks.Configure(
            new Block(),
            "game:refractorybricks-good-tier2",
            5002
          )
        );
        w.Register(
          TestBlocks.Configure(
            new Block(),
            "game:refractorybricks-good-tier1",
            5001
          )
        );
      }
    );
    using JsonDocument dump = Dump(scene);

    BlockPos wildcard = scene
      .Raised.Where(r => r.Value.Wanted == "game:refractorybricks-good-tier*")
      .Select(r => r.Key)
      .First();
    string code = CellAt(dump, wildcard.X, wildcard.Y, wildcard.Z)
      .GetProperty("code")
      .GetString()!;

    Assert.Equal("game:refractorybricks-good-tier1", code);

    BlockPos alternation = scene
      .Raised.Where(r => r.Value.Wanted.Contains("@(claybricks"))
      .Select(r => r.Key)
      .First();
    Assert.Equal(
      "game:claybricks-good-fire",
      CellAt(dump, alternation.X, alternation.Y, alternation.Z)
        .GetProperty("code")
        .GetString()
    );
  }

  // Fails when the dump leaves out the shape an entity draws, or writes it for a cell whose entity
  // draws none.
  [Fact]
  public void An_entity_that_draws_a_shape_is_written_with_it()
  {
    SetupScene scene = SetupScene.Build(
      SetupFile.Load(
        Path.Combine(
          RepoPaths.Root,
          "tests",
          "ExpandedLib.Tests",
          "Setups",
          "Files",
          "drawn-shape.json"
        )
      ),
      [
        Path.Combine(
          RepoPaths.Root,
          "tests",
          "ExpandedLib.Tests",
          "Setups",
          "Fixtures",
          "SetupBox"
        ),
      ],
      null,
      w =>
        w.RegisterClass("SetupBox", typeof(BlockEntity))
          .RegisterBlockEntityFactory("SetupBox", () => new SetupBox())
    );
    using JsonDocument dump = JsonDocument.Parse(
      SetupSceneDump.Of(scene, "drawn-shape", null)
    );

    Assert.Equal(
      "setupbox:box-5",
      CellAt(dump, 1, 0, 0).GetProperty("shape").GetString()
    );
    Assert.False(CellAt(dump, 0, 0, 0).TryGetProperty("shape", out _));
  }

  private sealed class TestMember : BEBehaviorNetworkMember
  {
    public TestMember(BlockEntity be, string type, BlockFacing face)
      : base(be)
    {
      NetworkType = type;
      Connectors = [face];
    }
  }

  private sealed class PlainMechanical(BlockEntity be) : BEBehaviorMPBase(be)
  {
    public override void SetOrientations()
    {
      OutFacingForNetworkDiscovery = BlockFacing.EAST;
      AxisSign = [-1, 0, 0];
    }

    public override float GetResistance() => 0f;
  }

  private static string MaskGame(string text) =>
    Regex.Replace(text, "\"game\": \"[^\"]*\"", "\"game\": \"*\"");
}
#endif
