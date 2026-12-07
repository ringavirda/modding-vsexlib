using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Per-cell partial-fill boxes, which let a mega-block footprint cell be a slab or any other
/// shape, not just a full cube.</summary>
public class StructureFillerBoxesTests {
  #region Parsing

  [Fact]
  public void Cell_without_boxes_parses_as_a_full_cube_null() {
    var offsets = ReadOffsets(
      "[{ \"x\": 1, \"y\": 0, \"z\": 2, \"allowAttach\": true }]"
    );

    var off = Assert.Single(offsets);
    Assert.Equal(new Vec3i(1, 0, 2), off.Offset);
    Assert.True(off.AllowAttach);
    Assert.Null(off.CollisionBoxes);
  }

  [Fact]
  public void A_single_collisionBox_parses_to_one_box() {
    var offsets = ReadOffsets(
      "[{ \"x\": 0, \"y\": 1, \"z\": 0, \"collisionBox\": "
        + "{ \"x1\": 0, \"y1\": 0, \"z1\": 0, \"x2\": 1, \"y2\": 0.5, \"z2\": 1 } }]"
    );

    var boxes = Assert.Single(offsets).CollisionBoxes;
    Assert.NotNull(boxes);
    AssertBox(new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f), Assert.Single(boxes));
  }

  [Fact]
  public void A_collisionBoxes_array_parses_to_multiple_boxes() {
    var offsets = ReadOffsets(
      "[{ \"x\": 0, \"y\": 0, \"z\": 0, \"collisionBoxes\": ["
        + "{ \"x1\": 0, \"y1\": 0, \"z1\": 0, \"x2\": 1, \"y2\": 0.5, \"z2\": 1 },"
        + "{ \"x1\": 0, \"y1\": 0.5, \"z1\": 0, \"x2\": 0.5, \"y2\": 1, \"z2\": 1 }"
        + "] }]"
    );

    var boxes = Assert.Single(offsets).CollisionBoxes;
    Assert.NotNull(boxes);
    Assert.Equal(2, boxes.Length);
    AssertBox(new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f), boxes[0]);
    AssertBox(new Cuboidf(0f, 0.5f, 0f, 0.5f, 1f, 1f), boxes[1]);
  }

  [Fact]
  public void An_empty_collisionBoxes_array_reads_as_no_collision() {
    var offsets = ReadOffsets(
      "[{ \"x\": 0, \"y\": 0, \"z\": 0, \"collisionBoxes\": [] }]"
    );
    Assert.Empty(Assert.Single(offsets).CollisionBoxes!);
  }

  #endregion

  #region Rotation

  [Fact]
  public void Boxes_are_unchanged_at_angle_0() {
    var cell = Assert.Single(FootprintAt(0));
    AssertBox(
      new Cuboidf(0f, 0f, 0f, 0.5f, 1f, 1f),
      Assert.Single(cell.CollisionBoxes!)
    );
  }

  [Fact]
  public void Boxes_mirror_across_the_cell_centre_at_angle_180() {
    var cell = Assert.Single(FootprintAt(180));
    AssertBox(
      new Cuboidf(0.5f, 0f, 0f, 1f, 1f, 1f),
      Assert.Single(cell.CollisionBoxes!)
    );
  }

  [Theory]
  [InlineData(0)]
  [InlineData(90)]
  [InlineData(180)]
  [InlineData(270)]
  public void Rotation_preserves_box_count_and_vertical_extent(int angle) {
    // Rotation is horizontal only.
    var box = Assert.Single(Assert.Single(FootprintAt(angle)).CollisionBoxes!);
    Assert.Equal(0f, box.Y1, 4);
    Assert.Equal(1f, box.Y2, 4);
  }

  [Fact]
  public void A_cell_without_boxes_resolves_to_null_boxes() {
    var host = new Host(Offsets("[{ \"x\": 1, \"y\": 0, \"z\": 0 }]"));
    var cell = Assert.Single(
      StructureFillers.FootprintCells(host, new BlockPos(0, 0, 0), 90)
    );
    Assert.Null(cell.CollisionBoxes);
  }

  #endregion

  #region Serialization

  [Fact]
  public void CollisionBoxes_round_trip_through_the_save_tree() {
    var be = new BlockEntityStructureFiller {
      Principal = new BlockPos(3, 4, 5),
      AllowAttach = true,
      CollisionBoxes =
      [
        new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f),
        new Cuboidf(0f, 0.5f, 0f, 0.5f, 1f, 1f),
      ],
    };

    var restored = RoundTrip(be);

    Assert.NotNull(restored.CollisionBoxes);
    Assert.Equal(2, restored.CollisionBoxes.Length);
    AssertBox(
      new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f),
      restored.CollisionBoxes[0]
    );
    AssertBox(
      new Cuboidf(0f, 0.5f, 0f, 0.5f, 1f, 1f),
      restored.CollisionBoxes[1]
    );
  }

  [Fact]
  public void A_full_cube_cell_keeps_null_boxes_across_the_tree() {
    var be = new BlockEntityStructureFiller {
      Principal = new BlockPos(1, 2, 3),
    };
    Assert.Null(RoundTrip(be).CollisionBoxes);
  }

  #endregion

  #region Block boxes

  [Fact]
  public void The_filler_block_returns_the_cells_partial_boxes() {
    Cuboidf[] partial = [new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f)];
    var block = new BlockStructureFiller();
    var pos = new BlockPos(0, 0, 0);
    var ba = AccessorWith(
      pos,
      new BlockEntityStructureFiller { CollisionBoxes = partial }
    );

    Assert.Same(partial, block.GetCollisionBoxes(ba, pos));
    Assert.Equal(partial, block.GetSelectionBoxes(ba, pos));
  }

  [Fact]
  public void The_filler_block_falls_back_to_its_own_boxes_when_a_cell_has_no_boxes() {
    var block = new BlockStructureFiller();
    var pos = new BlockPos(0, 0, 0);
    var emptyBe = AccessorWith(pos, new BlockEntityStructureFiller());
    var noBe = Substitute.For<IBlockAccessor>();

    Assert.Equal(
      block.GetCollisionBoxes(noBe, pos),
      block.GetCollisionBoxes(emptyBe, pos)
    );
    Assert.Equal(
      block.GetSelectionBoxes(noBe, pos),
      block.GetSelectionBoxes(emptyBe, pos)
    );
  }

  #endregion

  #region Attachment

  [Theory]
  [InlineData(false, false)]
  [InlineData(true, true)]
  public void A_cell_is_an_attachment_surface_only_when_it_opted_in(
    bool allowAttach,
    bool expected
  ) {
    var block = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    block.SideSolid = new SmallBoolArray(0x3F);
    block.CollisionBoxes = [Cuboidf.Default()];
    var pos = new BlockPos(0, 0, 0);
    var ba = AccessorWith(
      pos,
      new BlockEntityStructureFiller { AllowAttach = allowAttach }
    );

    Assert.Equal(
      expected,
      block.CanAttachBlockAt(ba, block, pos, BlockFacing.UP)
    );
  }

  [Fact]
  public void A_cell_without_a_block_entity_is_not_an_attachment_surface() {
    var block = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    block.SideSolid = new SmallBoolArray(0x3F);

    Assert.False(
      block.CanAttachBlockAt(
        Substitute.For<IBlockAccessor>(),
        block,
        new BlockPos(0, 0, 0),
        BlockFacing.UP
      )
    );
  }

  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void AllowAttach_round_trips_through_the_save_tree(bool allowAttach) {
    var restored = RoundTrip(
      new BlockEntityStructureFiller { AllowAttach = allowAttach }
    );

    Assert.Equal(allowAttach, restored.AllowAttach);
  }

  // Fails when the BE reads an absent attachFaces key as "".
  [Theory]
  [InlineData(null)]
  [InlineData("")]
  [InlineData("e")]
  public void AttachFaces_round_trips_through_the_save_tree(string? faces) {
    var restored = RoundTrip(
      new BlockEntityStructureFiller { AttachFaces = faces }
    );

    Assert.Equal(faces, restored.AttachFaces);
  }

  // Fails when CanAttachBlockAt ignores the face and tests AttachFaces != null.
  [Fact]
  public void CanAttachBlockAt_reads_the_face() {
    var block = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    block.SideSolid = new SmallBoolArray(0x3F);
    block.CollisionBoxes = [Cuboidf.Default()];
    var pos = new BlockPos(0, 0, 0);
    var ba = AccessorWith(
      pos,
      new BlockEntityStructureFiller { AttachFaces = "e" }
    );

    Assert.True(block.CanAttachBlockAt(ba, block, pos, BlockFacing.EAST));
    Assert.False(block.CanAttachBlockAt(ba, block, pos, BlockFacing.NORTH));
  }

  #endregion

  #region Orientation

  // Fails when FootprintCells skips RotateFaceLetters; the rows also pin u as unchanged and angle 0 as identity.
  [Theory]
  [InlineData(0, "neu")]
  [InlineData(90, "wnu")]
  [InlineData(180, "swu")]
  [InlineData(270, "esu")]
  public void FootprintCells_rotates_attach_letters(int angle, string expected) {
    var host = new Host(
      Offsets("[{ \"x\": 1, \"y\": 0, \"z\": 0, \"attachFaces\": \"neu\" }]")
    );

    var cell = Assert.Single(
      StructureFillers.FootprintCells(host, new BlockPos(10, 5, 10), angle)
    );

    Assert.Equal(expected, cell.AttachFaces);
  }

  [Fact]
  public void FootprintCells_leaves_absent_attach_faces_null() {
    var host = new Host(Offsets("[{ \"x\": 1, \"y\": 0, \"z\": 0 }]"));

    var cell = Assert.Single(
      StructureFillers.FootprintCells(host, new BlockPos(10, 5, 10), 90)
    );

    Assert.Null(cell.AttachFaces);
  }

  [Theory]
  [InlineData(0, 11, 12)]
  [InlineData(90, 12, 9)]
  [InlineData(180, 9, 8)]
  [InlineData(270, 8, 11)]
  public void Offsets_declared_in_the_north_frame_are_turned_by_the_angle(
    int angle,
    int expectedX,
    int expectedZ
  ) {
    var host = new Host(Offsets("[{ \"x\": 1, \"y\": 3, \"z\": 2 }]"));

    var cell = Assert.Single(
      StructureFillers.FootprintCells(host, new BlockPos(10, 5, 10), angle)
    );

    Assert.Equal(new BlockPos(expectedX, 8, expectedZ), cell.Pos);
  }

  #endregion

  #region Helpers

  private static JsonObject Offsets(string json) => new(JArray.Parse(json));

  private static System.Collections.Generic.List<FillerOffset> ReadOffsets(
    string json
  ) => StructureFillers.ReadOffsets(Offsets(json));

  /// <summary>Resolves a single low-x-half slab cell at the given angle. The north box is
  /// <c>(0,0,0 - 0.5,1,1)</c>.</summary>
  private static System.Collections.Generic.List<FillerCell> FootprintAt(
    int angle
  ) {
    var host = new Host(
      Offsets(
        "[{ \"x\": 1, \"y\": 0, \"z\": 0, \"collisionBox\": "
          + "{ \"x1\": 0, \"y1\": 0, \"z1\": 0, \"x2\": 0.5, \"y2\": 1, \"z2\": 1 } }]"
      )
    );
    return StructureFillers.FootprintCells(host, new BlockPos(0, 0, 0), angle);
  }

  private static BlockEntityStructureFiller RoundTrip(
    BlockEntityStructureFiller be
  ) {
    // base.ToTreeAttributes writes Pos/Block; the BE has to be sited like a placed one.
    var world = new TestWorld();
    var block = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    var pos = new BlockPos(1, 2, 3);
    be.Pos = pos;
    be.Block = block;

    var tree = new TreeAttribute();
    be.ToTreeAttributes(tree);

    var restored = new BlockEntityStructureFiller { Pos = pos, Block = block };
    restored.FromTreeAttributes(tree, world.World);
    return restored;
  }

  private static IBlockAccessor AccessorWith(
    BlockPos pos,
    BlockEntityStructureFiller be
  ) {
    var ba = Substitute.For<IBlockAccessor>();
    ba.GetBlockEntity(pos).Returns(be);
    return ba;
  }

  private static void AssertBox(
    Cuboidf expected,
    Cuboidf actual,
    int precision = 4
  ) {
    Assert.Equal(expected.X1, actual.X1, precision);
    Assert.Equal(expected.Y1, actual.Y1, precision);
    Assert.Equal(expected.Z1, actual.Z1, precision);
    Assert.Equal(expected.X2, actual.X2, precision);
    Assert.Equal(expected.Y2, actual.Y2, precision);
    Assert.Equal(expected.Z2, actual.Z2, precision);
  }

  private sealed class Host(JsonObject? offsets) : IFillerHost {
    public JsonObject? FillerOffsets { get; } = offsets;

    public int StructureAngle => 0;
  }

  #endregion
}
