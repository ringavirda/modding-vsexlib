using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A free-turn part stands at any of four turns about a named cell and still completes the layout; a
/// wanted block at another side is reported as turned, not missing.</summary>
public class MultiblockFreeTurnTests {
  private static ExBlockDef Def(bool free = true) =>
    ExBlockDef
      .Create("exlib", "testmega")
      .MultiblockLayout(s => {
        s.Origin(-1, -1)
          .Core('C')
          .Legend('C', "exlib:testmega*")
          .Legend('D', "exlib:testtop-n")
          .Legend('f', "exlib:testfill")
          .Layer(
            0,
            """
            f D f
            f C f
            f f f
            """
          );
        if (free)
          s.FreeTurn('D', 'C');
      });

  private static (
    TestWorld World,
    TestMegablock Machine,
    StructureRig Rig
  ) Stand(int angle, bool free = true, int anchorX = 12000) {
    var world = new TestWorld();
    var machine = new TestMegablock { Angle = angle };
    world.Place(
      new BlockPos(anchorX, 10, 0),
      TestBlocks.Configure(new Block(), "exlib:testmega-n", 1),
      machine
    );
    world.Attach(machine);
    return (
      world,
      machine,
      StructureRig.Around(world, machine, Def(free), angle)
    );
  }

  /// <summary>The world cell the part's drawn cell (0,0,-1) reaches at <paramref name="quarter"/> quarter turns.</summary>
  private static BlockPos TurnedCell(StructureRig rig, int quarter) {
    Vec3i at = ExOrientation.RotateOffset(0, 0, -1, quarter * 90);
    return rig.Cell(at.X, at.Y, at.Z);
  }

  private static Block Top(string side, int id = 91) =>
    TestBlocks.Configure(new Block(), $"exlib:testtop-{side}", id);

  [Theory]
  [InlineData(0, 0)]
  [InlineData(0, 1)]
  [InlineData(0, 2)]
  [InlineData(0, 3)]
  [InlineData(90, 0)]
  [InlineData(90, 1)]
  [InlineData(90, 2)]
  [InlineData(90, 3)]
  [InlineData(270, 1)]
  public void A_free_turn_part_at_each_turn_completes_the_layout(
    int angle,
    int quarter
  ) {
    var (_, machine, rig) = Stand(angle, anchorX: 11900 + angle * 10 + quarter);
    string side = ExOrientation.SideFromAngle(
      angle + quarter * 90,
      asLetter: true
    );

    rig.Occupy(TurnedCell(rig, quarter), Top(side));

    Assert.DoesNotContain(
      new AssetLocation("exlib:testtop-n"),
      Tally(machine).ByCode.Keys
    );
    Assert.Equal(0, rig.Raise().Missing);
  }

  [Fact]
  public void A_free_turn_part_facing_another_side_than_its_turn_is_refused() {
    var (_, machine, rig) = Stand(0, anchorX: 12100);

    rig.Occupy(TurnedCell(rig, 1), Top("n"));

    Assert.Equal(
      1,
      Tally(machine).ByCode[new AssetLocation("exlib:testtop-n")]
    );
  }

  [Fact]
  public void A_free_turn_part_standing_nowhere_leaves_its_cell_missing() {
    var (_, machine, _) = Stand(0, anchorX: 12200);

    BlockEntityMultiblockStructure.MissingTally tally = Tally(machine);

    Assert.Equal(1, tally.ByCode[new AssetLocation("exlib:testtop-n")]);
  }

  [Fact]
  public void A_part_with_no_free_turn_is_missing_where_it_is_turned_away() {
    var (_, machine, rig) = Stand(0, free: false, anchorX: 12300);

    rig.Occupy(TurnedCell(rig, 1), Top("w"));

    Assert.Equal(
      1,
      Tally(machine).ByCode[new AssetLocation("exlib:testtop-n")]
    );
  }

