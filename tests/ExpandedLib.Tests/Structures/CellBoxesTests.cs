using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A cell's boxes as data: the plan's box keys read from a row, written back from a spec,
/// turned by the placed angle, and the block-level control table.</summary>
public class CellBoxesTests {
  // The twin-tub plan's (0,1,0) cell.
  private const string TwinTubCell = """
    {
      "x": 0, "y": 1, "z": 0, "allowAttach": true,
      "collisionBoxes": [
        { "x1": 0.0, "y1": 0.25, "z1": 0.25, "x2": 0.375, "y2": 0.75, "z2": 0.75 },
        { "x1": 0.125, "y1": 0.0, "z1": 0.125, "x2": 0.8125, "y2": 0.25, "z2": 0.875 }
      ],
      "selectionBoxes": [
        { "x1": 0.0, "y1": 0.0, "z1": 0.25, "x2": 0.375, "y2": 0.75, "z2": 0.75 },
        { "x1": 0.3125, "y1": 0.0, "z1": 0.0, "x2": 0.6875, "y2": 1.0, "z2": 1.0 },
        { "x1": 0.625, "y1": 0.0, "z1": 0.25, "x2": 1.0, "y2": 0.375, "z2": 0.375 },
        { "x1": 0.6875, "y1": 0.0, "z1": 0.6875, "x2": 0.8125, "y2": 0.3125, "z2": 0.75 },
        { "x1": 0.6875, "y1": 0.3125, "z1": 0.25, "x2": 0.8125, "y2": 0.6875, "z2": 0.75 },
        { "x1": 0.6875, "y1": 0.6875, "z1": 0.3125, "x2": 0.8125, "y2": 0.75, "z2": 0.6875 },
        { "x1": 0.6875, "y1": 0.0, "z1": 0.375, "x2": 1.0, "y2": 0.3125, "z2": 0.6875 }
      ],
      "controls": [
        { "id": "counter", "box": { "x1": 0.6875, "y1": 0.0, "z1": 0.375, "x2": 1.0, "y2": 0.3125, "z2": 0.6875 } }
      ],
      "doors": [
        {
          "control": "counterlid",
          "opening": [{ "x1": 0.875, "y1": 0.0, "z1": 0.375, "x2": 1.0, "y2": 1.0, "z2": 0.625 }],
          "open": [{ "x1": 0.9375, "y1": 0.1875, "z1": 0.4375, "x2": 1.0, "y2": 0.25, "z2": 0.5625 }],
          "shut": [{ "x1": 0.75, "y1": 0.125, "z1": 0.375, "x2": 1.0, "y2": 0.375, "z2": 0.625 }],
          "openCollides": false
        }
      ]
    }
    """;

  private const string Box =
    """{ "x1": 0, "y1": 0, "z1": 0, "x2": 0.5, "y2": 0.5, "z2": 0.5 }""";
  private const string Other =
    """{ "x1": 0.5, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 0.5 }""";

  #region Read

  // Fails when Read skips `doors`.
  [Fact]
  public void Read_takes_the_plan_cell_keys() {
    CellBoxes boxes = ReadRow(TwinTubCell)!;

    Assert.Equal(2, boxes.Collision!.Length);
    Assert.Equal(7, boxes.Selection!.Length);
    var control = Assert.Single(boxes.Controls!);
    Assert.Equal("counter", control.Id);
    Assert.Same(boxes.Selection[6], control.Box);
    var door = Assert.Single(boxes.Doors!);
    Assert.Equal("counterlid", door.Control);
    Assert.False(door.OpenCollides);
    AssertBox(
      new Cuboidf(0.75f, 0.125f, 0.375f, 1f, 0.375f, 0.625f),
      Assert.Single(door.Shut)
    );
    AssertBox(
      new Cuboidf(0.9375f, 0.1875f, 0.4375f, 1f, 0.25f, 0.5625f),
      Assert.Single(door.Open)
    );
    AssertBox(
      new Cuboidf(0.875f, 0f, 0.375f, 1f, 1f, 0.625f),
      Assert.Single(door.Opening)
    );
#if GAME_GE_1_22
    Assert.Equal("counter", ((CuboidfWithId)boxes.Selection[6]).Id);
    Assert.All(
      boxes.Selection.Take(6),
      b => Assert.IsNotType<CuboidfWithId>(b)
    );
#endif
  }

