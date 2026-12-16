#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The box purpose law against small machines that each break one rule of what a box is
/// for, or keep to it at the rule's edge.</summary>
public class BoxPurposeLawTests
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly Cuboidf Slab = new(0f, 0f, 0f, 1f, 0.5f, 1f);
  private static readonly Cuboidf[] Knobs =
  [
    new(0f, 0.5f, 0f, 0.2f, 1f, 0.2f),
    new(0.8f, 0.5f, 0.8f, 1f, 1f, 1f),
  ];

  private static Cuboidf Full() => new(0f, 0f, 0f, 1f, 1f, 1f);

  private static Cuboidf[] Slices(int count) =>
    [
      .. Enumerable
        .Range(0, count)
        .Select(i => new Cuboidf(0f, i / 8f, 0f, 1f, (i + 1) / 8f, 1f)),
    ];

  private static void Prepare(TestWorld world)
  {
    world.RegisterClass("test-purposeboard", typeof(Board));
    world.RegisterClass("test-purposeentity", typeof(Plain));
    world.RegisterClass("test-purposedistant", typeof(Distant));
  }

  private static BlockLaws.Law Run(params ExBlockDef[] defs) =>
    BoxPurposeLaw.Run(BlockLaws.Stand(defs, Exlib, Prepare), "test");

  private static JArray Table(params (string Id, string Kind)[] rows) =>
    new(
      rows.Select(r => new JObject
      {
        ["id"] = r.Id,
        ["kind"] = r.Kind,
        ["alsoIds"] = new JArray(),
        ["stage"] = 0,
      })
    );

  private static JObject Row(CellBoxes cell)
  {
    var row = new JObject();
    cell.WriteTo(row);
    return row;
  }

  /// <summary>A two-cell machine of exlib's own megastructure class whose principal cell holds
  /// <paramref name="principal"/>, beside a cell holding <paramref name="next"/>, or none.</summary>
  private static ExBlockDef Frame(
    string code,
    CellBoxes principal,
    JArray table,
    CellBoxes? next = null,
    string @class = "ExFilledMegastructure"
  ) =>
    ExBlockDef
      .Create("test", code)
      .Class(@class)
      .SideVariant()
      .FillerOffsets([
        next == null
          ? new FillerCellSpec(1, 0, 0)
          : new FillerCellSpec(
            1,
            0,
            0,
            CollisionBoxes: next.Collision,
            SelectionBoxes: next.Selection,
            Controls: next.Controls
          ),
      ])
      .Attribute("controls", table)
      .Attribute("principalCell", Row(principal));

  /// <summary>A machine whose controls take an empty-hand click (<paramref name="acts"/>), a click
  /// with the stack their help line shows (<paramref name="takes"/>), or give block info of their
  /// own (<paramref name="tells"/>); its principal cell is a slab with one knob box per control,
  /// unless <paramref name="principal"/> is given.</summary>
  private static ExBlockDef Machine(
    string code,
    (string Id, string Kind)[] controls,
    string[] acts,
    string[] takes,
    string[] tells,
    CellBoxes? principal = null
  )
  {
    Cuboidf[] knobs = [.. controls.Select((c, i) => Knobs[i].Clone())];
    principal ??= new CellBoxes(
      [Slab],
      [Slab, .. knobs],
      [.. controls.Select((c, i) => new ControlBox(c.Id, knobs[i]))]
    );
    return ExBlockDef
      .Create("test", code)
      .Class("test-purposeboard")
      .EntityClass("test-purposeentity")
      .SideVariant()
      .FillerOffsets([new FillerCellSpec(1, 0, 0)])
      .Attribute("controls", Table(controls))
      .Attribute("principalCell", Row(principal))
      .Attribute("acts", new JArray(acts))
      .Attribute("takes", new JArray(takes))
      .Attribute("tells", new JArray(tells));
  }

  private static bool Names(BlockLaws.Law law, params string[] parts) =>
    law.Findings.Any(f => parts.All(f.Contains));

  #region Controls

  // Fails when the law stops judging a control's box for a click or info of its own.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_control_box_no_click_answers_with_no_info_of_its_own_is_named()
  {
    BlockLaws.Law law = Run(Machine("mute", [("crank", "hud")], [], [], []));

    string finding = Assert.Single(law.Findings);
    Assert.StartsWith("test:mute", finding, StringComparison.Ordinal);
    Assert.Contains("control crank in its cell", finding);
    Assert.Contains("no click answers", finding);
  }

  // Fails when info of its own does not count as a control box's purpose: the tally board is
  // named.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_tally_board_with_info_of_its_own_and_no_click_is_left_alone()
  {
    BlockLaws.Law law = Run(
      Machine("tally", [("board", "board")], [], [], ["board"])
    );

    Assert.Equal(1, law.Blocks);
    Assert.True(law.Cases > 0);
    Assert.Empty(law.Findings);
  }

  // Fails when the empty-hand click is not made, which names the lever, or the stacks the help
  // shows are not clicked, which names the slot.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void Controls_that_take_an_empty_hand_or_a_stack_their_help_shows_are_left_alone()
  {
    BlockLaws.Law law = Run(
      Machine(
        "worked",
        [("lever", "hud"), ("slot", "hud")],
        ["lever"],
        ["slot"],
        []
      )
    );

    Assert.Empty(law.Findings);
  }

  // Fails when an instrument is judged as a control: the gauge is named, the crank beside it is
  // the control that is.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void An_instrument_needs_no_click_and_no_info_of_its_own()
  {
    BlockLaws.Law law = Run(
      Machine("gauged", [("gauge", "instrument"), ("crank", "hud")], [], [], [])
    );

    string finding = Assert.Single(law.Findings);
    Assert.Contains("control crank", finding);
  }

  // Fails when only the first box of a control id is judged: the crank box in the next cell,
  // which no click answers, goes unnamed.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_control_box_in_a_second_cell_that_no_click_answers_is_named()
  {
    Cuboidf crank = new(0f, 0.5f, 0f, 0.2f, 1f, 0.2f);
    BlockLaws.Law law = Run(
      Frame(
        "distant",
        new CellBoxes([Slab], [Slab, crank], [new ControlBox("crank", crank)]),
        Table(("crank", "hud")),
        new CellBoxes(
          [Slab],
          [Slab, crank.Clone()],
          [new ControlBox("crank", crank.Clone())]
        ),
        "test-purposedistant"
      )
    );

    string finding = Assert.Single(law.Findings);
    Assert.Contains("control crank in", finding);
    Assert.Contains("no click answers", finding);
  }

  #endregion

  #region Parts

  // Fails when the law stops counting a part's boxes in a cell.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void Two_disjoint_boxes_of_one_part_in_a_cell_are_named()
  {
    Cuboidf west = new(0f, 0f, 0f, 0.25f, 0.5f, 1f);
    Cuboidf east = new(0.75f, 0f, 0f, 1f, 0.5f, 1f);
    BlockLaws.Law law = Run(
      Frame(
        "posts",
        new CellBoxes(
          [west.Clone(), east.Clone()],
          [west, east],
          [new ControlBox("frame", west), new ControlBox("frame", east)]
        ),
        Table(("frame", "part"))
      )
    );

    string finding = Assert.Single(law.Findings);
    Assert.StartsWith("test:posts", finding, StringComparison.Ordinal);
    Assert.Contains("part frame as 2 selection boxes in its cell", finding);
  }

  // Fails when a part's pieces cut around another id's box are named.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_part_box_cut_in_two_around_a_control_box_is_left_alone()
  {
    Cuboidf gauge = new(0.5f, 0.5f, 0f, 1f, 1f, 1f);
    Cuboidf beside = new(0f, 0f, 0f, 0.5f, 1f, 1f);
    Cuboidf below = new(0.5f, 0f, 0f, 1f, 0.5f, 1f);
    BlockLaws.Law law = Run(
      Frame(
        "cut",
        new CellBoxes(
          [Full()],
          [beside, below, gauge],
          [
            new ControlBox("frame", beside),
            new ControlBox("frame", below),
            new ControlBox("gauge", gauge),
          ]
        ),
        Table(("frame", "part"), ("gauge", "instrument"))
      )
    );

    Assert.DoesNotContain(law.Findings, f => f.Contains("part frame"));
  }

  // Fails when a piece with no cutter abutting it counts as cut: the posts and the gauge 0.3
  // clear of both, all on one floor plane, are named.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void Two_posts_of_a_part_with_an_instrument_clear_of_both_are_named()
  {
    Cuboidf west = new(0f, 0f, 0f, 0.1f, 0.5f, 1f);
    Cuboidf east = new(0.9f, 0f, 0f, 1f, 0.5f, 1f);
    Cuboidf gauge = new(0.4f, 0f, 0.4f, 0.6f, 0.3f, 0.6f);
    BlockLaws.Law law = Run(
      Frame(
        "clear",
        new CellBoxes(
          [Full()],
          [west, east, gauge],
          [
            new ControlBox("frame", west),
            new ControlBox("frame", east),
            new ControlBox("gauge", gauge),
          ]
        ),
        Table(("frame", "part"), ("gauge", "instrument"))
      )
    );

    Assert.Contains(
      law.Findings,
      f => f.Contains("part frame as 2 selection boxes")
    );
  }

  // Fails when the boxes of other cells are not read: the part cut around the gauge reaching in
  // from the principal's cell is named.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_part_cut_around_a_box_reaching_in_from_the_next_cell_is_left_alone()
  {
    Cuboidf body = new(0f, 0f, 0f, 1f, 0.5f, 1f);
    Cuboidf gauge = new(0.5f, 0.5f, 0f, 1.5f, 1f, 1f);
    Cuboidf below = new(0f, 0f, 0f, 0.5f, 0.5f, 1f);
    Cuboidf beside = new(0.5f, 0f, 0f, 1f, 1f, 1f);
    BlockLaws.Law law = Run(
      Frame(
        "reached",
        new CellBoxes(
          [Full()],
          [body, gauge],
          [new ControlBox("gauge", gauge)]
        ),
        Table(("frame", "part"), ("gauge", "instrument")),
        new CellBoxes(
          [Full()],
          [below, beside],
          [new ControlBox("frame", below), new ControlBox("frame", beside)]
        )
      )
    );

    Assert.Equal(1, law.Blocks);
    Assert.DoesNotContain(law.Findings, f => f.Contains("part frame"));
  }

  #endregion

  #region Boxes with no id

  // Fails when the law stops counting a cell's boxes with no id, or counts four as too many.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void Five_boxes_with_no_id_in_a_cell_with_no_door_are_named_and_four_are_not()
  {
    BlockLaws.Law law = Run(
      Frame("five", new CellBoxes(Slices(5), Slices(5)), Table()),
      Frame("four", new CellBoxes(Slices(4), Slices(4)), Table())
    );

    string finding = Assert.Single(law.Findings);
    Assert.StartsWith("test:five", finding, StringComparison.Ordinal);
    Assert.Contains(
      "5 selection boxes with no id in its cell, over its 4",
      finding
    );
  }

  // Fails when a door cell is held to four boxes with no id, which names the hatch's six, or to
  // more than its collision boxes, which lets the seven pass.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_door_cell_carries_as_many_boxes_with_no_id_as_its_collision_boxes()
  {
    static ExBlockDef Hatch(string code, int unnamed)
    {
      Cuboidf leaf = new(0f, unnamed / 8f, 0f, 1f, 1f, 0.1f);
      return Machine(
        code,
        [("hatch", "door")],
        ["hatch"],
        [],
        [],
        new CellBoxes(
          Slices(5),
          Slices(unnamed),
          null,
          [
            new DoorLeaf(
              "hatch",
              [leaf],
              [new Cuboidf(0f, unnamed / 8f, 0f, 0.1f, 1f, 1f)],
              [],
              false
            ),
          ]
        )
      );
    }

    BlockLaws.Law law = Run(Hatch("six", 6), Hatch("seven", 7));

    string finding = Assert.Single(
      law.Findings,
      f => f.Contains("selection boxes with no id", StringComparison.Ordinal)
    );
    Assert.StartsWith("test:seven", finding, StringComparison.Ordinal);
    Assert.Contains(
      "7 selection boxes with no id in its cell, over its 6",
      finding
    );
  }

  #endregion

  #region Collision under selection

  // Fails when the law stops looking for a collision box with no selection box over it.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_collision_box_under_no_selection_box_is_named()
  {
    BlockLaws.Law law = Run(Frame("bare", new CellBoxes([Slab], []), Table()));

    string finding = Assert.Single(law.Findings);
    Assert.StartsWith("test:bare", finding, StringComparison.Ordinal);
    Assert.Contains(
      "1 collision box(es) under no selection box in its cell",
      finding
    );
  }

  // Fails when a selection box reaching in from the next cell does not count over a collision box.
  [Fact]
  [PlantedDefect(typeof(BoxPurposeLaw), nameof(BoxPurposeLaw.Run))]
  public void A_collision_box_under_a_box_reaching_in_from_the_next_cell_is_left_alone()
  {
    BlockLaws.Law law = Run(
      Frame(
        "covered",
        new CellBoxes([Slab], []),
        Table(),
        new CellBoxes([Full()], [new Cuboidf(-0.5f, 0f, 0f, 1f, 1f, 1f)])
      )
    );

    Assert.Equal(1, law.Blocks);
    Assert.Empty(law.Findings);
  }

  #endregion

  private sealed class Plain : BlockEntity { }

  private sealed class Distant
    : BlockFilledMegastructure,
      IFillerInteractionTarget
  {
    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => true;

    public bool OnFillerInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) => clickedCell.Equals(principalSel.Position);

    public bool OnFillerInteractStep(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) => false;

    public void OnFillerInteractStop(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) { }

    public WorldInteraction[] GetFillerInteractionHelp(
      IWorldAccessor world,
      BlockSelection principalSel,
      IPlayer forPlayer,
      BlockPos clickedCell
    ) => [];
  }

  private sealed class Board : BlockFilledMegastructure
  {
    private bool Lists(string key, string? id) =>
      id != null && Attributes[key].AsArray<string>()?.Contains(id) == true;

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      string? id = blockSel.SelectionBoxId;
      return Lists("acts", id)
        || Lists("takes", id)
          && byPlayer.InventoryManager.ActiveHotbarSlot?.Itemstack != null;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(
      IWorldAccessor world,
      BlockSelection selection,
      IPlayer forPlayer
    ) =>
      Lists("takes", selection.SelectionBoxId)
        ?
        [
          new WorldInteraction
          {
            ActionLangCode = "test:feed",
            MouseButton = EnumMouseButton.Right,
            Itemstacks = [new ItemStack(this)],
          },
        ]
        : [];

    public override string GetPlacedBlockInfo(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer forPlayer
    ) =>
      base.GetPlacedBlockInfo(world, pos, forPlayer)
      + (
        Lists("tells", forPlayer.CurrentBlockSelection?.SelectionBoxId)
          ? "\nTally: 3"
          : ""
      );
  }
}
#endif
