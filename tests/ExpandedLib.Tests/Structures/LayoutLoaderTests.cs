using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A layout file read into the cells <c>fillerOffsets</c> rows give, and each load-check failure.</summary>
public class LayoutLoaderTests {
  private static readonly LayoutContext Context = new(
    new HashSet<(int, int, int)> { (1, 0, 0) },
    ["frame", "blade"]
  );

  // Boxes in sixteenths; the rows below hold the same boxes in cell units.
  private const string Fixture = """
    {
      // a staged cell with a door and a reach, an emptied cell and a cell with no keys
      "schema": 1,
      "controls": [
        { "id": "nest", "kind": "slot", "alsoIds": ["work"], "stage": "blade" },
        { "id": "blades" },
        { "id": "lid" },
        { "id": "arm", "track": {
            "rest": [0, 0, 0, 16, 4, 4],
            "clips": { "cut": [
              { "frame": 0, "box": [0, 0, 0, 16, 4, 4] },
              { "frame": 10, "box": [0, 8, 0, 16, 12, 4] }
            ] } } }
      ],
      "stages": [
        { "name": "frame", "elements": ["Frame"] },
        { "name": "blade", "elements": ["Root/Blade", "Root/Guard"], "removes": ["Frame/Jig"] }
      ],
      "moving": {},
      "cells": [
        { "at": [0, 0, 0], "pinned": true,
          "collision": [
            { "box": [6, 1, 0, 16, 9, 8] },
            { "box": [6, 5, 8, 16, 10, 11], "stage": "blade" }
          ],
          "selection": [
            { "box": [6, 1, 0, 16, 9, 8] },
            { "box": [6, 5, 8, 16, 10, 11], "stage": "blade", "pinned": true }
          ],
          "particle": [{ "box": [0, 0, 0, 16, 2, 16] }],
          "controls": [
            { "id": "nest", "box": { "box": [6, 1, 0, 16, 9, 8] } },
            { "id": "blades", "box": { "box": [6, 5, 8, 16, 10, 11], "stage": "blade" } }
          ],
          "doors": [
            { "control": "lid", "shut": [[0, 0, 0, 16, 4, 2]], "open": [[0, 0, 0, 2, 16, 4]],
              "opening": [[0, 4, 0, 16, 16, 2]], "openCollides": true, "within": "nest" }
          ],
          "reach": [{ "at": [0, 0, -1], "collision": [{ "box": [4, 0, 12, 12, 8, 16], "until": "blade" }] }]
        },
        { "at": [1, 0, 0], "emptied": true },
        { "at": [0, 1, 0] }
      ]
    }
    """;

  private const string Rows = """
    {
      "0,0,0": {
        "x": 0, "y": 0, "z": 0,
        "collisionBoxes": [
          { "x1": 0.375, "y1": 0.0625, "z1": 0, "x2": 1, "y2": 0.5625, "z2": 0.5 },
          { "x1": 0.375, "y1": 0.3125, "z1": 0.5, "x2": 1, "y2": 0.625, "z2": 0.6875, "stage": 1 }
        ],
        "selectionBoxes": [
          { "x1": 0.375, "y1": 0.0625, "z1": 0, "x2": 1, "y2": 0.5625, "z2": 0.5 },
          { "x1": 0.375, "y1": 0.3125, "z1": 0.5, "x2": 1, "y2": 0.625, "z2": 0.6875, "stage": 1 }
        ],
        "particleCollisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.125, "z2": 1 }],
        "controls": [
          { "id": "nest", "box": { "x1": 0.375, "y1": 0.0625, "z1": 0, "x2": 1, "y2": 0.5625, "z2": 0.5 } },
          { "id": "blades", "box": { "x1": 0.375, "y1": 0.3125, "z1": 0.5, "x2": 1, "y2": 0.625, "z2": 0.6875, "stage": 1 } }
        ],
        "doors": [
          { "control": "lid",
            "shut": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.25, "z2": 0.125 }],
            "open": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 0.125, "y2": 1, "z2": 0.25 }],
            "opening": [{ "x1": 0, "y1": 0.25, "z1": 0, "x2": 1, "y2": 1, "z2": 0.125 }],
            "openCollides": true, "within": "nest" }
        ],
        "reach": [{ "x": 0, "y": 0, "z": -1,
          "collisionBoxes": [{ "x1": 0.25, "y1": 0, "z1": 0.75, "x2": 0.75, "y2": 0.5, "z2": 1, "until": 1 }] }]
      },
      "1,0,0": { "x": 1, "y": 0, "z": 0, "collisionBoxes": [], "selectionBoxes": [] }
    }
    """;

