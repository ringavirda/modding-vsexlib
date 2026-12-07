using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A cell that names no selection boxes selects one box over its collision and shut door leaves.</summary>
public class SelectionDefaultTests {
  private static readonly Cuboidf[] Pieces =
  [
    new(0f, 0f, 0f, 0.5f, 0.25f, 0.5f),
    new(0.25f, 0f, 0.25f, 1f, 0.5f, 0.75f),
    new(0f, 0.25f, 0.5f, 0.5f, 0.75f, 1f),
  ];

  private static readonly Cuboidf PiecesBounds = new(0f, 0f, 0f, 1f, 0.75f, 1f);

  private static ControlState Shown(string id) => ControlState.Shown;

  // Fails when the default selects every collision piece again.
  [Fact]
  public void Three_collision_boxes_select_as_their_bounds() {
    var (_, selection) = ControlBoxes.Compose(
      new CellBoxes(Collision: Pieces),
      Shown
    );

    AssertBox(PiecesBounds, Assert.Single(selection));
  }

  // Fails when the default selects the body without checking it is empty.
  [Fact]
  public void A_cell_without_collision_or_leaves_selects_nothing() {
    var (collision, selection) = ControlBoxes.Compose(
      new CellBoxes(Collision: []),
      Shown
    );

    Assert.Empty(collision);
    Assert.Empty(selection);
  }

  // Fails when the shut leaves are left out of the bounds.
  [Fact]
  public void Shut_door_leaves_widen_the_box_whatever_the_door_state() {
    var door = new DoorLeaf(
      "gate",
      Shut: [new Cuboidf(0f, 0f, 0.75f, 1f, 1f, 1f)],
      Open: [new Cuboidf(0.9f, 0f, 0f, 1f, 1f, 1f)],
      Opening: [],
      OpenCollides: false
    );
    var boxes = new CellBoxes(
      Collision: [new Cuboidf(0f, 0f, 0f, 0.5f, 0.5f, 0.5f)],
      Doors: [door]
    );

    var (_, shut) = ControlBoxes.Compose(boxes, Shown);
    var (_, open) = ControlBoxes.Compose(boxes, id => ControlState.Open);

    AssertBox(new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f), shut[^1]);
    AssertBox(new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f), open[^1]);
  }

  // Fails when the full cube is not the default body of a cell with no collision key.
  [Fact]
  public void A_cell_with_no_collision_key_selects_the_full_cube() {
    var (_, selection) = ControlBoxes.Compose(new CellBoxes(), Shown);

    AssertBox(new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f), Assert.Single(selection));
  }

  // Fails when the row-less fallback returns the saved collision pieces one by one.
  [Fact]
  public void A_row_less_filler_selects_the_bounds_of_its_collision() {
    var filler = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    var accessor = Substitute.For<IBlockAccessor>();
    var pos = new BlockPos(3, 4, 5);
    accessor
      .GetBlockEntity(pos)
      .Returns(
        new BlockEntityStructureFiller {
          Pos = pos,
          Block = filler,
          CollisionBoxes = [.. Pieces],
        }
      );

    Cuboidf[] selection = filler.GetSelectionBoxes(accessor, pos);

    AssertBox(PiecesBounds, Assert.Single(selection));
  }

  private static void AssertBox(Cuboidf expected, Cuboidf actual) {
    Assert.Equal(expected.X1, actual.X1, 4);
    Assert.Equal(expected.Y1, actual.Y1, 4);
    Assert.Equal(expected.Z1, actual.Z1, 4);
    Assert.Equal(expected.X2, actual.X2, 4);
    Assert.Equal(expected.Y2, actual.Y2, 4);
    Assert.Equal(expected.Z2, actual.Z2, 4);
  }
}
