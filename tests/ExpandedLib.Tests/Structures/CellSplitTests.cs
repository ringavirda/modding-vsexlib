#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A selection box a cell gives that reaches past its faces, written by hand or given at runtime, is
/// hit in each cell it covers, whether that is another cell of the structure or a free one, and answers as the
/// cell that gives it.</summary>
[Collection(ExHarmonyCollection.Name)]
public class CellSplitTests
{
  private static HarmonyFixture Patched() =>
    new("exlibtest.cellsplit", typeof(FreeCellReach).Assembly);

  private static IWorldIntersectionSupplier Supplier(TestWorld world)
  {
    world.Air.SideSolid = new SmallBoolArray(0);
    var supplier = Substitute.For<IWorldIntersectionSupplier>();
    supplier.blockAccessor.Returns(world.Accessor);
    supplier
      .GetBlock(Arg.Any<BlockPos>())
      .Returns(call => world.Accessor.GetBlock(call.Arg<BlockPos>()));
    supplier
      .GetBlockIntersectionBoxes(Arg.Any<BlockPos>())
      .Returns(call =>
        world
          .Accessor.GetBlock(call.Arg<BlockPos>())
          .GetSelectionBoxes(world.Accessor, call.Arg<BlockPos>())
      );
    return supplier;
  }

  private static BlockSelection? Down(
    IWorldIntersectionSupplier supplier,
    BlockPos cell,
    double x = 0.5,
    double z = 0.5
  )
  {
    var from = new Vec3d(cell.X + x, cell.Y + 2.5, cell.Z + z);
    return new AABBIntersectionTest(supplier).GetSelectedBlock(
      from,
      from.AddCopy(0, -6, 0)
    );
  }

  // A look along -x at the middle of a cell's height 1.25, from three cells east.
  private static BlockSelection? Across(
    IWorldIntersectionSupplier supplier,
    BlockPos cell,
    double y = 1.25
  )
  {
    var from = new Vec3d(cell.X + 3.5, cell.Y + y, cell.Z + 0.5);
    return new AABBIntersectionTest(supplier).GetSelectedBlock(
      from,
      from.AddCopy(-6, 0, 0)
    );
  }

  #region Hand-written boxes

  private sealed class Capped : Block
  {
    public override Cuboidf[] GetSelectionBoxes(
      IBlockAccessor blockAccessor,
      BlockPos pos
    ) =>
      [
        new CuboidfWithId(new Cuboidf(0f, 0f, 0f, 1f, 1f, 1f)) { Id = "body" },
        new CuboidfWithId(new Cuboidf(0.25f, 0.75f, 0.25f, 0.75f, 1.5f, 0.75f))
        {
          Id = "head",
        },
      ];
  }

  // Fails when a hand-written box is hit only in its own cell, or when the part over a free cell is not served.
  [Fact]
  public void A_hand_written_box_is_hit_over_a_free_cell()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    BlockPos at = new(30000, 5, 0);
    world.Place(at, TestBlocks.Configure(new Capped(), "test:capped", 70));
    IWorldIntersectionSupplier supplier = Supplier(world);

    Assert.Null(Across(supplier, at));
    FreeCellReach.Refresh(world.Accessor, at);
    BlockSelection? over = Across(supplier, at);
    BlockSelection? clear = Across(supplier, at, 1.75);