  private static LayoutAsset Parse(string json) =>
    LayoutLoader.Parse(json, "iiex:layouts/test.json", Context);

  private static LayoutException Fails(
    string json,
    LayoutContext? context = null
  ) =>
    Assert.Throws<LayoutException>(() =>
      LayoutLoader.Parse(json, "iiex:layouts/test.json", context ?? Context)
    );

  private static string Edit(string from, string to) {
    Assert.Contains(from, Fixture);
    return Fixture.Replace(from, to);
  }

  private static JObject Written(CellBoxes boxes) {
    var row = new JObject();
    boxes.WriteTo(row);
    return row;
  }

  #region Round trip

  // Fails when the conversion drops a key a row carries or turns a stage name into the wrong index.
  [Fact]
  public void Fixture_gives_the_cells_its_rows_give() {
    IReadOnlyDictionary<(int X, int Y, int Z), CellBoxes> cells = Parse(Fixture)
      .ToCellBoxes();
    JObject rows = JObject.Parse(Rows);

    Assert.Equal(2, cells.Count);
    foreach (var (key, boxes) in cells) {
      CellBoxes? expected = CellBoxes.Read(
        new JsonObject(rows[$"{key.X},{key.Y},{key.Z}"]!)
      );
      Assert.NotNull(expected);
      Assert.True(
        JToken.DeepEquals(Written(expected!), Written(boxes)),
        key.ToString()
      );
      Assert.Equal(
        expected!.Controls!.Select(c => (c.Id, c.Span)),
        boxes.Controls!.Select(c => (c.Id, c.Span))
      );
      Assert.Equal(expected.IsStaged, boxes.IsStaged);
      Assert.Equal(expected.LastChange, boxes.LastChange);
    }
  }

  // Fails when the stage name reaches the cell as a wrong index: the second box stands from stage 1 only.
  [Fact]
  public void Fixture_stage_names_become_stage_indexes() {
    CellBoxes cell = Parse(Fixture).ToCellBoxes()[(0, 0, 0)];

    Assert.Single(cell.At(0).Collision!);
    Assert.Equal(2, cell.At(1).Collision!.Length);
    Assert.Equal(new StageSpan(1, int.MaxValue), cell.Controls![1].Span);
    Assert.Equal(
      new StageSpan(0, 1),
      cell.Reaches![0].Boxes.CollisionStages![0]
    );
  }

  // Fails when an emptied cell gives null, which is the full cube, instead of no collision and no selection.
  [Fact]
  public void Emptied_cell_has_no_collision_and_no_selection() {
    CellBoxes cell = Parse(Fixture).ToCellBoxes()[(1, 0, 0)];

    Assert.Empty(cell.Collision!);
    Assert.Empty(cell.Selection!);
  }

  // Fails when marks are dropped or a key-less cell is converted.
  [Fact]
  public void Marks_are_kept_and_a_cell_with_no_keys_has_no_boxes() {
    LayoutAsset asset = Parse(Fixture);

    Assert.True(asset.Cells[(0, 0, 0)].Pinned);
    Assert.True(asset.Cells[(0, 0, 0)].Selection![1].Pinned);
    Assert.True(asset.Cells[(1, 0, 0)].Emptied);
    Assert.False(asset.ToCellBoxes().ContainsKey((0, 1, 0)));
    Assert.Equal(["Root/Blade", "Root/Guard"], asset.Stages[1].Elements);
    Assert.Equal(["Frame/Jig"], asset.Stages[1].Removes!);
    Assert.Null(asset.Stages[0].Removes);
  }

