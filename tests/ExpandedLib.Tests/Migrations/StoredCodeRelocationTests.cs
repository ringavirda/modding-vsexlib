using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Migrations;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Remaps reaching the codes a block entity stores outside an inventory: the chunk sweep's
/// offer to <see cref="IStoredCodeHolder"/> behaviors, the lookups behind it, and
/// <see cref="CodeRelocation.RemapItems"/>.</summary>
public class StoredCodeRelocationTests {
  private static BlockMigrationModSystem System(
    TestWorld world,
    string oldItem,
    string newItem
  ) {
    var sys = new BlockMigrationModSystem();
    ReflectionHelpers.SetField(sys, "_sapi", world.Api);
    Item replacement = world.RegisterItem(newItem);
    sys._itemRemap[new AssetLocation(oldItem)] =
      new BlockMigrationModSystem.ItemRemapEntry(
        replacement,
        new AssetLocation(oldItem),
        replacement.Code
      );
    return sys;
  }

  [Fact]
  public void RemapItems_pairs_the_bare_item_and_each_variant_of_the_new_base() {
    var world = new TestWorld();
    world.RegisterItem("t:cap-riveted");
    world.RegisterItem("t:cap-riveted-wide");
    world.RegisterItem("t:cap-rivetedx");

    var pairs = CodeRelocation
      .RemapItems(world.Api, "t", "cap-plated", "t", "cap-riveted")
      .ToList();

    Assert.Equal(
      [
        (new AssetLocation("t:cap-plated"), new AssetLocation("t:cap-riveted")),
        (
          new AssetLocation("t:cap-plated-wide"),
          new AssetLocation("t:cap-riveted-wide")
        ),
      ],
      pairs
    );
  }

  [Fact]
  public void RelocatedCode_names_the_new_code_of_a_remapped_item_and_block_only() {
    var world = new TestWorld();
    var sys = System(world, "t:old-item", "t:new-item");
    Block newBlock = TestBlocks.Configure(new Block(), "t:new-block", 61);
    sys._remap[new AssetLocation("t:old-block")] =
      new BlockMigrationModSystem.RemapEntry(
        newBlock,
        new AssetLocation("t:old-block"),
        newBlock.Code,
        null
      );

    Assert.Equal("t:new-item", sys.RelocatedCode("t:old-item"));
    Assert.Equal("t:new-block", sys.RelocatedCode("t:old-block"));
    Assert.Null(sys.RelocatedCode("oak"));
  }

  [Fact]
  public void RelocatedStack_keeps_size_and_attributes() {
    var world = new TestWorld();
    var sys = System(world, "t:old-item", "t:new-item");
    var stack = new ItemStack(world.RegisterItem("t:old-item"), 4);
    stack.Attributes.SetInt("n", 9);

    ItemStack? moved = sys.RelocatedStack(stack);

    Assert.Equal("t:new-item", moved!.Collectible.Code.ToString());
    Assert.Equal(4, moved.StackSize);
    Assert.Equal(9, moved.Attributes.GetInt("n"));
    Assert.Null(
      sys.RelocatedStack(new ItemStack(world.RegisterItem("t:other"), 1))
    );
  }

  [Fact]
  public void An_assembled_part_swaps_the_cap_it_holds() {
    var world = new TestWorld();
    var sys = System(world, "t:old-cap", "t:new-cap");
    var be = new BlockEntityAssembled();
    var assembled = new BEBehaviorAssembled(be);
    be.Behaviors.Add(assembled);
    assembled.SetCap(
      BlockFacing.NORTH,
      new ItemStack(world.RegisterItem("t:old-cap"), 1),
      null
    );

    int changed = sys.RelocateStoredCodes(be);

    Assert.Equal(1, changed);
    Assert.Equal(
      "t:new-cap",
      assembled.CapAt(BlockFacing.NORTH)!.Collectible.Code.ToString()
    );
  }

  [Fact]
  public void A_construction_swaps_a_stored_code_and_leaves_a_variant() {
    var rcc = new ExRightClickConstruction();
    rcc.StoredWildCards["tuyere"] = "t:old-item";
    rcc.StoredWildCards["wood"] = "oak";

    int changed = rcc.RelocateStored(c =>
      c == "t:old-item" ? "t:new-item" : null
    );

    Assert.Equal(1, changed);
    Assert.Equal("t:new-item", rcc.StoredWildCards["tuyere"]);
    Assert.Equal("oak", rcc.StoredWildCards["wood"]);
  }

  [Fact]
  public void The_chunk_sweep_offers_a_behavior_the_remaps() {
    var world = new TestWorld();
    var sys = System(world, "t:old-cap", "t:new-cap");
    var be = new BlockEntityAssembled();
    var assembled = new BEBehaviorAssembled(be);
    be.Behaviors.Add(assembled);
    assembled.SetCap(
      BlockFacing.UP,
      new ItemStack(world.RegisterItem("t:old-cap"), 1),
      null
    );
    var chunk = Substitute.For<IWorldChunk>();
    chunk.BlockEntities.Returns(
      new Dictionary<BlockPos, BlockEntity> { [new BlockPos(1, 2, 3, 0)] = be }
    );

    int migrated = (int)
      typeof(BlockMigrationModSystem)
        .GetMethod(
          "VisitChunkEntities",
          BindingFlags.Instance | BindingFlags.NonPublic
        )!
        .Invoke(sys, [chunk])!;

    Assert.Equal(1, migrated);
    Assert.Equal(
      "t:new-cap",
      assembled.CapAt(BlockFacing.UP)!.Collectible.Code.ToString()
    );
  }
}
