#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The reach check of the control law against small machines whose controls are, or are not,
/// the first box a look of a player standing beside them meets.</summary>
public class ControlReachTests
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly Cuboidf Slab = new(0f, 0f, 0f, 1f, 0.5f, 1f);
  private static readonly Cuboidf Wall = new(0.6f, 0.5f, 0f, 1f, 1f, 1f);
  private static readonly Cuboidf FrameLeft = new(0f, 0f, 0.5f, 0.1f, 1f, 1f);
  private static readonly Cuboidf FrameRight = new(0.9f, 0f, 0.5f, 1f, 1f, 1f);
  private static readonly Cuboidf Lever = new(
    0.4f,
    0.4f,
    0.55f,
    0.6f,
    0.6f,
    0.7f
  );

  private static JArray Table(
    params (string Id, string Kind, int Stage)[] rows
  ) =>
    new(
      rows.Select(r => new JObject
      {
        ["id"] = r.Id,
        ["kind"] = r.Kind,
        ["alsoIds"] = new JArray(),
        ["stage"] = r.Stage,
      })
    );

  private static ExBlockDef Machine(
    string code,
    CellBoxes cell,
    JArray table,
    CellBoxes? principal = null,
    IReadOnlyList<CellReach>? reaches = null
  )
  {
    ExBlockDef def = ExBlockDef
      .Create("test", code)
      .Class("ExFilledMegastructure")
      .SideVariant()
      .FillerOffsets([
        new FillerCellSpec(
          1,
          0,
          0,
          CollisionBoxes: cell.Collision,
          SelectionBoxes: cell.Selection,
          Controls: cell.Controls,
          Doors: cell.Doors
        )
        {
          Reaches = reaches,
        },
      ])
      .Attribute("controls", table);
    if (principal != null)
    {
      var row = new JObject();
      principal.WriteTo(row);
      def.Attribute("principalCell", row);
    }
    return def;
  }

  private static string[] Unreached(ExBlockDef def) =>
    [
      .. ControlLaw
        .Run(BlockLaws.Stand([def], Exlib, _ => { }), "test")
        .Findings.Where(f => f.Contains("cannot be reached")),
    ];

  private static CellBoxes Recessed(bool hull)
  {
    var lever = new ControlBox("lever", Lever);
    Cuboidf[] frame = [FrameLeft, FrameRight];
    return hull
      ? new CellBoxes(
        frame,
        [new Cuboidf(0f, 0f, 0.5f, 1f, 1f, 1f), lever.Box],
        [lever]
      )
      : new CellBoxes(frame, null, [lever]);
  }

  // Fails when the reach check is dropped from the control law.
  [Fact]
  [PlantedDefect(typeof(ControlLaw), nameof(ControlLaw.Run))]
  public void A_control_behind_a_body_hull_is_named_with_the_box_that_hides_it()
  {
    string[] found = Unreached(
      Machine("hulled", Recessed(true), Table(("lever", "valve", 0)))
    );

    Assert.Equal(8, found.Length);
    Assert.All(
      found,
      f =>
      {
        Assert.Contains("control lever in (1, 0, 0)", f);
        Assert.Contains("cannot be reached in state", f);
        Assert.Contains("body in (1, 0, 0) [1, 0, 0.5 - 2, 1, 1]", f);
      }
    );
  }

  // Fails when Compose selects the one hull over the collision of a cell with controls again.
  [Fact]
  public void A_control_between_per_box_body_selections_is_reached()
  {
    Assert.Empty(
      Unreached(
        Machine("framed", Recessed(false), Table(("lever", "valve", 0)))
      )
    );
  }

  // Fails when only the first of the six faces is looked at.
  [Fact]
  public void A_control_reachable_from_one_face_only_is_reached()
  {
    var dial = new ControlBox(
      "dial",
      new Cuboidf(0.2f, 0.5f, 0.2f, 0.5f, 1f, 0.8f)
    );
    var cell = new CellBoxes([Slab, Wall], null, [dial]);

    Assert.Empty(
      Unreached(Machine("walled", cell, Table(("dial", "valve", 0))))
    );
  }

  // Fails when the open leaf's state is not composed, or when a state other than placed is skipped.
  [Fact]
  public void A_door_leaf_hidden_only_when_open_is_named_in_that_state()
  {
    var cover = new ControlBox(
      "cover",
      new Cuboidf(0f, 0.5f, 0f, 1f, 1f, 0.5f)
    );
    var hatch = new DoorLeaf(
      "hatch",
      [new Cuboidf(0.2f, 0.5f, 0.6f, 0.8f, 1f, 0.9f)],
      [new Cuboidf(0.2f, 0.6f, 0.1f, 0.8f, 0.9f, 0.4f)],
      [],
      false
    );
    var cell = new CellBoxes([Slab], null, [cover], [hatch]);

    string[] found = Unreached(
      Machine(
        "hatched",
        cell,
        Table(("cover", "valve", 0), ("hatch", "door", 0))
      )
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control hatch", f));
    Assert.All(found, f => Assert.DoesNotContain("state placed", f));
    Assert.Contains(found, f => f.Contains("state hatch open"));
  }

  // Fails when a control hidden at placement is composed in the placed state, or hidden in the built states.
  [Fact]
  public void A_staged_control_is_cast_at_only_in_the_built_states()
  {
    var cover = new ControlBox("cover", new Cuboidf(0f, 0.5f, 0f, 1f, 1f, 1f));
    var inner = new ControlBox(
      "inner",
      new Cuboidf(0.4f, 0.6f, 0.4f, 0.6f, 0.8f, 0.6f)
    );
    var cell = new CellBoxes([Slab], null, [cover, inner]);

    string[] found = Unreached(
      Machine(
        "staged",
        cell,
        Table(("cover", "valve", 0), ("inner", "valve", 1))
      )
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control inner", f));
    Assert.All(found, f => Assert.DoesNotContain("state placed", f));
    Assert.Contains(found, f => f.Contains("state all open"));
  }

  // Fails when a staged control is hidden in the built states and so no longer blocks the control behind it.
  [Fact]
  public void A_staged_control_blocks_the_control_behind_it_in_the_built_states()
  {
    var cover = new ControlBox("cover", new Cuboidf(0f, 0.5f, 0f, 1f, 1f, 1f));
    var inner = new ControlBox(
      "inner",
      new Cuboidf(0.4f, 0.6f, 0.4f, 0.6f, 0.8f, 0.6f)
    );
    var cell = new CellBoxes([Slab], null, [cover, inner]);

    string[] found = Unreached(
      Machine(
        "stagedcover",
        cell,
        Table(("cover", "valve", 1), ("inner", "valve", 0))
      )
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control inner", f));
    Assert.All(found, f => Assert.Contains("cover in (1, 0, 0)", f));
    Assert.All(found, f => Assert.DoesNotContain("state placed", f));
  }

  // Fails when one control's box lies over another's and the check does not name it.
  [Fact]
  public void A_control_enclosed_by_another_controls_box_is_named()
  {
    var cover = new ControlBox("cover", new Cuboidf(0f, 0.5f, 0f, 1f, 1f, 1f));
    var inner = new ControlBox(
      "inner",
      new Cuboidf(0.4f, 0.6f, 0.4f, 0.6f, 0.8f, 0.6f)
    );
    var cell = new CellBoxes([Slab], null, [cover, inner]);

    string[] found = Unreached(
      Machine(
        "enclosed",
        cell,
        Table(("cover", "valve", 0), ("inner", "valve", 0))
      )
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control inner", f));
    Assert.All(found, f => Assert.Contains("cover in (1, 0, 0)", f));
  }

  // Fails when a cell's boxes are not moved to its offset before the looks are cast.
  [Fact]
  public void A_control_in_a_filler_cell_is_reached_past_a_wide_box_of_the_principal_cell()
  {
    var cover = new ControlBox(
      "cover",
      new Cuboidf(0.5f, 0.5f, 0.2f, 2f, 1f, 0.8f)
    );
    var inner = new ControlBox(
      "inner",
      new Cuboidf(0.2f, 0.6f, 0.4f, 0.5f, 0.9f, 0.6f)
    );
    var principal = new CellBoxes([Slab], null, [cover]);
    var cell = new CellBoxes([Slab], null, [inner]);

    Assert.Empty(
      Unreached(
        Machine(
          "spanned",
          cell,
          Table(("cover", "valve", 0), ("inner", "valve", 0)),
          principal
        )
      )
    );
  }

  // Fails when a control with a clear face is named.
  [Fact]
  public void A_control_flush_with_nothing_in_front_is_reached()
  {
    var dial = new ControlBox(
      "dial",
      new Cuboidf(0.25f, 0.5f, 0.25f, 0.75f, 1f, 0.75f)
    );
    var cell = new CellBoxes([Slab], [Slab, dial.Box], [dial]);

    Assert.Empty(
      Unreached(Machine("clear", cell, Table(("dial", "valve", 0))))
    );
  }

  // Fails when a ray is tried against every box of the block, not only the boxes of the cell it is in.
  [Fact]
  public void A_control_hanging_out_of_its_cell_behind_another_cells_body_is_named()
  {
    var knob = new ControlBox(
      "knob",
      new Cuboidf(-1.8f, 0.3f, 0.2f, -1.2f, 0.7f, 0.8f)
    );
    var cell = new CellBoxes(null, null, [knob]);
    var principal = new CellBoxes([new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)]);

    string[] found = Unreached(
      Machine("hanging", cell, Table(("knob", "valve", 0)), principal)
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control knob in (1, 0, 0)", f));
    Assert.All(found, f => Assert.Contains("body in principal", f));
  }

  // Fails when a reach box is tried in the cell that carries it, not in the free cell it stands in.
  [Fact]
  public void A_control_carried_over_a_free_cell_is_reached_through_that_cell()
  {
    var wheel = new ControlBox(
      "wheel",
      new Cuboidf(0.2f, 0.3f, 0.3f, 0.8f, 0.7f, 0.7f)
    );
    var cap = new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f);
    var principal = new CellBoxes([cap], null, null)
    {
      Reaches =
      [
        new CellReach(new Vec3i(2, 0, 0), new CellBoxes([], null, [wheel])),
      ],
    };
    var cell = new CellBoxes([cap]);

    Assert.Empty(
      Unreached(
        Machine(
          "carried",
          cell,
          Table(("wheel", "valve", 0)),
          principal,
          [new CellReach(new Vec3i(2, 0, 0), new CellBoxes([cap]))]
        )
      )
    );
  }

  private static readonly Cuboidf Cube = new(0f, 0f, 0f, 1f, 1f, 1f);

  private static string[] Doored(string code, Cuboidf shut, Cuboidf open)
  {
    var hatch = new DoorLeaf("hatch", [shut], [open], [], false);
    var lever = new ControlBox(
      "lever",
      new Cuboidf(0.3f, 0.3f, 0.3f, 0.7f, 0.7f, 0.7f)
    );
    return Unreached(
      Machine(
        code,
        new CellBoxes([], null, [lever], [hatch]),
        Table(("lever", "valve", 0), ("hatch", "door", 0))
      )
    );
  }

  // Fails when a look stops at the box it is aimed at and does not go on into the cell that carries it.
  [Fact]
  public void An_open_leaf_over_the_next_cell_is_reached_through_it()
  {
    var hatch = new DoorLeaf(
      "hatch",
      [],
      [new Cuboidf(1f, 0.5f, 0f, 1.2f, 1.5f, 1f)],
      [],
      false
    );

    Assert.Empty(
      Unreached(
        Machine(
          "leafed",
          new CellBoxes([Cube], null, null, [hatch]),
          Table(("hatch", "door", 0))
        )
      )
    );
  }

  // Fails when a control behind a shut door is named though the open door bares it.
  [Fact]
  public void A_control_behind_a_shut_door_is_judged_with_the_door_open() =>
    Assert.Empty(
      Doored("bared", Cube, new Cuboidf(1f, 0f, 0f, 1.1f, 1f, 0.1f))
    );

  // Fails when a shut door alone excuses the control behind it.
  [Fact]
  public void A_control_the_open_door_still_covers_is_named()
  {
    string[] found = Doored("covered", Cube, Cube);

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control lever", f));
  }

  // Fails when a look from under the ground the player stands on counts.
  [Fact]
  public void A_control_open_to_the_ground_only_is_named()
  {
    var lever = new ControlBox(
      "lever",
      new Cuboidf(0.3f, 0f, 0.3f, 0.7f, 0.2f, 0.7f)
    );
    Cuboidf[] shell =
    [
      new(0f, 0.2f, 0f, 1f, 1f, 1f),
      new(0f, 0f, 0f, 0.3f, 0.2f, 1f),
      new(0.7f, 0f, 0f, 1f, 0.2f, 1f),
      new(0.3f, 0f, 0f, 0.7f, 0.2f, 0.3f),
      new(0.3f, 0f, 0.7f, 0.7f, 0.2f, 1f),
    ];

    string[] found = Unreached(
      Machine(
        "grounded",
        new CellBoxes(shell, null, [lever]),
        Table(("lever", "valve", 0))
      )
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control lever", f));
  }

  private static string[] Slit(string code, float width)
  {
    var lever = new ControlBox(
      "lever",
      new Cuboidf(0.45f, 0.1f, 0.4f, 0.85f, 0.9f, 0.6f)
    );
    float low = 0.5f - width / 2,
      high = 0.5f + width / 2;
    Cuboidf[] shell =
    [
      new(0f, 0f, 0.6f, 1f, 1f, 1f),
      new(0f, 0f, 0f, low, 1f, 0.4f),
      new(high, 0f, 0f, 1f, 1f, 0.4f),
      new(0f, 0f, 0.4f, 0.45f, 1f, 0.6f),
      new(0.85f, 0f, 0.4f, 1f, 1f, 0.6f),
      new(0f, 0.9f, 0.4f, 1f, 1f, 0.6f),
    ];
    return Unreached(
      Machine(
        code,
        new CellBoxes(shell, null, [lever]),
        Table(("lever", "valve", 0))
      )
    );
  }

  // Fails when a look that meets the control through a crack counts with the aims beside it off.
  [Fact]
  public void A_control_seen_through_a_crack_is_named() =>
    Assert.NotEmpty(Slit("cracked", 0.03f));

  // Fails when the looks beside an aim are spread wider than a window.
  [Fact]
  public void A_control_seen_through_a_window_is_reached() =>
    Assert.Empty(Slit("windowed", 0.5f));

  // Fails when a part is asked to be met at each of its boxes, or not at all.
  [Fact]
  public void A_part_is_named_once_and_only_when_no_look_meets_any_of_its_boxes()
  {
    var buried = new ControlBox(
      "frame",
      new Cuboidf(0.4f, 0.4f, 0.4f, 0.6f, 0.6f, 0.6f)
    );
    var bare = new ControlBox(
      "frame",
      new Cuboidf(0.2f, 1f, 0.2f, 0.8f, 1.2f, 0.8f)
    );
    JArray table = Table(("frame", "part", 0));

    Assert.Empty(
      Unreached(
        Machine("half", new CellBoxes([Cube], null, [buried, bare]), table)
      )
    );
    string[] found = Unreached(
      Machine("whole", new CellBoxes([Cube], null, [buried]), table)
    );
    Assert.Equal(4, found.Length);
    Assert.All(
      found,
      f => Assert.Contains("cannot be reached in any state", f)
    );
  }
}
#endif