  // Fails when a track is read in the wrong unit or lost.
  [Fact]
  public void Tracks_are_read_in_voxels() {
    ControlTrack track = Parse(Fixture).ToTracks()["arm"];

    Assert.Equal(["arm"], Parse(Fixture).ToTracks().Keys);
    Assert.Equal(16f, track.Rest.X2);
    Assert.Equal(12f, track.Clips["cut"][1].Box.Y2);
    Assert.Equal(10f, track.Clips["cut"][1].Frame);
  }

  // Fails when a control's kind, extra ids or stage is lost between the file and the block's table.
  [Fact]
  public void Controls_become_the_rows_of_the_table() {
    IReadOnlyList<BlockControl> table = Parse(Fixture).ToControls();

    Assert.Equal(["nest", "blades", "lid", "arm"], table.Select(c => c.Id));
    Assert.Equal("slot", table[0].Kind);
    Assert.Equal(["work"], table[0].AlsoIds);
    Assert.Equal(1, table[0].Stage);
    Assert.Equal(("", 0), (table[1].Kind, table[1].Stage));
    Assert.Empty(table[1].AlsoIds);
    Assert.NotNull(table[3].Track);
  }

  #endregion

  #region Load checks

  // Fails when a malformed file is not reported as a layout failure.
  [Fact]
  public void Malformed_json_names_the_file() {
    LayoutException ex = Fails("{ \"schema\": ");

    Assert.Equal("iiex:layouts/test.json", ex.File);
    Assert.Contains("iiex:layouts/test.json", ex.Message);
  }

  // Fails when schema 2, a missing schema or a text schema is accepted.
  [Theory]
  [InlineData("\"schema\": 1", "\"schema\": 2")]
  [InlineData("\"schema\": 1", "\"schema\": \"1\"")]
  public void Another_schema_fails(string from, string to) =>
    Assert.Equal("schema", Fails(Edit(from, to)).Field);

  // Fails when a key the schema does not have is let through.
  [Fact]
  public void Unknown_key_fails_with_its_field() {
    LayoutException ex = Fails(
      Edit("\"emptied\": true }", "\"emptied\": true, \"collisionn\": [] }")
    );

    Assert.Equal("cells[1].collisionn", ex.Field);
    Assert.Contains(
      "layout 'iiex:layouts/test.json', cells[1].collisionn",
      ex.Message
    );
  }

  // Fails when a cell the definition gives a behaviour may be missing from the layout.
  [Fact]
  public void Behaviour_cell_the_layout_lacks_fails() {
    LayoutException ex = Fails(Edit("\"at\": [1, 0, 0]", "\"at\": [5, 0, 0]"));

    Assert.Equal("cells", ex.Field);
    Assert.Contains("(1, 0, 0)", ex.Message);
  }

  // Fails when a cell listed twice loads.
  [Fact]
  public void Cell_listed_twice_fails() =>
    Assert.Equal(
      "cells[2].at",
      Fails(Edit("\"at\": [0, 1, 0]", "\"at\": [1, 0, 0]")).Field
    );

  // Fails when a box with five numbers loads.
  [Fact]
  public void Box_that_is_not_six_numbers_fails() =>
    Assert.Equal(
      "cells[0].particle[0].box",
      Fails(Edit("[0, 0, 0, 16, 2, 16]", "[0, 0, 0, 16, 2]")).Field
    );

  // Fails when a box whose corner passes its opposite loads.
  [Fact]
  public void Box_with_a_crossed_corner_fails() =>
    Assert.Equal(
      "cells[0].particle[0].box",
      Fails(Edit("[0, 0, 0, 16, 2, 16]", "[0, 0, 0, 16, 0, 16]")).Field
    );

  // Fails when a box naming a stage the definition lacks loads (the stage name check on a box).
  [Fact]
  public void Box_stage_not_in_the_definition_fails() =>
    Assert.Equal(
      "cells[0].selection[1].stage",
      Fails(
        Edit(
          "\"stage\": \"blade\", \"pinned\": true",
          "\"stage\": \"bladee\", \"pinned\": true"
        )
      ).Field
    );