    Assert.Equal(at, over?.Position);
    Assert.Equal("head", over?.SelectionBoxId);
    Assert.Equal(1, over?.SelectionBoxIndex);
    Assert.Equal(1.25, over!.HitPosition.Y, 4);
    Assert.Null(clear);
    FreeCellReach.Forget(at);
  }

  // Fails when a piece over a neighbouring structure cell is not served through its owner.
  [Fact]
  public void A_hand_written_box_is_hit_over_a_neighbour_structure_cell()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    BlockPos at = new(30100, 5, 0);
    world.Place(at, TestBlocks.Configure(new Capped(), "test:capped", 70));
    BlockPos above = at.UpCopy();
    world.PlaceFiller(above, null, at);
    world.Register(world.Filler);
    (
      (BlockEntityStructureFiller)world.Accessor.GetBlockEntity(above)!
    ).CollisionBoxes = [new Cuboidf(0f, 0f, 0f, 0.1f, 0.1f, 0.1f)];
    IWorldIntersectionSupplier supplier = Supplier(world);

    FreeCellReach.Refresh(world.Accessor, at);
    BlockSelection? over = Across(supplier, at);

    Assert.Equal(at, over?.Position);
    Assert.Equal("head", over?.SelectionBoxId);
    FreeCellReach.Forget(at);
  }

  // Fails when a box that lies inside its own cell is served over another cell.
  [Fact]
  public void A_box_inside_its_cell_is_not_served_elsewhere()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    BlockPos at = new(30200, 5, 0);
    world.Place(at, TestBlocks.Configure(new Capped(), "test:capped", 70));
    IWorldIntersectionSupplier supplier = Supplier(world);

    FreeCellReach.Refresh(world.Accessor, at);

    Assert.Empty(FreeCellReach.OwnersOf(at.AddCopy(1, 0, 0)));
    Assert.Empty(FreeCellReach.OwnersOf(at.DownCopy()));
    Assert.Empty(FreeCellReach.OwnersOf(at));
    Assert.Equal([at], FreeCellReach.OwnersOf(at.UpCopy()));
    FreeCellReach.Forget(at);
  }

  #endregion

  #region Runtime boxes

  private sealed class Bench : Block, IFillerHost
  {
    public JsonObject? FillerOffsets => Attributes?["fillerOffsets"];

    public override Cuboidf[] GetSelectionBoxes(
      IBlockAccessor blockAccessor,
      BlockPos pos
    ) => ControlBoxes.Selection(this, blockAccessor, pos) ?? [];
  }

  private sealed class Holder : BlockEntity, IControlBoxSource
  {
    public readonly List<Cuboidf> Boxes = [];

    public IReadOnlyList<Cuboidf> ControlBoxesOf(string controlId) =>
      controlId == "piece" ? Boxes : [];
  }

  private const string Whole =
    """ "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 1, "z2": 1 }]""";

  private static (Bench Block, Holder Entity, BlockPos Pos) Standing(
    TestWorld world,
    BlockPos pos,
    string? boxes = null
  )
  {
    Bench block = TestBlocks.Configure(new Bench(), "test:bench", 71);
    block.Attributes = new JsonObject(
      new JObject
      {
        ["fillerOffsets"] = JArray.Parse(
          $$"""[{ "x": 1, "y": 0, "z": 0, {{boxes ?? Whole}} }]"""
        ),
        ["principalCell"] = JObject.Parse(
          """{ "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 1, "z2": 1 }] }"""
        ),
      }
    );
    FieldInfo tables = typeof(BlockControls).GetField(
      "Tables",
      BindingFlags.NonPublic | BindingFlags.Static
    )!;
    (
      (ConditionalWeakTable<Block, IReadOnlyList<BlockControl>>)
        tables.GetValue(null)!
    ).AddOrUpdate(block, [new BlockControl("piece", "part", [])]);
    var entity = new Holder();
    world.Place(pos, block, entity);
    world.PlaceFiller(pos.AddCopy(1, 0, 0), null, pos);
    world.Register(world.Filler);
    return (block, entity, pos);
  }

  // Voxels of the north frame: x 24..40 spans the structure's second cell and the free cell east of it.
  private static readonly Cuboidf Piece = new(24f, 0f, 4f, 40f, 6f, 12f);

  // Fails when a runtime box is hit only in the cells the structure holds, or its owner is not the hit.
  [Fact]
  public void A_runtime_box_is_hit_over_a_free_cell_once_added()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    (Bench _, Holder entity, BlockPos pos) = Standing(world, new(30300, 5, 0));
    IWorldIntersectionSupplier supplier = Supplier(world);
    BlockPos free = pos.AddCopy(2, 0, 0);

    entity.Boxes.Add(Piece);
    FreeCellReach.Refresh(world.Accessor, pos);
    BlockSelection? over = Down(supplier, free, 0.1);

    Assert.Equal(pos, over?.Position);
    Assert.Equal("piece", over?.SelectionBoxId);
    Assert.Equal(0.375, over!.HitPosition.Y, 4);
    FreeCellReach.Forget(pos);
  }

  // Fails when a removed runtime box is still hit after the source called Refresh.
  [Fact]
  public void A_runtime_box_removed_is_not_hit()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    (Bench _, Holder entity, BlockPos pos) = Standing(world, new(30400, 5, 0));
    IWorldIntersectionSupplier supplier = Supplier(world);
    BlockPos free = pos.AddCopy(2, 0, 0);
    entity.Boxes.Add(Piece);
    FreeCellReach.Refresh(world.Accessor, pos);
    Assert.NotNull(Down(supplier, free, 0.1));

    entity.Boxes.Clear();
    FreeCellReach.Refresh(world.Accessor, pos);

    Assert.Null(Down(supplier, free, 0.1));
    Assert.Empty(FreeCellReach.OwnersOf(free));
    FreeCellReach.Forget(pos);
  }

  // Fails when Track leaves out the free cells a runtime box reaches into.
  [Fact]
  public void Track_indexes_the_cells_a_runtime_box_reaches_into()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    (Bench _, Holder entity, BlockPos pos) = Standing(world, new(30500, 5, 0));
    FreeCellReach.Forget(pos);
    entity.Boxes.Add(Piece);

    FreeCellReach.Track(world.Accessor, pos);

    Assert.Equal([pos], FreeCellReach.OwnersOf(pos.AddCopy(2, 0, 0)));
    Assert.Empty(FreeCellReach.OwnersOf(pos.AddCopy(1, 0, 0)));
    FreeCellReach.Forget(pos);
  }

  private const string Tall =
    """{ "x1": 0.25, "y1": 0, "z1": 0.25, "x2": 0.75, "y2": 1.5, "z2": 0.75 }""";

  // Fails when Refresh passes over a filler cell whose own boxes reach past it (mutant: CellBoxes.Overhang without
  // the kind of box the row names).
  [Theory]
  [InlineData($$""" "collisionBoxes": [{{Tall}}]""")]
  [InlineData($$"""{{Whole}}, "selectionBoxes": [{{Tall}}]""")]
  [InlineData(
    $$"""{{Whole}}, "controls": [{ "id": "piece", "box": {{Tall}} }]"""
  )]
  [InlineData(
    $$"""{{Whole}}, "doors": [{ "control": "piece", "shut": [{{Tall}}], "open": [] }]"""
  )]
  public void Refresh_indexes_a_filler_box_that_reaches_past_its_cell(
    string boxes
  )
  {
    using var world = new TestWorld();
    (Bench _, _, BlockPos pos) = Standing(world, new(30700, 5, 0), boxes);
    BlockPos second = pos.AddCopy(1, 0, 0);

    FreeCellReach.Refresh(world.Accessor, pos);

    Assert.Equal([second], FreeCellReach.OwnersOf(second.UpCopy()));
    FreeCellReach.Forget(pos);
  }

  // Fails when an open leaf that reaches past its filler's cell is not counted (mutant: CellBoxes.Overhang without
  // DoorLeaf.Open).
  [Fact]
  public void A_door_whose_open_leaf_reaches_past_its_cell_overhangs()
  {
    Cuboidf[] inside = [new(0f, 0f, 0f, 1f, 1f, 0.1f)];
    Cuboidf[] past = [new(0f, 0f, 0f, 0.1f, 1f, 1.5f)];

    Assert.True(
      new CellBoxes(
        Doors: [new DoorLeaf("door", inside, past, [], true)]
      ).Overhang
    );
    Assert.False(
      new CellBoxes(
        Doors: [new DoorLeaf("door", inside, inside, [], true)]
      ).Overhang
    );
  }

  // Fails when Refresh passes over a block that stands in a row's cell in place of its filler (mutant: the block is
  // not asked for).
  [Fact]
  public void Refresh_reads_the_boxes_of_a_block_standing_in_a_filler_cell()
  {
    using var world = new TestWorld();
    (Bench _, _, BlockPos pos) = Standing(world, new(30800, 5, 0));
    BlockPos second = pos.AddCopy(1, 0, 0);
    world.Place(second, TestBlocks.Configure(new Capped(), "test:capped", 70));

    FreeCellReach.Refresh(world.Accessor, pos);

    Assert.Equal([second], FreeCellReach.OwnersOf(second.UpCopy()));
    FreeCellReach.Forget(pos);
  }

  // Fails when Refresh reads the boxes of a filler whose row keeps to its cell (mutant: every row cell is read).
  [Fact]
  public void Refresh_does_not_read_a_filler_that_keeps_to_its_cell()
  {
    using var world = new TestWorld();
    (Bench _, _, BlockPos pos) = Standing(world, new(30900, 5, 0));
    BlockPos second = pos.AddCopy(1, 0, 0);
    world.Accessor.ClearReceivedCalls();

    FreeCellReach.Refresh(world.Accessor, pos);

    world.Accessor.DidNotReceive().GetBlockEntity(second);
    FreeCellReach.Forget(pos);
  }

  // Fails when the part of a runtime box over the structure's own cell is also given to the reach, so that
  // cell would answer it twice, or is not given to its cell.
  [Fact]
  public void A_runtime_box_keeps_its_own_cells_part_in_that_cell()
  {
    using var fixture = Patched();
    using var world = new TestWorld();
    (Bench block, Holder entity, BlockPos pos) = Standing(
      world,
      new(30600, 5, 0)
    );
    entity.Boxes.Add(Piece);
    BlockPos second = pos.AddCopy(1, 0, 0);

    Cuboidf[] principal = block.GetSelectionBoxes(world.Accessor, pos);
    Cuboidf[] filler = world
      .Accessor.GetBlock(second)
      .GetSelectionBoxes(world.Accessor, second);

    ReachBox reach = Assert.Single(principal.OfType<ReachBox>());
    Assert.Equal(new Vec3i(2, 0, 0), reach.Reach);
    Assert.Equal("piece", reach.Id);
    CuboidfWithId part = Assert.Single(
      filler.OfType<CuboidfWithId>(),
      b => b.Id == "piece"
    );
    Assert.Equal(0.5f, part.X1, 4);
    Assert.Equal(1f, part.X2, 4);
  }

  #endregion
}
#endif
