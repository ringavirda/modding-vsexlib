using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Casting;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Casting;

/// <summary>The sand station block entity on a hand-built block: ram, impress, press, pour, set and shake out.
/// Shares the process-wide <see cref="CastingStationRegistry.Shared"/>.</summary>
[Collection("WorldState")]
public class SandStationTests : IDisposable {
  public void Dispose() => CastingStationRegistry.ResetForWorld();

  private sealed class TwoCupStation : BlockEntitySandStation {
    protected internal override IReadOnlyList<Cuboidf> ExtraCupBoxes =>
      [new Cuboidf(4f / 16f, 0, 0, 12f / 16f, 1, 6f / 16f)];
  }

  private sealed class TurnedHost : Block, IFillerHost {
    public JsonObject? FillerOffsets => null;

    public int StructureAngle =>
      ExOrientation.AngleFromSide(Variant["side"]) + 180;
  }

  private sealed class RecordingStation : BlockEntitySandStation {
    public bool Intake = true;
    public bool Scrap;
    public int Moved;
    public int Pulled;
    public int Pulls;
    public List<(int Face, int Units)> Fed = [];
    public int Shaken;
    public int Ticks;

    protected internal override bool IntakeAllowed() =>
      Intake && base.IntakeAllowed();

    protected internal override bool PourIsScrap => Scrap;

    protected internal override void OnMetalMoved(
      int units,
      string metal,
      float temperatureC
    ) => Moved += units;

    protected internal override void OnPulled(int accepted) {
      Pulled += accepted;
      Pulls++;
    }

    protected internal override void OnFaceFed(int face, int units) =>
      Fed.Add((face, units));

    protected internal override void OnShakenOut() => Shaken++;

    protected internal override void OnStationTick(float dt) => Ticks++;
  }

  // Fails when the hotbar take is removed from ramming.
  [Fact]
  public void Ramming_takes_one_sand_and_fills_the_station() {
    var scene = SandStationScene.Build(sand: SandStationLevel.Empty);
    ItemStack sand = scene.SandStack();
    sand.StackSize = 3;

    Assert.True(scene.Interact(sand));

    Assert.Equal(SandStationLevel.Full, scene.Entity.Sand);
    Assert.Equal(2, scene.Held!.StackSize);
  }

  // Fails when holdingSand is true for any held item.
  [Fact]
  public void An_item_that_is_not_the_stations_sand_does_not_ram() {
    var scene = SandStationScene.Build(sand: SandStationLevel.Empty);

    Assert.False(scene.Interact(scene.SandStack("game:gravel-granite")));

    Assert.Equal(SandStationLevel.Empty, scene.Entity.Sand);
  }

  // Fails when the spec pick ignores the station code.
  [Fact]
  public void A_pattern_for_two_stations_imprints_this_stations_spec() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack(
      "twin",
      units: 25,
      share: 7,
      stations: [SandStationScene.OtherStation, SandStationScene.Station]
    );

    Assert.True(scene.Interact(pattern));