  [Fact]
  public void A_free_turn_part_with_stages_left_reads_unfinished_where_it_stands() {
    var (_, machine, rig) = Stand(0, anchorX: 12400);
    BlockPos at = TurnedCell(rig, 2);
    var entity = new TestPlainBlockEntity { Block = Top("s") };
    var rcc = new ExRightClickConstructable(entity);
    ReflectionHelpers.SetField(
      rcc,
      "rcc",
      new ExRightClickConstruction {
        Stages = [new ExConstructionStage(), new ExConstructionStage()],
        CurrentCompletedStage = 0,
      }
    );
    entity.Behaviors.Add(rcc);

    rig.Occupy(at, entity.Block, entity).Raise();

    var cells = new List<BlockEntityMultiblockStructure.MissingCell>();
    machine.IncompleteBlockCount(cells.Add);
    var cell = Assert.Single(cells);
    Assert.True(cell.Unfinished);
    Assert.Equal(at, cell.At);
  }

  [Theory]
  [InlineData(0, "e", "n")]
  [InlineData(90, "n", "w")]
  public void A_wanted_block_at_another_side_reads_turned_naming_the_side_wanted(
    int angle,
    string held,
    string wanted
  ) {
    var (_, machine, rig) = Stand(angle, free: false, anchorX: 12500 + angle);

    rig.Occupy(rig.Cell(0, 0, -1), Top(held)).Raise();

    BlockEntityMultiblockStructure.MissingTally tally = Tally(machine);
    var cell = Assert.Single(tally.Turned);
    Assert.Equal(wanted, cell.TurnedTo);
    Assert.Empty(tally.ByCode);
    Assert.Equal(1, tally.Count);
  }

  [Fact]
  public void A_block_that_is_not_the_wanted_one_at_any_side_is_still_missing() {
    var (_, machine, rig) = Stand(0, free: false, anchorX: 12700);

    rig.Occupy(
        rig.Cell(0, 0, -1),
        TestBlocks.Configure(new Block(), "exlib:testother-e", 92)
      )
      .Raise();

    BlockEntityMultiblockStructure.MissingTally tally = Tally(machine);
    Assert.Empty(tally.Turned);
    Assert.Equal(1, tally.ByCode[new AssetLocation("exlib:testtop-n")]);
  }

  [Fact]
  public void A_free_turn_cell_is_emitted_with_the_cell_it_turns_about() {
    var layout = Def().ToJson()["attributes"]!["multiblockFreeTurns"]!;

    var entry = Assert.Single(layout);
    Assert.Equal(0, (int)entry["aboutX"]!);
    Assert.Equal(0, (int)entry["aboutZ"]!);
    Assert.Equal(-1, (int)entry["z"]!);
  }

  [Fact]
  public void A_layout_with_no_free_turn_emits_no_attribute() {
    Assert.Null(
      Def(free: false).ToJson()["attributes"]?["multiblockFreeTurns"]
    );
  }

  [Fact]
  public void A_free_turn_about_a_glyph_the_drawing_never_uses_is_refused() {
    Assert.Throws<System.InvalidOperationException>(() =>
      ExBlockDef
        .Create("exlib", "probe", "nolegend")
        .MultiblockLayout(l =>
          l.Legend('M', "exlib:probe-*").FreeTurn('M', 'X').Layer(0, "M")
        )
    );
  }

  [Fact]
  public void A_free_turn_part_the_drawing_never_uses_is_refused() {
    Assert.Throws<System.InvalidOperationException>(() =>
      ExBlockDef
        .Create("exlib", "probe", "undrawn")
        .MultiblockLayout(l =>
          l.Legend('M', "exlib:probe-*")
            .Legend('P', "exlib:part-n")
            .FreeTurn('P', 'M')
            .Layer(0, "M")
        )
    );
  }

  [Fact]
  public void A_free_turn_about_a_glyph_drawn_twice_is_refused() {
    Assert.Throws<System.InvalidOperationException>(() =>
      ExBlockDef
        .Create("exlib", "probe", "twice")
        .MultiblockLayout(l =>
          l.Legend('M', "exlib:probe-*")
            .Legend('P', "exlib:part-n")
            .FreeTurn('P', 'M')
            .Layer(0, "M P M")
        )
    );
  }

  private static BlockEntityMultiblockStructure.MissingTally Tally(
    TestMegablock machine
  ) {
    return machine.TallyMissing(out _);
  }
}
