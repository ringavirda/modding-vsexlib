#if GAME_GE_1_22
using System.IO;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A construction face bound in <c>paidTextures</c> draws in the variant the stage stored.</summary>
public class PaidTextureDrawTests
{
  private static readonly BlockPos Here = new(0, 64, 0);

  private static readonly string Fixture = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Harness",
    "Fixtures",
    "ConstructFixture"
  );

  private static TestWorld Stand(int stage)
  {
    var world = new TestWorld();
    world.LoadAssets(Fixture);
    world.ClientAssets(
      "constructfixture",
      Path.Combine(Fixture, "assets", "constructfixture")
    );
    world.ClientTesselates = true;
    Block block = world.World.GetBlock(
      new AssetLocation("constructfixture:paidstand")
    );
    world.Accessor.SetBlock(block.BlockId, Here, new ItemStack(block));
    ExRightClickConstructable behavior = world
      .GetBlockEntity(Here)!
      .GetBehavior<ExRightClickConstructable>();
    StructureBreaks.Pay(
      world,
      Here,
      block,
      behavior,
      stage,
      StructureBreaks.Payment.CreativeWithCtrl,
      []
    );
    return world;
  }

  private static ExRightClickConstructable Twin(TestWorld world) =>
    world
      .ClientApi.World.BlockAccessor.GetBlockEntity(Here)!
      .GetBehavior<ExRightClickConstructable>();

  private static void Resync(TestWorld world, string variant)
  {
    ExRightClickConstructable server = world
      .GetBlockEntity(Here)!
      .GetBehavior<ExRightClickConstructable>();
    server.Construction.StoredWildCards["brick"] = variant;
    var tree = new TreeAttribute();
    server.Blockentity.ToTreeAttributes(tree);
    Twin(world).Blockentity.FromTreeAttributes(tree, world.ClientApi.World);
  }

  // Fails when PaidTextureSourceOver passes textureCode through unchanged.
  [Fact]
  public void The_paid_face_draws_the_stored_variant()
  {
    using TestWorld world = Stand(2);

    DrawnCell cell = DrawnCell.Of(world, Here);

    Assert.Contains("all-red", cell.TextureKeys);
    Assert.DoesNotContain("all", cell.TextureKeys);
  }

  // Fails when the Block.Textures membership check in PaidTextures.Of is dropped.
  [Fact]
  public void A_variant_the_block_does_not_list_draws_the_default()
  {
    using TestWorld world = Stand(2);
    DrawnCell.Of(world, Here);
    Resync(world, "gray");

    DrawnCell cell = DrawnCell.Of(world, Here);

    Assert.Contains("all", cell.TextureKeys);
    Assert.DoesNotContain("all-gray", cell.TextureKeys);
  }

  // Fails when the cache key drops "|" + now.Key (the red mesh is served again), or when RefreshPaidTextures() is dropped from FromTreeAttributes.
  [Fact]
  public void A_repaid_variant_draws_a_new_mesh()
  {
    using TestWorld world = Stand(2);
    DrawnCell.Of(world, Here);
    Resync(world, "brown");

    DrawnCell cell = DrawnCell.Of(world, Here);

    Assert.Contains("all-brown", cell.TextureKeys);
  }
}
#endif