    Assert.Equal(SandStationScene.Station, scene.Entity.Spec!.Station);
    Assert.Equal(1 * 25 + 7, scene.Molten.MaxUnitCapacity);
  }

  // Fails when a pattern for another station is imprinted anyway.
  [Fact]
  public void A_pattern_for_another_station_is_refused_naming_this_station() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack(
      "elsewhere",
      stations: [SandStationScene.OtherStation]
    );

    Assert.True(scene.Interact(pattern));

    Assert.Equal("exlib-sandstation-wrongstation", scene.LastError);
    Assert.False(scene.Entity.HasImpression);
  }

  // Fails when Press admits one piece past the count.
  [Fact]
  public void Pressing_beds_pieces_up_to_the_count_then_refuses() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", pieces: 3);

    scene.Interact(pattern);
    scene.Interact(pattern);
    scene.Interact(pattern);
    Assert.Equal(3, scene.Entity.Pressed);
    Assert.Null(scene.LastError);

    scene.Interact(pattern);
    Assert.Equal("exlib-sandstation-pressfull", scene.LastError);
    Assert.Equal(3, scene.Entity.Pressed);
  }

  // Fails when the refusal names no pattern, or the one being pressed instead of the one in the sand.
  [Fact]
  public void Pressing_another_pattern_is_refused_naming_the_pressed_one() {
    var scene = SandStationScene.Build();
    scene.Interact(scene.PatternStack("row", pieces: 3));

    scene.Interact(scene.PatternStack("column", pieces: 3));

    Assert.Equal("exlib-sandstation-pressotherpattern", scene.LastError);
    Assert.Equal(["test:pattern-row"], scene.LastErrorArgs);
    Assert.Equal(1, scene.Entity.Pressed);
  }

  // Fails when the cup is not turned to the block's facing: e, s and w keep the north cup.
  [Theory]
  [InlineData("n", 0.5, 0.9, 0.5, 0.1)]
  [InlineData("e", 0.1, 0.5, 0.9, 0.5)]
  [InlineData("s", 0.5, 0.1, 0.5, 0.9)]
  [InlineData("w", 0.9, 0.5, 0.1, 0.5)]
  public void A_pour_outside_the_cup_takes_nothing_and_inside_fills(
    string side,
    double inX,
    double inZ,
    double outX,
    double outZ
  ) {
    var scene = SandStationScene.Build(side, cup: "[4, 0, 10, 12, 16, 16]");
    scene.Interact(scene.PatternStack("row"));
    ItemStack metal = scene.SandStack(SandStationScene.Metal);
    int amount = 40;

    scene.Entity.BeginFill(new Vec3d(outX, 0.5, outZ));
    scene.Entity.ReceiveLiquidMetal(metal, ref amount, 1200f);
    Assert.Equal(40, amount);
    Assert.Equal(0, scene.Molten.CellAmount);

    scene.Entity.OnPourOver();
    scene.Entity.BeginFill(new Vec3d(inX, 0.5, inZ));
    scene.Entity.ReceiveLiquidMetal(metal, ref amount, 1200f);
    Assert.Equal(0, amount);
    Assert.Equal(40, scene.Molten.CellAmount);
  }

  // Fails when ExtraCupBoxes is left out of the cup test: a pour into the second box takes nothing.
  [Fact]
  public void A_pour_into_an_extra_cup_box_fills_and_one_between_the_boxes_does_not() {
    var scene = SandStationScene.Build(
      make: () => new TwoCupStation(),
      cup: "[4, 0, 10, 12, 16, 16]"
    );
    scene.Interact(scene.PatternStack("row"));
    ItemStack metal = scene.SandStack(SandStationScene.Metal);
    int amount = 40;

    scene.Entity.BeginFill(new Vec3d(0.5, 0.5, 0.5));
    scene.Entity.ReceiveLiquidMetal(metal, ref amount, 1200f);
    Assert.Equal(40, amount);
    Assert.Equal(0, scene.Molten.CellAmount);

    scene.Entity.OnPourOver();
    scene.Entity.BeginFill(new Vec3d(0.5, 0.5, 0.1));
    scene.Entity.ReceiveLiquidMetal(metal, ref amount, 1200f);
    Assert.Equal(0, amount);
    Assert.Equal(40, scene.Molten.CellAmount);
  }

  // Fails when the offsets are turned by the side alone: a host with a half-turned footprint reads the cell on the wrong end.
  [Theory]
  [InlineData("n", 0, -4, "north")]
  [InlineData("e", 4, 0, "east")]
  public void A_filler_hosts_launder_offsets_turn_as_its_footprint_turns(
    string side,
    int x,
    int z,
    string facing
  ) {
    var block = TestBlocks.Configure(
      new TurnedHost(),
      "test:turned-" + side,
      141,
      ("side", side)
    );
    block.Attributes = new JsonObject(
      JToken.Parse(
        """{ "sandStation": { "launderFaces": [{ "z": 4, "turns": 2 }] } }"""
      )
    );

    LaunderFace far = BlockEntitySandStation.LaunderFacesOf(block)[1];

    Assert.Equal((x, z), (far.Offset.X, far.Offset.Z));
    Assert.Equal(BlockFacing.FromCode(facing), far.Facing);
  }

  // Fails when the launder face is not the facing turned around, or the pull is 50 a tick.
  [Fact]
  public void A_launder_neighbour_gives_one_hundred_units_a_tick() {
    var scene = SandStationScene.Build();
    scene.Interact(scene.PatternStack("row"));
    var launder = scene.Launder(220, 1300f);

    scene.Tick();

    Assert.Equal(100, scene.Molten.CellAmount);
    Assert.Equal(120, launder.CellAmount);
  }

  // Fails when a pull is reported at the first face whatever face it came from, or a carried pour is reported as a
  // pull (mutant: the face index fixed at 0; OnFaceFed called from the carried pour).
  [Fact]
  public void A_pull_is_reported_at_the_face_it_came_from() {
    var station = new RecordingStation();
    var scene = SandStationScene.Build(
      make: () => station,
      launderFaces: """[{ "turns": 1 }]"""
    );
    scene.Interact(scene.PatternStack("row"));
    scene.Launder(40, 1300f, BlockFacing.WEST);

    scene.Tick();
    int amount = 20;
    station.BeginFill(new Vec3d(0.5, 0.5, 0.5));
    station.ReceiveLiquidMetal(
      scene.SandStack(SandStationScene.Metal),
      ref amount,
      1300f
    );

    Assert.Equal([(1, 40)], station.Fed);
  }

  // Fails when the second face is never drained.
  [Fact]
  public void A_second_launder_face_is_drained_too() {
    var scene = SandStationScene.Build(launderFaces: """[{ "turns": 1 }]""");
    scene.Interact(scene.PatternStack("row"));
    var south = scene.Launder(30, 1300f);
    var west = scene.Launder(40, 1300f, BlockFacing.WEST);

    Assert.Equal(
      [BlockFacing.SOUTH, BlockFacing.WEST],
      scene.Entity.LaunderFaces.Select(f => f.Facing)
    );
    scene.Tick();

    Assert.Equal(70, scene.Molten.CellAmount);
    Assert.Equal(0, south.CellAmount);
    Assert.Equal(0, west.CellAmount);
  }

  // Fails when the face's offset is ignored and the principal's neighbour is read instead.
  [Fact]
  public void A_face_four_cells_along_the_body_is_drained_from_its_own_cell() {
    var scene = SandStationScene.Build(
      launderFaces: """[{ "z": -4, "turns": 2 }]"""
    );
    scene.Interact(scene.PatternStack("row"));
    var far = scene.Launder(60, 1300f, BlockFacing.NORTH, new Vec3i(0, 0, -4));
    var near = scene.Launder(50, 1300f, BlockFacing.NORTH);

    scene.Tick();

    Assert.Equal(60, scene.Molten.CellAmount);
    Assert.Equal(0, far.CellAmount);
    Assert.Equal(50, near.CellAmount);
  }

  // Fails when the offset is not rotated with the side.
  [Fact]
  public void The_same_block_turned_a_quarter_drains_the_turned_cell() {
    var scene = SandStationScene.Build(
      side: "e",
      launderFaces: """[{ "z": -4, "turns": 2 }]"""
    );
    scene.Interact(scene.PatternStack("row"));
    var far = scene.Launder(60, 1300f, BlockFacing.EAST, new Vec3i(4, 0, 0));

    Assert.Equal(
      [4],
      scene.Entity.LaunderFaces.Select(f => f.Offset.X).Skip(1).ToArray()
    );
    scene.Tick();

    Assert.Equal(60, scene.Molten.CellAmount);
    Assert.Equal(0, far.CellAmount);
  }

  // Fails when the facings are read for the principal's cell whatever cell is asked.
  [Fact]
  public void The_facings_a_cell_takes_are_the_faces_declared_on_it() {
    var scene = SandStationScene.Build(
      launderFaces: """[{ "z": -4, "turns": 2 }]"""
    );
    Block block = scene.Entity.Block;
    BlockPos principal = scene.Entity.Pos;

    Assert.Equal(
      [BlockFacing.NORTH],
      BlockEntitySandStation.LaunderFacingsAt(
        block,
        principal,
        principal.AddCopy(0, 0, -4)
      )
    );
    Assert.Equal(
      [BlockFacing.SOUTH],
      BlockEntitySandStation.LaunderFacingsAt(block, principal, principal)
    );
    Assert.Empty(
      BlockEntitySandStation.LaunderFacingsAt(
        block,
        principal,
        principal.AddCopy(0, 0, -2)
      )
    );
  }

  // Fails when both feeds are counted on one face instead of once per face.
  [Fact]
  public void Each_launder_face_is_a_feed_of_its_own() {
    var station = new RecordingStation();
    var scene = SandStationScene.Build(
      make: () => station,
      launderFaces: """[{ "turns": 1 }]"""
    );
    scene.Interact(scene.PatternStack("row"));
    scene.Launder(30, 1300f);
    scene.Launder(40, 1300f, BlockFacing.WEST);

    scene.Tick();

    Assert.Equal(2, station.Pulls);
    Assert.Equal(70, station.Pulled);
    Assert.Equal(70, station.Moved);
  }

  // Fails when the twin is set on the left of the first face instead of the right, seen from the canal.
  [Theory]
  [InlineData("n", 1, 0)]
  [InlineData("e", 0, 1)]
  [InlineData("s", -1, 0)]
  [InlineData("w", 0, -1)]
  public void The_right_cell_is_on_the_right_seen_from_the_canal(
    string side,
    int x,
    int z
  ) {
    var scene = SandStationScene.Build(side: side, feedSides: true);

    IReadOnlyList<LaunderFace> faces = BlockEntitySandStation.LaunderFacesOf(
      scene.Entity.Block
    );

    Assert.Equal([FeedSide.Left, FeedSide.Right], faces.Select(f => f.Side));
    Assert.Equal(
      (0, 0, 0),
      (faces[0].Offset.X, faces[0].Offset.Y, faces[0].Offset.Z)
    );
    Assert.Equal(
      (x, 0, z),
      (faces[1].Offset.X, faces[1].Offset.Y, faces[1].Offset.Z)
    );
    Assert.Equal(faces[0].Facing, faces[1].Facing);
  }

  // Fails when launderCourse is not added to the first face, the twin and the declared faces alike.
  [Fact]
  public void A_launder_course_moves_every_face_down_a_course() {
    var scene = SandStationScene.Build(
      feedSides: true,
      launderFaces: """[{ "z": -4, "turns": 2 }]""",
      launderCourse: -1
    );

    Assert.Equal(
      [-1, -1, -1],
      BlockEntitySandStation
        .LaunderFacesOf(scene.Entity.Block)
        .Select(f => f.Offset.Y)
    );
  }

  // Fails when the side is read as the right whenever a canal stands anywhere, not at the right cell alone.
  [Fact]
  public void The_side_follows_the_cell_the_canal_stands_at() {
    var right = SandStationScene.Build(feedSides: true);
    right.Launder(10, 1300f, BlockFacing.SOUTH, new Vec3i(1, 0, 0));
    right.Interact(right.PatternStack("row"));

    var left = SandStationScene.Build(feedSides: true);
    left.Launder(10, 1300f);
    left.Interact(left.PatternStack("row"));

    Assert.Equal(FeedSide.Right, right.Entity.FeedSide);
    Assert.Equal(FeedSide.Left, left.Entity.FeedSide);
  }

  // Fails when a canal at both cells, or at neither, gives the right.
  [Fact]
  public void Canals_at_both_cells_or_at_none_give_the_left() {
    var both = SandStationScene.Build(feedSides: true);
    both.Launder(10, 1300f);
    both.Launder(10, 1300f, BlockFacing.SOUTH, new Vec3i(1, 0, 0));
    both.Interact(both.PatternStack("row"));

    var none = SandStationScene.Build(feedSides: true);
    none.Interact(none.PatternStack("row"));

    Assert.Equal(FeedSide.Left, both.Entity.FeedSide);
    Assert.Equal(FeedSide.Left, none.Entity.FeedSide);
  }

  // Fails when a block without feedSides takes the right for a canal at a cell it does not declare.
  [Fact]
  public void A_block_without_feed_sides_records_the_left() {
    var scene = SandStationScene.Build();
    scene.Launder(10, 1300f, BlockFacing.SOUTH, new Vec3i(1, 0, 0));
    scene.Interact(scene.PatternStack("row"));

    Assert.Equal(FeedSide.Left, scene.Entity.FeedSide);
    Assert.Single(scene.Entity.LaunderFaces);
  }

  // Fails when the pull drains the face of the other side, or both.
  [Fact]
  public void The_pour_comes_only_through_the_recorded_face() {
    var scene = SandStationScene.Build(feedSides: true);
    var rightCanal = scene.Launder(
      30,
      1300f,
      BlockFacing.SOUTH,
      new Vec3i(1, 0, 0)
    );
    scene.Interact(scene.PatternStack("row"));
    var leftCanal = scene.Launder(40, 1300f);

    scene.Tick();

    Assert.Equal(30, scene.Molten.CellAmount);
    Assert.Equal(0, rightCanal.CellAmount);
    Assert.Equal(40, leftCanal.CellAmount);
    Assert.Equal(
      [FeedSide.Right],
      scene.Entity.LaunderFaces.Select(f => f.Side)
    );
  }

  // Fails when the side is left out of the persisted state.
  [Fact]
  public void The_side_survives_save_and_load() {
    var scene = SandStationScene.Build(feedSides: true);
    scene.Launder(10, 1300f, BlockFacing.SOUTH, new Vec3i(1, 0, 0));
    scene.Interact(scene.PatternStack("row"));
    var tree = new TreeAttribute();
    scene.Entity.ToTreeAttributes(tree);

    var loaded = SandStationScene.Build(feedSides: true);
    loaded.PatternStack("row");
    loaded.Entity.FromTreeAttributes(tree, loaded.World.World);

    Assert.Equal(FeedSide.Right, loaded.Entity.FeedSide);
  }

  // Fails when the info line omits the side, or names the left canal when the right is the one not joined.
  [Fact]
  public void The_info_line_names_the_side_and_the_canal_not_joined() {
    var scene = SandStationScene.Build(feedSides: true);
    scene.Launder(10, 1300f);
    scene.Interact(scene.PatternStack("row"));
    scene.Launder(10, 1300f, BlockFacing.SOUTH, new Vec3i(1, 0, 0));

    var info = new System.Text.StringBuilder();
    scene.Entity.GetBlockInfo(scene.Player, info);

    Assert.Contains("exlib:sandstation-feedleft", info.ToString());
    Assert.Contains("exlib:sandstation-rightunjoined", info.ToString());
    Assert.DoesNotContain("exlib:sandstation-leftunjoined", info.ToString());
  }

  // Fails when a lone canal at the recorded cell is named not joined.
  [Fact]
  public void A_lone_canal_names_no_canal_not_joined() {
    var scene = SandStationScene.Build(feedSides: true);
    scene.Launder(10, 1300f);
    scene.Interact(scene.PatternStack("row"));

    var info = new System.Text.StringBuilder();
    scene.Entity.GetBlockInfo(scene.Player, info);

    Assert.DoesNotContain("unjoined", info.ToString());
  }

  // Fails when the right filling is taken without asking whether the asset is there, or the left is drawn without a warning.
  [Fact]
  public void The_right_filling_falls_back_to_the_left_with_a_warning() {
    List<string> warned = [];
    string[] present = ["test:casting/row-right"];

    string found = SandStationLogic.SidedFilling(
      "test:casting/row",
      FeedSide.Right,
      present.Contains,
      warned.Add
    );
    string missing = SandStationLogic.SidedFilling(
      "test:casting/bar",
      FeedSide.Right,
      present.Contains,
      warned.Add
    );
    string left = SandStationLogic.SidedFilling(
      "test:casting/row",
      FeedSide.Left,
      present.Contains,
      warned.Add
    );

    Assert.Equal("test:casting/row-right", found);
    Assert.Equal("test:casting/bar", missing);
    Assert.Equal("test:casting/row", left);
    Assert.Equal(["test:casting/bar-right"], warned);
  }

  // Fails when a block without a side variant is given a default launder face.
  [Fact]
  public void A_block_with_no_side_variant_takes_no_launder_feed() {
    var scene = SandStationScene.Build(side: "");

    Assert.Empty(scene.Entity.LaunderFaces);
    scene.Interact(scene.PatternStack("row"));
    scene.Tick();

    Assert.Equal(0, scene.Molten.CellAmount);
  }

  // Fails when the TooHot branch of the interaction switch is removed.
  [Fact]
  public void Harvesting_while_liquid_is_refused_as_too_hot() {
    var scene = SandStationScene.Build();
    scene.Interact(scene.PatternStack("row"));
    scene.Pour(40, 1300f);

    Assert.True(scene.Interact(null));

    Assert.Equal("exlib-sandstation-toohot", scene.LastError);
    Assert.Empty(scene.Harvested);
  }

  // Fails when the HandFull branch of the interaction switch is removed: a held item on a ready cast does nothing and says nothing.
  [Fact]
  public void A_ready_cast_clicked_with_a_full_hand_is_refused_with_the_empty_hand_line() {
    var scene = SandStationScene.Build();
    scene.Interact(scene.PatternStack("row", units: 40));
    scene.Pour(40, 1300f);
    scene.CoolToHardened();

    Assert.True(scene.Interact(scene.SandStack()));

    Assert.Equal("exlib-sandstation-handfull", scene.LastError);
    Assert.Empty(scene.Harvested);
    Assert.Equal(40, scene.Molten.CellAmount);
  }

  // Fails when the gate is not enforced for a gated metal, or an ungated metal shakes out above its hardened threshold.
  [Theory]
  [InlineData(true, 750f, false)]
  [InlineData(true, 701f, false)]
  [InlineData(true, 650f, true)]
  [InlineData(false, 650f, false)]
  [InlineData(false, 250f, true)]
  public void A_casting_is_shaken_out_at_the_gate_of_a_gated_metal_and_at_hardened_otherwise(
    bool gated,
    float temperature,
    bool shakenOut
  ) {
    MetalRegistry.Register(
      new MetalDef {
        Code = "bronze",
        MoltenItem = SandStationScene.Metal,
        ShakeoutAtGate = gated,
      }
    );
    var scene = SandStationScene.Build();
    scene.Interact(scene.PatternStack("row", units: 40));
    scene.Pour(40, temperature);

    scene.Interact(null);

    if (shakenOut) {
      Assert.Null(scene.LastError);
      Assert.Contains(
        scene.Harvested,
        s => s.Collectible.Code.ToString() == SandStationScene.PartCode
      );
    } else {
      Assert.Equal("exlib-sandstation-toohot", scene.LastError);
      Assert.Empty(scene.Harvested);
    }
  }

  // Fails when the station does not hand the pattern's exposure to its cell as sand contact, or keeps it after the
  // shake-out.
  [Fact]
  public void The_cell_cools_at_the_rate_of_the_pressed_pattern_in_sand() {
    var scene = SandStationScene.Build();
    scene.Interact(scene.PatternStack("row", units: 40, exposure: 2f));

    float rate = ExpandedLib.Industry.Molten.MoltenCooling.Rate(
      2f,
      ExpandedLib.Industry.Molten.CoolingContact.Sand
    );
    Assert.Equal(rate, scene.Molten.CooldownSpeed, 3);
    Assert.Equal(2f * 6.67f * 9f, scene.Molten.CooldownSpeed, 1);

    scene.Pour(40, 250f);
    scene.Interact(null);

    Assert.Equal(ExlibValues.MoltenCooldownDefault, scene.Molten.CooldownSpeed);
  }

  // Fails when AfterShakeOut returns Empty, or the pieces yield is not the batch count.
  [Fact]
  public void After_cooling_an_empty_hand_gives_the_parts_and_the_station_stays_rammed() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", units: 25, pieces: 4);
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Pour(100, 1300f).CoolToHardened();

    Assert.True(scene.Interact(null));

    ItemStack part = Assert.Single(
      scene.Harvested,
      s => s.Collectible.Code.ToString() == SandStationScene.PartCode
    );
    Assert.Equal(4, part.StackSize);
    Assert.Equal(SandStationLevel.Full, scene.Entity.Sand);
    Assert.False(scene.Entity.HasImpression);
  }

  // Fails when the misrun check is ignored.
  [Fact]
  public void A_fill_below_the_minimum_pour_temperature_gives_scrap_only() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack(
      "row",
      units: 25,
      pieces: 4,
      minPourTemp: 1300f
    );
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Launder(100, 1000f);
    scene.Tick().Tick();
    scene.CoolToHardened();

    scene.Interact(null);

    Assert.DoesNotContain(
      scene.Harvested,
      s => s.Collectible.Code.ToString() == SandStationScene.PartCode
    );
    Assert.Equal(
      100 / 5,
      scene
        .Harvested.Where(s => s.Collectible.Code.ToString() == scene.ScrapCode)
        .Sum(s => s.StackSize)
    );
  }

  // Fails when a fill below the pattern's minimum reads as a good pour or a hot one as a misrun (mutant: the misrun
  // pick in AppendPourInfo inverted), or the line drops the minimum (mutant: its {1} argument passed as the pour).
  [Theory]
  [InlineData(1000f, "exlib:sandstation-misrun")]
  [InlineData(1400f, "exlib:sandstation-poured")]
  public void The_pour_line_names_the_pour_against_the_pattern_minimum(
    float temperature,
    string key
  ) {
    TestLang.Init();
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack(
      "row",
      units: 25,
      pieces: 4,
      minPourTemp: 1300f
    );
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Launder(100, temperature);
    scene.Tick().Tick();
    TestLang.Service.ClearReceivedCalls();

    scene.Entity.GetBlockInfo(scene.Player, new System.Text.StringBuilder());

    TestLang
      .Service.Received()
      .Get(
        key,
        Arg.Is<object[]>(args =>
          (string)args[1] == ExMeasure.Temperature(1300f)
        )
      );
  }

  // Fails when an impression waiting for metal does not name its pattern's minimum (mutant: the minpour line
  // removed from the ready branch).
  [Fact]
  public void A_ready_impression_names_its_minimum_pour() {
    TestLang.Init();
    var scene = SandStationScene.Build();
    Assert.True(
      scene.Interact(scene.PatternStack("plate", 100, minPourTemp: 1300f))
    );
    TestLang.Service.ClearReceivedCalls();

    scene.Entity.GetBlockInfo(scene.Player, new System.Text.StringBuilder());

    TestLang
      .Service.Received()
      .Get(
        "exlib:sandstation-minpour",
        Arg.Is<object[]>(args =>
          (string)args[0] == ExMeasure.Temperature(1300f)
        )
      );
  }

  // Fails when cc_pattern is not persisted.
  [Fact]
  public void The_tree_round_trip_keeps_sand_pattern_and_pressed() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", pieces: 4);
    scene.Interact(pattern);
    scene.Interact(pattern);

    var fresh = (BlockEntitySandStation)scene.World.Reload(scene.Entity.Pos)!;

    Assert.Equal(SandStationLevel.Full, fresh.Sand);
    Assert.True(fresh.HasImpression);
    Assert.Equal(2, fresh.Pressed);
  }

  // Fails when a pattern that no longer resolves is read back as an impression (mutant: the DropImpression
  // call in FromTreeAttributes removed).
  [Fact]
  public void An_impression_whose_pattern_is_gone_is_dropped_on_load_and_logged() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", pieces: 4);
    scene.Interact(pattern);
    scene.Interact(pattern);
    scene.World.Log.Expect(EnumLogType.Warning, "cc_pattern");

    var fresh = (BlockEntitySandStation)
      scene.World.Reload(
        scene.Entity.Pos,
        tree => tree.SetString("cc_pattern", "game:pattern-gone")
      )!;

    Assert.False(fresh.HasImpression);
    Assert.Equal(0, fresh.Pressed);
    Assert.Equal(SandStationLogic.AfterShakeOut, fresh.Sand);
  }

  // Fails when a chunk load leaves the pour of a dropped impression in the cell (mutant: the EmptyOrphanedPour
  // call in Initialize removed).
  [Fact]
  public void The_pour_of_a_dropped_impression_is_emptied_when_the_station_initializes() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", units: 25, pieces: 4);
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Pour(100, 1300f);
    var tree = new TreeAttribute();
    scene.Entity.ToTreeAttributes(tree);
    tree.SetString("cc_pattern", "game:pattern-gone");
    scene.World.Log.Expect(EnumLogType.Warning, "cc_pattern");
    var fresh = new BlockEntitySandStation {
      Pos = scene.Entity.Pos.Copy(),
      Block = scene.Entity.Block,
    };
    var cell = new BEBehaviorMoltenCell(fresh);
    fresh.Behaviors.Add(cell);
    cell.ConfigureFromFiller(null, null, new JsonObject(JToken.Parse("{}")));

    fresh.FromTreeAttributes(tree, scene.World.World);
    Assert.Equal(100, cell.CellAmount);
    fresh.Initialize(scene.World.Api);

    Assert.Equal(0, cell.CellAmount);
  }

  // Fails when a re-read on a running server leaves the pour of a dropped impression (mutant: the
  // EmptyOrphanedPour call in DropImpression removed).
  [Fact]
  public void A_server_re_read_empties_the_pour_of_a_dropped_impression_at_once() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", units: 25, pieces: 4);
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Pour(100, 1300f);
    var tree = new TreeAttribute();
    scene.Entity.ToTreeAttributes(tree);
    tree.SetString("cc_pattern", "game:pattern-gone");
    scene.World.Log.Expect(EnumLogType.Warning, "cc_pattern");

    scene.Entity.FromTreeAttributes(tree, scene.World.World);

    Assert.False(scene.Entity.HasImpression);
    Assert.Equal(0, scene.Molten.CellAmount);
  }

  // Fails when the break spawns nothing.
  [Fact]
  public void Breaking_a_set_station_spawns_the_same_stacks_as_a_shake_out() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", units: 25, pieces: 4);
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Pour(100, 1300f).CoolToHardened();

    scene.Entity.ShakeOutOnBreak();

    ItemStack part = Assert.Single(
      scene.Harvested,
      s => s.Collectible.Code.ToString() == SandStationScene.PartCode
    );
    Assert.Equal(4, part.StackSize);
    Assert.Equal(0, scene.Molten.CellAmount);
  }

  // Fails when BlockSandStation.OnBlockBroken does not shake the casting out.
  [Fact]
  public void Breaking_the_block_spawns_the_set_casting() {
    var scene = SandStationScene.Build();
    ItemStack pattern = scene.PatternStack("row", units: 25, pieces: 4);
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Pour(100, 1300f).CoolToHardened();

    scene.Entity.Block.OnBlockBroken(
      scene.World.World,
      scene.Entity.Pos,
      scene.Player
    );

    ItemStack part = Assert.Single(
      scene.Harvested,
      s => s.Collectible.Code.ToString() == SandStationScene.PartCode
    );
    Assert.Equal(4, part.StackSize);
  }

  // Fails when IntakeAllowed is not consulted before the launder pull.
  [Fact]
  public void A_station_that_narrows_intake_pulls_nothing() {
    var station = new RecordingStation { Intake = false };
    var scene = SandStationScene.Build(make: () => station);
    scene.Interact(scene.PatternStack("row"));
    scene.Launder(100, 1300f);

    scene.Tick();

    Assert.Equal(0, scene.Molten.CellAmount);
    Assert.Equal(1, station.Ticks);
  }

  // Fails when OnMetalMoved or OnPulled is not called after a pull or a carried pour.
  [Fact]
  public void Pulls_and_carried_pours_report_the_moved_units() {
    var station = new RecordingStation();
    var scene = SandStationScene.Build(make: () => station);
    scene.Interact(scene.PatternStack("row"));
    scene.Launder(30, 1300f);
    scene.Tick();
    Assert.Equal(30, station.Moved);
    Assert.Equal(30, station.Pulled);

    int amount = 20;
    station.BeginFill(new Vec3d(0.5, 0.5, 0.5));
    station.ReceiveLiquidMetal(
      scene.SandStack(SandStationScene.Metal),
      ref amount,
      1300f
    );
    Assert.Equal(50, station.Moved);
    Assert.Equal(30, station.Pulled);
  }

  // Fails when PourIsScrap is not folded into the yield, or OnShakenOut is not called.
  [Fact]
  public void A_scrap_pour_gives_no_parts_and_a_shake_out_is_reported() {
    var station = new RecordingStation { Scrap = true };
    var scene = SandStationScene.Build(make: () => station);
    ItemStack pattern = scene.PatternStack("row", units: 25, pieces: 4);
    for (int i = 0; i < 4; i++)
      scene.Interact(pattern);
    scene.Pour(100, 1300f).CoolToHardened();

    scene.Interact(null);

    Assert.DoesNotContain(
      scene.Harvested,
      s => s.Collectible.Code.ToString() == SandStationScene.PartCode
    );
    Assert.Equal(1, station.Shaken);
  }

  // Fails when the casting line reads the cooling band as liquid (mutant: the key back to IsHardened alone), or reads
  // the melting point of another metal (mutant: the melting point passed as 0).
  [Theory]
  [InlineData(1300f, "exlib:metalstate-liquid")]
  [InlineData(500f, "exlib:metalstate-set")]
  public void The_casting_line_reads_the_state_by_the_melting_point(
    float temperature,
    string key
  ) {
    TestLang.Init();
    var scene = SandStationScene.Build();
    Assert.True(scene.Interact(scene.PatternStack("plate", 100)));
    scene.Pour(50, temperature);
    TestLang.Service.ClearReceivedCalls();

    scene.Entity.GetBlockInfo(scene.Player, new System.Text.StringBuilder());

    TestLang.Service.Received().Get(key, Arg.Any<object[]>());
  }

  // Fails when the ready line names no fill or counts every piece (mutant: PressedCapacity as spec.Capacity), or the
  // core lines go (mutant: AppendCoreInfo's call removed).
  [Fact]
  public void The_ready_line_names_its_fill_and_the_core_its_uncored_pieces_want() {
    TestLang.Init();
    var scene = SandStationScene.Build();
    Item core = scene.World.RegisterItem("test:drycore");
    ItemStack pattern = scene.PatternStack(
      "column",
      units: 25,
      pieces: 4,
      core: "test:drycore"
    );
    for (int i = 0; i < 3; i++)
      scene.Interact(pattern);
    Assert.True((bool)ReflectionHelpers.Invoke(scene.Entity, "SeatCore")!);
    TestLang.Service.ClearReceivedCalls();

    scene.Entity.GetBlockInfo(scene.Player, new System.Text.StringBuilder());

    TestLang
      .Service.Received()
      .Get(
        "exlib:sandstation-readypieces",
        Arg.Is<object[]>(a =>
          a.Length == 4 && (int)a[1] == 3 && (int)a[3] == 75
        )
      );
    TestLang
      .Service.Received()
      .Get(
        "exlib:sandstation-core",
        Arg.Is<object[]>(a => (string)a[0] == new ItemStack(core).GetName())
      );
    TestLang
      .Service.Received()
      .Get(
        "exlib:sandstation-uncored",
        Arg.Is<object[]>(a => (string)a[0] == "2, 3")
      );
  }
}