  // Fails when a box that is gone at the stage it appears at loads.
  [Fact]
  public void Box_until_not_after_its_stage_fails() =>
    Assert.Equal(
      "cells[0].reach[0].collision[0].until",
      Fails(
        Edit(
          "\"until\": \"blade\"",
          "\"until\": \"frame\", \"stage\": \"frame\""
        )
      ).Field
    );

  // Fails when a cell control that no control row declares loads.
  [Fact]
  public void Cell_control_not_declared_fails() =>
    Assert.Equal(
      "cells[0].controls[0].id",
      Fails(
        Edit("{ \"id\": \"nest\", \"box\"", "{ \"id\": \"nestt\", \"box\"")
      ).Field
    );

  // Fails when a door of an undeclared control loads.
  [Fact]
  public void Door_control_not_declared_fails() =>
    Assert.Equal(
      "cells[0].doors[0].control",
      Fails(Edit("\"control\": \"lid\"", "\"control\": \"lidd\"")).Field
    );

  // Fails when a door set within an undeclared door loads, though its own control is declared.
  [Fact]
  public void Door_within_not_declared_fails() =>
    Assert.Equal(
      "cells[0].doors[0].within",
      Fails(Edit("\"within\": \"nest\"", "\"within\": \"nestt\"")).Field
    );

  // Fails when a reach at (0, 0, 0) loads.
  [Fact]
  public void Reach_at_the_cell_itself_fails() =>
    Assert.Equal(
      "cells[0].reach[0].at",
      Fails(Edit("\"at\": [0, 0, -1]", "\"at\": [0, 0, 0]")).Field
    );

  // Fails when a reach is checked against the cells read before it only: (1, 0, 0) is listed after it.
  [Fact]
  public void Reach_into_an_occupied_cell_fails() =>
    Assert.Equal(
      "cells[0].reach[0].at",
      Fails(Edit("\"at\": [0, 0, -1]", "\"at\": [1, 0, 0]")).Field
    );

  // Fails when an emptied cell that lists boxes loads.
  [Fact]
  public void Emptied_cell_with_boxes_fails() =>
    Assert.Equal(
      "cells[1].emptied",
      Fails(
        Edit(
          "\"emptied\": true }",
          "\"emptied\": true, \"collision\": [{ \"box\": [0, 0, 0, 1, 1, 1] }] }"
        )
      ).Field
    );

  // Fails when the reserved moving section takes content.
  [Fact]
  public void Moving_with_content_fails() =>
    Assert.Equal(
      "moving",
      Fails(Edit("\"moving\": {}", "\"moving\": { \"parts\": [] }")).Field
    );

  // Fails when two controls of one id load.
  [Fact]
  public void Control_declared_twice_fails() =>
    Assert.Equal(
      "controls[1].id",
      Fails(Edit("{ \"id\": \"blades\" }", "{ \"id\": \"nest\" }")).Field
    );

  // Fails when a track whose frames do not ascend loads.
  [Fact]
  public void Track_frames_out_of_order_fail() =>
    Assert.Equal(
      "controls[3].track.clips.cut[1].frame",
      Fails(Edit("\"frame\": 10", "\"frame\": 0")).Field
    );

  // Fails when a stage the definition lacks loads (stage name check, layout side).
  [Fact]
  public void Stage_named_only_in_the_layout_fails() =>
    Assert.Equal(
      "stages[1].name",
      Fails(Edit("\"name\": \"blade\"", "\"name\": \"bladee\"")).Field
    );

  // Fails when a definition stage with no entry loads (stage name check, definition side).
  [Fact]
  public void Stage_named_only_in_the_definition_fails() {
    LayoutContext three = Context with {
      StageNames = ["frame", "blade", "guard"],
    };

    LayoutException ex = Fails(Fixture, three);

    Assert.Equal("stages", ex.Field);
    Assert.Contains("'guard'", ex.Message);
  }

  private static readonly string[] Paths =
  [
    "Frame",
    "Frame/Jig",
    "Root",
    "Root/Blade",
    "Root/Guard",
  ];

  private static string ElementField(string json) =>
    Assert
      .Throws<LayoutException>(() =>
        LayoutLoader.CheckElements(Parse(json), Paths)
      )
      .Field;

