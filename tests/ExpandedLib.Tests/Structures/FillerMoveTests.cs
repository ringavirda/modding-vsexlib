using System.Text;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A filler cell moved with its structure by a world edit keeps its principal, and one whose principal is
/// another filler ends there.</summary>
public class FillerMoveTests {
  private static readonly BlockPos Cell = new(11, 5, 10);
  private static readonly BlockPos Principal = new(10, 5, 10);

  private static BlockEntityStructureFiller Reloaded(
    TestWorld world,
    BlockPos at,
    bool withOffset = true
  ) {
    var tree = new TreeAttribute();
    world.GetBlockEntity(Cell)!.ToTreeAttributes(tree);
    if (!withOffset)
      foreach (string axis in new[] { "x", "y", "z" })
        tree.RemoveAttribute("o" + axis);
    tree.SetInt("posx", at.X);
    tree.SetInt("posy", at.Y);
    tree.SetInt("posz", at.Z);
    var moved = new BlockEntityStructureFiller { Block = world.Filler };
    moved.FromTreeAttributes(tree, world.World);
    return moved;
  }

  private static TestWorld WithPrincipal() {
    var world = new TestWorld();
    world.Place(
      Principal,
      TestBlocks.Configure(new Block(), "test:principal", 50)
    );
    return world;
  }

  // Fails when a moved cell keeps the absolute position it was saved with (mutant: the offset is not read).
  [Fact]
  public void A_cell_moved_with_its_structure_points_to_the_moved_principal() {
    TestWorld world = WithPrincipal().PlaceFiller(Cell, null, Principal);

    Assert.Equal(Principal, Reloaded(world, Cell).Principal);
    Assert.Equal(
      Principal.DownCopy(),
      Reloaded(world, Cell.DownCopy()).Principal
    );
  }

  // Fails when a cell saved before the offset was kept loses its principal (mutant: cx, cy and cz are not read).
  [Fact]
  public void A_cell_saved_without_an_offset_keeps_its_principal() {
    TestWorld world = new TestWorld().PlaceFiller(Cell, null, Principal);

    Assert.Equal(Principal, Reloaded(world, Cell, withOffset: false).Principal);
  }

  // Fails when a cell whose old link names another filler saves that as its offset, so moving the structure back
  // no longer mends it (mutant: the offset is written for every link).
  [Fact]
  public void A_broken_old_link_keeps_only_its_absolute_position() {
    BlockPos other = Cell.DownCopy();
    TestWorld world = new TestWorld()
      .PlaceFiller(other, null, Principal)
      .PlaceFiller(Cell, null, other);

    var tree = new TreeAttribute();
    world.GetBlockEntity(Cell)!.ToTreeAttributes(tree);

    Assert.False(tree.HasAttribute("ox"));
    Assert.Equal(other.Y, tree.GetInt("cy"));
  }

  // Fails when a filler is followed to a filler: one that names itself, or two that name each other, never end, and the
  // host dies of a stack overflow (mutants: TryGetPrincipal answers for any block; GetBlockInfo asks any entity).
  [Theory]
  [InlineData(0)]
  [InlineData(-1)]
  public void A_cell_whose_principal_is_a_filler_answers_for_itself(int dy) {
    BlockPos other = Cell.AddCopy(0, dy, 0);
    TestWorld world = new TestWorld()
      .PlaceFiller(other, null, Cell)
      .PlaceFiller(Cell, null, other);
    var selection = new BlockSelection {
      Position = Cell.Copy(),
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.5),
    };
    var info = new StringBuilder();

    world.Filler.GetPlacedBlockInteractionHelp(
      world.World,
      selection,
      world.Player().Player
    );
    world.Filler.GetSounds(world.World.BlockAccessor, selection);
    world.Filler.GetResistance(world.World.BlockAccessor, Cell);
    world.Filler.GetPlacedBlockName(world.World, Cell);
    world.GetBlockEntity(Cell)!.GetBlockInfo(world.Player().Player, info);

    Assert.Equal("", info.ToString());
  }
}