  // Fails when Read or WriteTo drops a door's `within`, or WriteTo writes it for a door set in none.
  [Fact]
  public void A_doors_within_round_trips_and_is_absent_for_none() {
    const string row = """
      {
        "doors": [
          { "control": "maindoor", "shut": [], "open": [], "opening": [] },
          { "control": "smalldoor", "within": "maindoor", "shut": [], "open": [], "opening": [] }
        ]
      }
      """;
    CellBoxes boxes = ReadRow(row)!;
    var written = new JObject();
    boxes.Turned(90).WriteTo(written);

    Assert.Null(boxes.Doors![0].Within);
    Assert.Equal("maindoor", boxes.Doors[1].Within);
    Assert.False(((JObject)written["doors"]![0]!).ContainsKey("within"));
    Assert.Equal("maindoor", (string?)written["doors"]![1]!["within"]);
  }

  // Fails when Read returns a cell for a row with none of the box keys.
  [Fact]
  public void A_row_without_box_keys_reads_as_null() {
    Assert.Null(ReadRow("""{ "x": 1, "y": 0, "z": 0, "allowAttach": true }"""));
  }

  // Fails when Read turns an explicit empty `selectionBoxes` into null.
  [Fact]
  public void An_empty_selection_reads_as_an_empty_array() {
    CellBoxes boxes = ReadRow(
      $$"""{ "collisionBoxes": [{{Box}}], "selectionBoxes": [] }"""
    )!;

    Assert.NotNull(boxes.Selection);
    Assert.Empty(boxes.Selection);
  }

  // Fails when control boxes are always appended (8 boxes).
  [Fact]
  public void A_control_box_names_its_equal_selection_box() {
    CellBoxes boxes = ReadRow(
      $$"""{ "selectionBoxes": [{{Box}}, {{Other}}], "controls": [{ "id": "a", "box": {{Other}} }] }"""
    )!;

    Assert.Equal(2, boxes.Selection!.Length);
    Assert.Same(boxes.Selection[1], boxes.Controls![0].Box);
#if GAME_GE_1_22
    Assert.Equal("a", ((CuboidfWithId)boxes.Selection[1]).Id);
#endif
  }

  // Fails when a control box that equals no selection entry is dropped.
  [Fact]
  public void A_control_box_outside_the_selection_is_appended() {
    CellBoxes boxes = ReadRow(
      $$"""{ "selectionBoxes": [{{Box}}], "controls": [{ "id": "a", "box": {{Other}} }] }"""
    )!;

    Assert.Equal(2, boxes.Selection!.Length);
    AssertBox(new Cuboidf(0.5f, 0f, 0f, 1f, 0.5f, 0.5f), boxes.Selection[1]);
    Assert.Same(boxes.Selection[1], boxes.Controls![0].Box);
#if GAME_GE_1_22
    Assert.Equal("a", ((CuboidfWithId)boxes.Selection[1]).Id);
#endif
  }

  // Fails when StructureFillers.ReadBoxes returns null for a zero-length `collisionBoxes`.
  [Fact]
  public void Empty_collision_reads_as_none_and_absent_as_full() {
    var offsets = StructureFillers.ReadOffsets(
      new JsonObject(
        JArray.Parse(
          """[{ "x": 1, "y": 0, "z": 0, "collisionBoxes": [] }, { "x": 2, "y": 0, "z": 0 }]"""
        )
      )
    );

    Assert.Empty(offsets[0].CollisionBoxes!);
    Assert.Empty(offsets[0].Boxes!.Collision!);
    Assert.Null(offsets[1].CollisionBoxes);
    Assert.Null(offsets[1].Boxes);
  }

