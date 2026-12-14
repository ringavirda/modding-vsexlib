using ExpandedLib.Structures;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Which faces of a structure filler cell are solid, from the collision boxes the cell has.</summary>
public class FillerFacesTests {
  private static readonly BlockPos Pos = new(0, 0, 0);

  private static Cuboidf Box(
    float x1,
    float y1,
    float z1,
    float x2,
    float y2,
    float z2
  ) => new(x1, y1, z1, x2, y2, z2);

  [Fact]
  public void A_full_cube_is_solid_on_every_face() {
    var boxes = new[] { Box(0, 0, 0, 1, 1, 1) };

    foreach (BlockFacing face in BlockFacing.ALLFACES)
      Assert.True(FillerFaces.Covers(boxes, face));
  }

  [Fact]
  public void A_cell_with_no_collision_box_has_no_solid_face() {
    Assert.False(FillerFaces.Covers(null, BlockFacing.UP));
    Assert.False(FillerFaces.Covers([], BlockFacing.UP));
  }

  // Fails when any box touching the face counts as covering it.
  [Fact]
  public void A_box_covering_half_a_face_is_not_solid_on_it() {
    var boxes = new[] { Box(0, 0, 0, 0.5f, 1, 1) };

    Assert.False(FillerFaces.Covers(boxes, BlockFacing.UP));
    Assert.False(FillerFaces.Covers(boxes, BlockFacing.NORTH));
    Assert.True(FillerFaces.Covers(boxes, BlockFacing.WEST));
  }

  [Fact]
  public void A_face_is_solid_only_on_the_side_a_box_reaches() {
    var boxes = new[] { Box(0, 0, 0, 1, 0.5f, 1) };

    Assert.True(FillerFaces.Covers(boxes, BlockFacing.DOWN));
    Assert.False(FillerFaces.Covers(boxes, BlockFacing.UP));
    Assert.False(FillerFaces.Covers(boxes, BlockFacing.NORTH));
  }

  [Fact]
  public void Boxes_that_together_cover_the_face_are_solid_on_it() {
    var boxes = new[] { Box(0, 0, 0, 0.5f, 1, 1), Box(0.5f, 0, 0, 1, 1, 1) };

    Assert.True(FillerFaces.Covers(boxes, BlockFacing.UP));
  }

  [Fact]
  public void A_gap_wider_than_a_sixty_fourth_leaves_the_face_open() {
    var boxes = new[] { Box(0, 0, 0, 0.4f, 1, 1), Box(0.6f, 0, 0, 1, 1, 1) };

    Assert.False(FillerFaces.Covers(boxes, BlockFacing.UP));
  }

  [Fact]
  public void A_box_lying_in_the_next_cell_does_not_make_the_face_solid() {
    var boxes = new[] { Box(0, 0, 0, 1, 0.5f, 1), Box(1, 0, 0, 2, 1, 1) };

    Assert.False(FillerFaces.Covers(boxes, BlockFacing.EAST));
    Assert.True(FillerFaces.Covers(boxes, BlockFacing.DOWN));
  }

  [Fact]
  public void A_filler_answers_from_its_collision_boxes() {
    var filler = Filler(Box(0, 0, 0, 1, 0.5f, 1));
    var ba = Substitute.For<IBlockAccessor>();
    ba.GetBlock(Pos).Returns(filler);

    Assert.True(FillerFaces.Solid(ba, Pos, BlockFacing.DOWN));
    Assert.False(FillerFaces.Solid(ba, Pos, BlockFacing.UP));
  }

  [Fact]
  public void A_block_that_is_not_a_filler_answers_its_own_SideSolid() {
    Block stone = TestBlocks.Configure(new Block(), "game:rock-granite", 3);
    stone.SideSolid = new SmallBoolArray(1 << BlockFacing.UP.Index);
    var ba = Substitute.For<IBlockAccessor>();
    ba.GetBlock(Pos).Returns(stone);

    Assert.True(FillerFaces.Solid(ba, Pos, BlockFacing.UP));
    Assert.False(FillerFaces.Solid(ba, Pos, BlockFacing.DOWN));
  }

  // Fails when CanAttachBlockAt returns the base answer, which is true on every opted-in face.
  [Fact]
  public void A_ring_filler_refuses_a_torch_a_full_face_cell_takes_it() {
    var ring = Filler(Box(0, 0, 0, 1, 0.25f, 1));
    var full = Filler(Box(0, 0, 0, 1, 1, 1));
    var ba = Substitute.For<IBlockAccessor>();
    ba.GetBlockEntity(Pos)
      .Returns(new BlockEntityStructureFiller { AllowAttach = true });

    Assert.False(ring.CanAttachBlockAt(ba, ring, Pos, BlockFacing.UP));
    Assert.True(full.CanAttachBlockAt(ba, full, Pos, BlockFacing.UP));
  }

  // Fails when SideIsSolid returns the static SideSolid, which answers every face solid.
  [Fact]
  public void SideIsSolid_answers_from_the_collision_boxes_through_both_overloads() {
    var filler = Filler(Box(0, 0, 0, 1, 0.5f, 1));
    var ba = Substitute.For<IBlockAccessor>();
    ba.GetBlock(Pos).Returns(filler);

    Assert.True(filler.SideIsSolid(ba, Pos, BlockFacing.DOWN.Index));
    Assert.False(filler.SideIsSolid(ba, Pos, BlockFacing.UP.Index));
    Assert.False(filler.SideIsSolid(ba, Pos, BlockFacing.NORTH.Index));
  }

  // Fails when the particle boxes are the definition's, not the collision boxes of the cell.
  [Fact]
  public void A_filler_gives_particles_its_cells_collision_boxes_unless_it_declares_its_own() {
    var filler = Filler(Box(0, 0, 0, 1, 0.5f, 1));
    var ba = Substitute.For<IBlockAccessor>();
    ba.GetBlockEntity(Pos)
      .Returns(
        new BlockEntityStructureFiller {
          CollisionBoxes = [Box(0, 0, 0, 1, 0.25f, 1)],
        }
      );

    Assert.Equal(
      0.25f,
      Assert.Single(filler.GetParticleCollisionBoxes(ba, Pos)).Y2
    );

    filler.ParticleCollisionBoxes = [Box(0, 0, 0, 1, 0.75f, 1)];
    Assert.Equal(
      0.75f,
      Assert.Single(filler.GetParticleCollisionBoxes(ba, Pos)).Y2
    );
  }

  private static BlockStructureFiller Filler(Cuboidf box) {
    var filler = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    filler.SideSolid = new SmallBoolArray(0x3F);
    filler.CollisionBoxes = [box];
    return filler;
  }
}
