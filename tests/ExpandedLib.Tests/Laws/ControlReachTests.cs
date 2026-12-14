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
/// the first box a ray at one of their faces meets.</summary>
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
    CellBoxes? principal = null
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
        ),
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

  // Fails when only the first of the six faces is cast at.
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

  // Fails when a cell's boxes are not moved to its offset before the rays are cast.
  [Fact]
  public void A_control_in_a_filler_cell_is_hidden_by_a_box_of_the_principal_cell()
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

    string[] found = Unreached(
      Machine(
        "spanned",
        cell,
        Table(("cover", "valve", 0), ("inner", "valve", 0)),
        principal
      )
    );

    Assert.NotEmpty(found);
    Assert.All(found, f => Assert.Contains("control inner in (1, 0, 0)", f));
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
}
#endif