  // Fails when Read skips `particleCollisionBoxes` or WriteTo does not write it back.
  [Fact]
  public void Particle_boxes_round_trip_and_an_absent_key_stays_null() {
    CellBoxes boxes = ReadRow(
      $$"""{ "collisionBox": {{Box}}, "particleCollisionBoxes": [{{Other}}] }"""
    )!;

    AssertBox(
      new Cuboidf(0.5f, 0f, 0f, 1f, 0.5f, 0.5f),
      Assert.Single(boxes.ParticleCollision!)
    );
    var row = new JObject();
    boxes.WriteTo(row);
    CellBoxes again = CellBoxes.Read(new JsonObject(row))!;
    AssertBoxes(boxes.ParticleCollision!, again.ParticleCollision!);
    Assert.Null(
      ReadRow($$"""{ "collisionBox": {{Box}} }""")!.ParticleCollision
    );
    Assert.Null(
      new CellBoxes(
        new[] { new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f) }
      ).ParticleCollision
    );
  }

  // Fails when a row with only `particleCollisionBoxes` reads as no boxes.
  [Fact]
  public void A_row_with_only_particle_boxes_reads() {
    CellBoxes boxes = ReadRow($$"""{ "particleCollisionBoxes": [] }""")!;

    Assert.Empty(boxes.ParticleCollision!);
    Assert.Null(boxes.Collision);
  }

  #endregion

  #region Turned

  // Fails when Turned drops the particle boxes or leaves them unturned.
  [Fact]
  public void Turned_moves_the_particle_boxes() {
    CellBoxes boxes = ReadRow(
      $$"""{ "collisionBox": {{Box}}, "particleCollisionBoxes": [{{Other}}] }"""
    )!;

    CellBoxes turned = boxes.Turned(90);

    AssertBoxes(
      ExOrientation.RotateBoxes(boxes.ParticleCollision!, 90),
      turned.ParticleCollision!
    );
    Assert.NotEqual(
      boxes.ParticleCollision![0].X1,
      turned.ParticleCollision![0].X1
    );
    AssertBoxes(
      boxes
        .ParticleCollision.Select(b => new Cuboidf(
          b.X1,
          b.Y1 + 0.5f,
          b.Z1,
          b.X2,
          b.Y2 + 0.5f,
          b.Z2
        ))
        .ToArray(),
      boxes
        .Turned(b => new Cuboidf(
          b.X1,
          b.Y1 + 0.5f,
          b.Z1,
          b.X2,
          b.Y2 + 0.5f,
          b.Z2
        ))
        .ParticleCollision!
    );
  }

  // Fails when Turned drops the ids (boxes turned through RotatedCopy and rebuilt without them).
  [Theory]
  [InlineData(0)]
  [InlineData(90)]
  [InlineData(180)]
  [InlineData(270)]
  public void Turned_keeps_ids_and_leaves_at_every_angle(int angle) {
    CellBoxes boxes = ReadRow(TwinTubCell)!;

    CellBoxes turned = boxes.Turned(angle);

    AssertBoxes(
      ExOrientation.RotateBoxes(boxes.Collision!, angle),
      turned.Collision!
    );
    AssertBoxes(
      ExOrientation.RotateBoxes(boxes.Selection!, angle),
      turned.Selection!
    );
    AssertBoxes(
      ExOrientation.RotateBoxes(boxes.Doors![0].Shut, angle),
      turned.Doors![0].Shut
    );
    AssertBoxes(
      ExOrientation.RotateBoxes(boxes.Doors[0].Open, angle),
      turned.Doors[0].Open
    );
    Assert.Equal("counter", Assert.Single(turned.Controls!).Id);
    Assert.Same(turned.Selection![6], turned.Controls![0].Box);
    Assert.False(turned.Doors[0].OpenCollides);
#if GAME_GE_1_22
    Assert.Equal("counter", ((CuboidfWithId)turned.Selection[6]).Id);
#endif
  }

  // Fails when Turned(Func) skips the doors or the selection boxes, or drops the control id.
  [Fact]
  public void Turned_by_function_applies_it_to_every_box() {
    CellBoxes boxes = ReadRow(TwinTubCell)!;

    CellBoxes lifted = boxes.Turned(b => new Cuboidf(
      b.X1,
      b.Y1 + 1,
      b.Z1,
      b.X2,
      b.Y2 + 1,
      b.Z2
    ));

    Assert.Equal(boxes.Selection![6].Y1 + 1, lifted.Selection![6].Y1, 4);
    Assert.Equal(
      boxes.Doors![0].Shut[0].Y2 + 1,
      lifted.Doors![0].Shut[0].Y2,
      4
    );
#if GAME_GE_1_22
    Assert.Equal("counter", ((CuboidfWithId)lifted.Selection[6]).Id);
#endif
  }

  #endregion

  #region Spec and def

  // Fails when SerializeFillerCells skips `selectionBoxes`.
  [Fact]
  public void A_spec_round_trips_through_the_def() {
    var shut = new Cuboidf(0.75f, 0.125f, 0.375f, 1f, 0.375f, 0.625f);
    var counter = new Cuboidf(0.5f, 0f, 0f, 1f, 0.5f, 0.5f);
    var spec = new FillerCellSpec(
      1,
      0,
      0,
      CollisionBoxes: [new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f)],
      SelectionBoxes: [new Cuboidf(0f, 0f, 0f, 0.5f, 0.5f, 0.5f), counter],
      Controls: [new ControlBox("counter", counter)],
      Doors: [new DoorLeaf("lid", [shut], [], [shut], true)]
    );

    JObject json = ExBlockDef.Create("d", "c").FillerOffsets([spec]).ToJson();
    var offsets = StructureFillers.ReadOffsets(
      new JsonObject(json["attributes"]!["fillerOffsets"]!)
    );

    CellBoxes boxes = Assert.Single(offsets).Boxes!;
    Assert.Single(boxes.Collision!);
    Assert.Equal(2, boxes.Selection!.Length);
    AssertBox(counter, boxes.Selection[1]);
    Assert.Equal("counter", Assert.Single(boxes.Controls!).Id);
    var door = Assert.Single(boxes.Doors!);
    Assert.Equal("lid", door.Control);
    Assert.True(door.OpenCollides);
    AssertBox(shut, Assert.Single(door.Shut));
    Assert.Empty(door.Open);
  }

  // Fails when every cell writes `"controls": []`.
  [Fact]
  public void Old_specs_serialise_unchanged() {
    JObject json = ExBlockDef
      .Create("d", "c")
      .FillerOffsets([
        new FillerCellSpec(1, 0, 0, AllowAttach: true),
        new FillerCellSpec(
          0,
          1,
          0,
          CollisionBoxes: [new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f)],
          PortFace: "west",
          PortNetworkType: "mpenergy"
        ),
      ])
      .ToJson();

    Assert.Equal(
      """[{"x":1,"y":0,"z":0,"allowAttach":true},{"x":0,"y":1,"z":0,"collisionBox":{"x1":0.0,"y1":0.0,"z1":0.0,"x2":1.0,"y2":0.5,"z2":1.0},"portFace":"west","portNetwork":"mpenergy"}]""",
      json["attributes"]!["fillerOffsets"]!.ToString(
        Newtonsoft.Json.Formatting.None
      )
    );
  }

  // Fails when an empty collision list is written as no `collisionBoxes` key.
  [Fact]
  public void An_empty_collision_list_serialises_as_an_empty_array() {
    JObject json = ExBlockDef
      .Create("d", "c")
      .FillerOffsets([new FillerCellSpec(1, 0, 0, CollisionBoxes: [])])
      .ToJson();

    JToken row = json["attributes"]!["fillerOffsets"]![0]!;
    Assert.Empty((JArray)row["collisionBoxes"]!);
  }

  // Fails when Validate lets an empty control id through.
  [Fact]
  public void Validate_refuses_an_empty_control_or_door_id() {
    var box = new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f);

    Assert.Throws<ArgumentException>(() =>
      StructureFootprint.Validate([
        new FillerCellSpec(1, 0, 0, Controls: [new ControlBox("", box)]),
      ])
    );
    Assert.Throws<ArgumentException>(() =>
      StructureFootprint.Validate([
        new FillerCellSpec(
          1,
          0,
          0,
          Doors: [new DoorLeaf("", [], [], [], false)]
        ),
      ])
    );
  }

  // Fails when WithBoxes copies fewer than the four members onto the cell, or changes a cell no row names.
  [Fact]
  public void WithBoxes_sets_the_four_members_by_offset() {
    var counter = new Cuboidf(0.5f, 0f, 0f, 1f, 0.5f, 0.5f);
    IReadOnlyList<FillerCellSpec> cells = StructureFootprint.Layout(f =>
      f.Slice(0, "0##")
    );

    var withBoxes = cells.WithBoxes(
      new Dictionary<(int, int, int), CellBoxes> {
        [(0, 0, 1)] = new CellBoxes(
          [],
          [counter],
          [new ControlBox("c", counter)],
          [new DoorLeaf("d", [], [], [], false)]
        ),
      }
    );

    Assert.Empty(withBoxes[0].CollisionBoxes!);
    Assert.Single(withBoxes[0].SelectionBoxes!);
    Assert.Equal("c", Assert.Single(withBoxes[0].Controls!).Id);
    Assert.Equal("d", Assert.Single(withBoxes[0].Doors!).Control);
    Assert.Equal(cells[1], withBoxes[1]);
  }

  // Fails when WithBoxes or the ExBlockDef writer drops SelectionStages from the cell.
  [Fact]
  public void Selection_stages_survive_WithBoxes_into_the_written_row() {
    var box = new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f);
    IReadOnlyList<FillerCellSpec> cells = StructureFootprint.Layout(f =>
      f.Slice(0, "0##")
    );
    var withBoxes = cells.WithBoxes(
      new Dictionary<(int, int, int), CellBoxes> {
        [(0, 0, 1)] = new CellBoxes([box.Clone()], [box.Clone(), box.Clone()]) {
          SelectionStages =
          [
            new StageSpan(0, 2),
            new StageSpan(3, int.MaxValue),
          ],
        },
      }
    );

    Assert.Equal(
      [new StageSpan(0, 2), new StageSpan(3, int.MaxValue)],
      withBoxes[0].SelectionStages
    );

    JObject json = ExBlockDef
      .Create("test", "staged")
      .Class("ExFilledMegastructure")
      .FillerOffsets(withBoxes)
      .ToJson();
    CellBoxes read = ReadRow(
      json["attributes"]!["fillerOffsets"]!.Children().First().ToString()
    )!;

    Assert.Equal(
      [new StageSpan(0, 2), new StageSpan(3, int.MaxValue)],
      read.SelectionStages
    );
  }

  // Fails when WithBoxes skips an offset no cell has.
  [Fact]
  public void WithBoxes_refuses_an_offset_with_no_cell() {
    IReadOnlyList<FillerCellSpec> cells = StructureFootprint.Layout(f =>
      f.Slice(0, "0##")
    );

    var ex = Assert.Throws<ArgumentException>(() =>
      cells.WithBoxes(
        new Dictionary<(int, int, int), CellBoxes> {
          [(5, 0, 0)] = new CellBoxes(),
        }
      )
    );
    Assert.Contains("(5,0,0)", ex.Message);
  }

  // Fails when PrincipalCellByType writes under `attributes`.
  [Fact]
  public void ByType_writes_under_attributesByType() {
    var counter = new Cuboidf(0.5f, 0f, 0f, 1f, 0.5f, 0.5f);
    JObject json = ExBlockDef
      .Create("d", "c")
      .PrincipalCellByType(
        "c-plain",
        new CellBoxes([], [counter], [new ControlBox("c", counter)])
      )
      .ControlsByType("c-plain", new BlockControl("c", "instrument", [], 2))
      .ToJson();

    Assert.Null(json["attributes"]);
    JToken type = json["attributesByType"]!["c-plain"]!;
    Assert.Equal("c", (string?)type["principalCell"]!["controls"]![0]!["id"]);
    Assert.Empty((JArray)type["principalCell"]!["collisionBoxes"]!);
    Assert.Equal(2, (int?)type["controls"]![0]!["stage"]);
  }

  // Fails when PrincipalCell or Controls write outside `attributes`, or leave out a control's kind.
  [Fact]
  public void The_principal_cell_and_controls_write_under_attributes() {
    JObject json = ExBlockDef
      .Create("d", "c")
      .PrincipalCell(new CellBoxes([new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)]))
      .Controls(new BlockControl("c", "valve", ["d"]))
      .ToJson();

    Assert.NotNull(json["attributes"]!["principalCell"]!["collisionBox"]);
    Assert.Equal(
      "valve",
      (string?)json["attributes"]!["controls"]![0]!["kind"]
    );
  }

  #endregion

  #region Block table

  // Fails when the alsoIds are read in reverse, or a row's `stage` is ignored.
  [Fact]
  public void AlsoIds_read_in_table_order() {
    Block block = TestBlocks.Configure(new Block(), "exlib:t", 1);
    block.Attributes = new JsonObject(
      JToken.Parse(
        """
        { "controls": [
          { "id": "hud", "kind": "instrument", "alsoIds": ["regulator", "gauge"], "stage": 3 },
          { "id": "counter", "kind": "instrument", "alsoIds": [] }
        ] }
        """
      )
    );

    var table = BlockControls.Of(block);

    Assert.Equal(2, table.Count);
    Assert.Equal(["regulator", "gauge"], table[0].AlsoIds);
    Assert.Equal(3, table[0].Stage);
    Assert.Equal(0, BlockControls.Find(block, "counter")!.Stage);
    Assert.Null(BlockControls.Find(block, "none"));
    Assert.Same(table, BlockControls.Of(block));
  }

  // Fails when a tracked control's track is not written to the row or not read back: rest, clip names, key order, frames, boxes.
  [Fact]
  public void A_tracked_control_keeps_its_track_through_the_attributes() {
    var track = new ControlTrack(
      new Cuboidf(4f, 2f, 4f, 12f, 10f, 12f),
      new Dictionary<string, ControlTrackKey[]> {
        ["feed"] =
        [
          new(0f, new Cuboidf(4f, 2f, 4f, 12f, 10f, 12f)),
          new(10f, new Cuboidf(28f, 2f, 4f, 36f, 10f, 12f)),
          new(12.5f, new Cuboidf(30f, 3f, 5f, 38f, 11f, 13f)),
        ],
        ["back"] = [new(2f, new Cuboidf(1f, 1f, 1f, 2f, 2f, 2f))],
      }
    );
    ExBlockDef def = ExBlockDef
      .Create("d", "c")
      .Controls(
        new BlockControl("turret", "handle", [], 0, track),
        new BlockControl("bed", "part", [])
      );
    JToken rows = def.ToJson()["attributes"]!["controls"]!;
    Block block = TestBlocks.Configure(new Block(), "exlib:t", 3);
    block.Attributes = new JsonObject(new JObject { ["controls"] = rows });

    var table = BlockControls.Of(block);

    ControlTrack read = table[0].Track!;
    Assert.Equal(track.Rest, read.Rest);
    Assert.Equal(["feed", "back"], read.Clips.Keys);
    foreach ((string clip, ControlTrackKey[] keys) in track.Clips) {
      Assert.Equal(keys.Length, read.Clips[clip].Length);
      for (int i = 0; i < keys.Length; i++) {
        Assert.Equal(keys[i].Frame, read.Clips[clip][i].Frame);
        Assert.Equal(keys[i].Box, read.Clips[clip][i].Box);
      }
    }
    Assert.Null(table[1].Track);
    Assert.Null(rows[1]!["track"]);
  }

  // Fails when BlockControls.Of returns a row for a block without a `controls` table.
  [Fact]
  public void A_block_without_the_table_has_no_controls() {
    Block block = TestBlocks.Configure(new Block(), "exlib:t", 2);
    Assert.Empty(BlockControls.Of(block));
  }

  #endregion

  #region Stages

  private const string StagedRow = """
    {
      "collisionBoxes": [
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.25, "z2": 1, "until": 3 },
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1, "stage": 3 },
        { "x1": 0, "y1": 0.5, "z1": 0, "x2": 0.5, "y2": 1, "z2": 0.5, "stage": 1, "until": 2 }
      ],
      "selectionBoxes": [
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1, "stage": 1 },
        { "x1": 0.1, "y1": 0.5, "z1": 0.1, "x2": 0.4, "y2": 0.9, "z2": 0.4, "stage": 2 }
      ],
      "controls": [
        { "id": "dial", "box": { "x1": 0.1, "y1": 0.5, "z1": 0.1, "x2": 0.4, "y2": 0.9, "z2": 0.4, "stage": 2 } }
      ]
    }
    """;

  // Fails when Read ignores `stage` or `until`, or WriteTo does not write them back.
  [Fact]
  public void Stage_and_until_round_trip() {
    CellBoxes read = ReadRow(StagedRow)!;

    Assert.Equal(
      [
        new StageSpan(0, 3),
        new StageSpan(3, int.MaxValue),
        new StageSpan(1, 2),
      ],
      read.CollisionStages
    );
    Assert.Equal(
      [new StageSpan(1, int.MaxValue), new StageSpan(2, int.MaxValue)],
      read.SelectionStages
    );
    Assert.Equal(new StageSpan(2, int.MaxValue), read.Controls![0].Span);
    Assert.Same(read.Selection![1], read.Controls[0].Box);

    var row = new JObject();
    read.WriteTo(row);
    CellBoxes again = ReadRow(row.ToString())!;

    Assert.Equal(read.CollisionStages, again.CollisionStages);
    Assert.Equal(read.SelectionStages, again.SelectionStages);
    Assert.Equal(read.Controls[0].Span, again.Controls![0].Span);
    Assert.Equal(
      1,
      row["collisionBoxes"]![0]!
        .Children()
        .Count(c => ((JProperty)c).Name == "until")
    );
    Assert.Null(row["selectionBoxes"]![0]!["until"]);
  }

  // Fails when a row with no stage keys is given stage arrays or writes a stage key.
  [Fact]
  public void A_row_without_stages_is_unstaged_and_writes_none() {
    CellBoxes read = ReadRow(TwinTubCell)!;

    Assert.False(read.IsStaged);
    Assert.Null(read.CollisionStages);
    Assert.Null(read.SelectionStages);
    Assert.Same(read, read.At(4));
    var row = new JObject();
    read.WriteTo(row);
    Assert.DoesNotContain("\"stage\"", row.ToString());
    Assert.DoesNotContain("\"until\"", row.ToString());
  }

  // Fails when Turned drops the spans or leaves them misaligned with the boxes.
  [Fact]
  public void Turned_keeps_the_spans_with_their_boxes() {
    CellBoxes read = ReadRow(StagedRow)!;

    CellBoxes turned = read.Turned(90);

    Assert.Equal(read.CollisionStages, turned.CollisionStages);
    Assert.Equal(read.SelectionStages, turned.SelectionStages);
    Assert.Equal(new StageSpan(2, int.MaxValue), turned.Controls![0].Span);
    Assert.Same(turned.Selection![1], turned.Controls[0].Box);
    AssertBoxes(
      [ExOrientation.RotateBoxes([read.Collision![2]], 90)[0]],
      [turned.Collision![2]]
    );
  }

  // Fails when a box is kept at its `until` stage (until read as inclusive).
  [Theory]
  [InlineData(0, 1)]
  [InlineData(1, 2)]
  [InlineData(2, 1)]
  [InlineData(3, 1)]
  [InlineData(9, 1)]
  public void At_keeps_the_boxes_whose_span_holds_the_stage(
    int stage,
    int collision
  ) {
    CellBoxes at = ReadRow(StagedRow)!.At(stage);

    Assert.Equal(collision, at.Collision!.Length);
    Assert.Null(at.CollisionStages);
  }

  // Fails when At(2) keeps the box that stands until 2, or drops the one that stands from 1.
  [Fact]
  public void At_picks_each_box_by_its_own_span() {
    CellBoxes read = ReadRow(StagedRow)!;

    Assert.Equal(0.25f, Assert.Single(read.At(2).Collision!).Y2, 4);
    Assert.Equal(0.5f, Assert.Single(read.At(3).Collision!).Y2, 4);
    Assert.Equal(2, read.At(2).Selection!.Length);
    Assert.Single(read.At(1).Selection!);
    Assert.Empty(read.At(0).Selection!);
    Assert.Empty(read.At(1).Controls!);
    Assert.Single(read.At(2).Controls!);
    Assert.Same(read.At(2).Selection![1], read.At(2).Controls![0].Box);
  }

  // Fails when At leaves a null Collision for an emptied cell, which reads as the full cube.
  [Fact]
  public void An_emptied_cell_composes_nothing() {
    CellBoxes row = ReadRow(
      $$"""{ "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1, "stage": 2 }] }"""
    )!;

    (Cuboidf[] collision, Cuboidf[] selection) = ControlBoxes.Compose(
      row,
      _ => ControlState.Shown,
      1
    );
    Assert.Empty(collision);
    Assert.Empty(selection);

    (collision, selection) = ControlBoxes.Compose(
      row,
      _ => ControlState.Shown,
      2
    );
    Assert.Single(collision);
    Assert.Single(selection);
  }

  // Fails when From leaves a null collision unstaged or does not move the controls.
  [Fact]
  public void From_stands_every_box_from_the_stage() {
    CellBoxes row = ReadRow(
      $$"""{ "selectionBoxes": [{{Box}}], "controls": [{ "id": "a", "box": {{Box}} }] }"""
    )!;

    CellBoxes late = row.From(3);

    Assert.Empty(late.At(2).Collision!);
    Assert.Single(late.At(3).Collision!);
    Assert.Equal(1f, late.At(3).Collision![0].X2);
    Assert.Empty(late.At(2).Controls!);
    Assert.Single(late.At(3).Controls!);
    Assert.Same(row, row.From(0));
  }

  #endregion

  #region Reaches

  private const string ReachRow = $$"""
    {
      "collisionBoxes": [{{Box}}],
      "reach": [
        {
          "x": 1, "y": 0, "z": 0,
          "collisionBoxes": [{{Box}}],
          "selectionBoxes": [{{Box}}],
          "controls": [{ "id": "shaft", "box": {{Box}} }],
          "reach": [{ "x": 2, "y": 0, "z": 0, "collisionBoxes": [{{Other}}] }]
        },
        { "x": 0, "y": 0, "z": 0, "collisionBoxes": [{{Other}}] },
        { "x": 0, "y": 2, "z": -1, "collisionBoxes": [{{Other}}, {{Box}}] }
      ]
    }
    """;

  // Fails when Read keeps a (0, 0, 0) offset or a reach's own reach, or WriteTo does not write the key back.
  [Fact]
  public void Reaches_round_trip_without_the_zero_offset_or_a_nested_reach() {
    CellBoxes boxes = ReadRow(ReachRow)!;
    var written = new JObject();
    boxes.WriteTo(written);
    CellBoxes again = ReadRow(written.ToString())!;

    foreach (CellBoxes read in new[] { boxes, again }) {
      Assert.Equal(2, read.Reaches!.Count);
      Assert.Equal(new Vec3i(1, 0, 0), read.Reaches[0].Offset);
      Assert.Equal(new Vec3i(0, 2, -1), read.Reaches[1].Offset);
      Assert.Null(read.Reaches[0].Boxes.Reaches);
      Assert.Equal("shaft", Assert.Single(read.Reaches[0].Boxes.Controls!).Id);
      Assert.Equal(2, read.Reaches[1].Boxes.Collision!.Length);
    }
    Assert.Null(ReadRow($$"""{ "collisionBoxes": [{{Box}}] }""")!.Reaches);
  }

  // Fails when Turned leaves a reach's offset as it was.
  [Theory]
  [InlineData(90)]
  [InlineData(180)]
  [InlineData(270)]
  public void Turned_turns_the_reach_offset(int angle) {
    CellBoxes boxes = ReadRow(ReachRow)!;

    CellBoxes turned = boxes.Turned(angle);

    Assert.Equal(
      ExOrientation.RotateOffset(new Vec3i(1, 0, 0), angle),
      turned.Reaches![0].Offset
    );
    Assert.Equal(
      ExOrientation.RotateOffset(new Vec3i(0, 2, -1), angle),
      turned.Reaches[1].Offset
    );
  }

  // Fails when At leaves the reached boxes of another stage standing, or reads an unstaged cell as staged.
  [Fact]
  public void At_filters_the_reach_stages() {
    CellBoxes boxes = ReadRow(
      $$"""
      {
        "collisionBoxes": [{{Box}}],
        "reach": [{ "x": 1, "y": 0, "z": 0, "collisionBoxes": [
          { "x1": 0, "y1": 0, "z1": 0, "x2": 0.5, "y2": 0.5, "z2": 0.5, "stage": 2 }
        ] }]
      }
      """
    )!;

    Assert.True(boxes.IsStaged);
    Assert.Equal(2, boxes.LastChange);
    Assert.Empty(boxes.At(1).Reaches![0].Boxes.Collision!);
    Assert.Single(boxes.At(2).Reaches![0].Boxes.Collision!);
    Assert.False(ReadRow(ReachRow)!.IsStaged);
  }

  // Fails when WithBoxes or the ExBlockDef writer drops the cell's reaches.
  [Fact]
  public void A_cell_spec_writes_its_reaches_as_a_reach_row() {
    IReadOnlyList<FillerCellSpec> cells = StructureFootprint.Layout(f =>
      f.Slice(0, "0##")
    );
    var withBoxes = cells.WithBoxes(
      new Dictionary<(int, int, int), CellBoxes> {
        [(0, 0, 1)] = ReadRow(ReachRow)!,
      }
    );

    JObject json = ExBlockDef
      .Create("test", "reaching")
      .Class("ExFilledMegastructure")
      .FillerOffsets(withBoxes)
      .ToJson();
    JToken row = json["attributes"]!["fillerOffsets"]!.Children().First();

    Assert.Equal(2, withBoxes[0].Reaches!.Count);
    Assert.Equal(2, ((JArray)row["reach"]!).Count);
    Assert.Equal(1, (int)row["reach"]![0]!["x"]!);
    Assert.Equal(-1, (int)row["reach"]![1]!["z"]!);
  }