  // Fails when an element is looked up by its bare name instead of its path, or not at all.
  [Theory]
  [InlineData("Root/Gard")]
  [InlineData("Guard")]
  [InlineData("Root/Gard*")]
  public void Element_not_in_the_shape_fails(string element) =>
    Assert.Equal(
      "stages[1].elements[1]",
      ElementField(Edit("\"Root/Guard\"", $"\"{element}\""))
    );

  // Fails when removed elements are not looked up.
  [Fact]
  public void Removed_element_not_in_the_shape_fails() =>
    Assert.Equal(
      "stages[1].removes[0]",
      ElementField(Edit("\"Frame/Jig\"", "\"Frame/Gig\""))
    );

  // Fails when a path or a prefix wildcard that names an element is refused.
  [Fact]
  public void Elements_in_the_shape_pass() {
    LayoutLoader.CheckElements(Parse(Fixture), Paths);
    LayoutLoader.CheckElements(
      Parse(Edit("\"Root/Guard\"", "\"Root/Gu*\"")),
      Paths
    );
  }

  // Fails when a control naming a stage the definition lacks loads.
  [Fact]
  public void Control_stage_not_in_the_definition_fails() =>
    Assert.Equal(
      "controls[0].stage",
      Fails(
        Edit(
          "[\"work\"], \"stage\": \"blade\"",
          "[\"work\"], \"stage\": \"bladee\""
        )
      ).Field
    );

  // Fails when a stage listed twice loads.
  [Fact]
  public void Stage_listed_twice_fails() =>
    Assert.Equal(
      "stages[1].name",
      Fails(Edit("\"name\": \"blade\"", "\"name\": \"frame\"")).Field
    );

  #endregion

  #region Reference and block

  // Fails when the reference is mapped to the wrong folder or extension.
  [Fact]
  public void Reference_names_the_layouts_folder() {
    AssetLocation location = LayoutLoader.Locate("iiex:forming/shaper");

    Assert.Equal("iiex", location.Domain);
    Assert.Equal("layouts/forming/shaper.json", location.Path);
  }

  // Fails when a reference without a domain, with an empty path or with a parent segment is accepted.
  [Theory]
  [InlineData("forming/shaper")]
  [InlineData(":shaper")]
  [InlineData("iiex:")]
  [InlineData("iiex:forming//shaper")]
  [InlineData("iiex:../shaper")]
  public void Bad_reference_fails(string reference) =>
    Assert.Equal(
      "attributes.layout",
      Assert.Throws<LayoutException>(() => LayoutLoader.Locate(reference)).Field
    );

  #endregion

  #region Schema file

  private static JObject SchemaFile() {
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (
      dir != null && !File.Exists(Path.Combine(dir.FullName, "ExpandedLib.sln"))
    )
      dir = dir.Parent;
    return JObject.Parse(
      File.ReadAllText(
        Path.Combine(dir!.FullName, "build", "schemas", "layout.1.json")
      )
    );
  }

  private static string[] Keys(JToken? properties) =>
    [.. ((JObject)properties!).Properties().Select(p => p.Name).Order()];

  // Fails when the loader accepts a key the schema file lacks, or the other way round.
  [Fact]
  public void Schema_file_holds_the_keys_the_loader_accepts() {
    JObject schema = SchemaFile();

    Assert.Equal(
      [.. LayoutLoader.RootKeys.Order()],
      Keys(schema["properties"])
    );
    Assert.Equal(
      [.. LayoutLoader.CellKeys.Order()],
      Keys(schema["$defs"]!["cell"]!["properties"])
    );
    Assert.Equal(
      [.. LayoutLoader.ReachKeys.Order()],
      Keys(schema["$defs"]!["reach"]!["properties"])
    );
    Assert.Equal(
      [.. LayoutLoader.ControlKeys.Order()],
      Keys(schema["$defs"]!["control"]!["properties"])
    );
    Assert.Equal(
      [.. LayoutLoader.StageKeys.Order()],
      Keys(schema["$defs"]!["stage"]!["properties"])
    );
    Assert.Equal(1, (int)schema["properties"]!["schema"]!["const"]!);
  }

  #endregion
}