#if GAME_GE_1_22
  // Fails when Compose drops a reach, leaves its boxes in its own cell or loses the control id.
  [Fact]
  public void Compose_gives_each_reach_a_box_moved_into_the_reached_cell_with_its_id()
  {
    CellBoxes boxes = ReadRow(ReachRow)!;

    (Cuboidf[] collision, Cuboidf[] selection) = ControlBoxes.Compose(
      boxes,
      _ => ControlState.Shown
    );

    ReachBox shaft = Assert.Single(
      selection.OfType<ReachBox>(),
      b => b.Id == "shaft"
    );
    Assert.Equal(new Vec3i(1, 0, 0), shaft.Reach);
    AssertBox(new Cuboidf(1f, 0f, 0f, 1.5f, 0.5f, 0.5f), shaft);
    Assert.Equal(4, collision.Length);
    Assert.Equal(3, collision.OfType<ReachBox>().Count());
    Assert.Contains(
      collision.OfType<ReachBox>(),
      b => b.Reach.Equals(new Vec3i(0, 2, -1)) && b.Z2 == -0.5f
    );
    Assert.Single(collision, b => b is not ReachBox);
  }
#endif

  #endregion

  #region Helpers

  private static CellBoxes? ReadRow(string json) =>
    CellBoxes.Read(new JsonObject(JToken.Parse(json)));

  private static void AssertBoxes(Cuboidf[] expected, Cuboidf[] actual) {
    Assert.Equal(expected.Length, actual.Length);
    for (int i = 0; i < expected.Length; i++)
      AssertBox(expected[i], actual[i]);
  }

  private static void AssertBox(Cuboidf expected, Cuboidf actual) {
    Assert.Equal(expected.X1, actual.X1, 4);
    Assert.Equal(expected.Y1, actual.Y1, 4);
    Assert.Equal(expected.Z1, actual.Z1, 4);
    Assert.Equal(expected.X2, actual.X2, 4);
    Assert.Equal(expected.Y2, actual.Y2, 4);
    Assert.Equal(expected.Z2, actual.Z2, 4);
  }

  #endregion
}
