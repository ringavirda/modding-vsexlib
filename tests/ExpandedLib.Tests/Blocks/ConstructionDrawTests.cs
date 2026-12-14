#if GAME_GE_1_22
using System.IO;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A construction block draws the elements of the stages built so far, once.</summary>
public class ConstructionDrawTests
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
      new AssetLocation("constructfixture:stand")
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

  private static (TestWorld World, ClientTwin Twin) StandUnpaid()
  {
    var world = new TestWorld();
    world.LoadAssets(Fixture);
    world.ClientAssets(
      "constructfixture",
      Path.Combine(Fixture, "assets", "constructfixture")
    );
    world.ClientTesselates = true;
    Block block = world.World.GetBlock(
      new AssetLocation("constructfixture:stand")
    );
    world.Accessor.SetBlock(block.BlockId, Here, new ItemStack(block));
    return (world, ClientTwin.Stand(world, world.GetBlockEntity(Here)!)[0]);
  }

  private static void PayOnServer(TestWorld world, int stage)
  {
    Block block = world.GetBlock(Here);
    StructureBreaks.Pay(
      world,
      Here,
      block,
      world.GetBlockEntity(Here)!.GetBehavior<ExRightClickConstructable>(),
      stage,
      StructureBreaks.Payment.CreativeWithCtrl,
      []
    );
  }

  private static ExRightClickConstructable Twin(TestWorld world) =>
    world
      .ClientApi.World.BlockAccessor.GetBlockEntity(Here)!
      .GetBehavior<ExRightClickConstructable>();

  // Fails when OnTesselation returns true without pooling the built elements' mesh.
  [Theory]
  [InlineData(0, 4)]
  [InlineData(1, 8)]
  [InlineData(2, 12)]
  public void Each_stage_draws_the_elements_built_so_far(
    int stage,
    int vertices
  )
  {
    using TestWorld world = Stand(stage);

    DrawnCell cell = DrawnCell.Of(world, Here);

    Assert.True(cell.SkipsBlockMesh);
    Assert.Equal(vertices, cell.Vertices);
    Assert.Equal(0, cell.VerticesOutside);
  }

  // Fails when the guard on OnShapeChanged subscribers is dropped: an animator-drawn shape is added a second time.
  [Fact]
  public void A_shape_an_animator_subscribes_to_is_not_drawn_again()
  {
    using TestWorld world = Stand(2);
    DrawnCell.Of(world, Here);
    Twin(world).OnShapeChanged += _ => { };

    DrawnCell cell = DrawnCell.Of(world, Here);

    Assert.True(cell.SkipsBlockMesh);
    Assert.Equal(0, cell.Vertices);
  }

  // Fails when the guard on EntityDrawsShape is dropped: a shape the entity draws is added a second time.
  [Fact]
  public void A_shape_the_entity_draws_is_not_drawn_again()
  {
    using TestWorld world = Stand(2);
    DrawnCell.Of(world, Here);
    Twin(world).EntityDrawsShape = true;

    DrawnCell cell = DrawnCell.Of(world, Here);

    Assert.True(cell.SkipsBlockMesh);
    Assert.Equal(0, cell.Vertices);
  }

  // Fails when FromTreeAttributes does not rebuild the shape on the client: the twin keeps drawing stage 0.
  [Theory]
  [InlineData(1, 8)]
  [InlineData(2, 12)]
  public void A_stage_paid_after_the_client_loaded_draws_on_the_client(
    int stage,
    int vertices
  )
  {
    (TestWorld world, ClientTwin twin) = StandUnpaid();
    using TestWorld _ = world;
    Assert.Equal(4, DrawnCell.Of(twin).Vertices);

    PayOnServer(world, stage);
    twin.Sync();

    Assert.Equal(vertices, DrawnCell.Of(twin).Vertices);
    Assert.NotEmpty(
      twin
        .Twin.GetBehavior<ExRightClickConstructable>()
        .shape.SelectiveElements!
    );
  }

  // Fails when FromTreeAttributes rebuilds on every sync: a sync with no stage change tells the animator again.
  [Fact]
  public void A_paid_stage_tells_the_animator_once()
  {
    (TestWorld world, ClientTwin twin) = StandUnpaid();
    using TestWorld _ = world;
    int told = 0;
    twin.Twin.GetBehavior<ExRightClickConstructable>().OnShapeChanged += _ =>
      told++;

    PayOnServer(world, 1);
    twin.Sync();
    Assert.Equal(1, told);

    world.GetBlockEntity(Here)!.MarkDirty();
    twin.Sync();
    Assert.Equal(1, told);
  }

  // Fails when UpdateShape drops its unchanged check: each serialisation tells the animator again.
  [Fact]
  public void Serialising_with_no_stage_change_tells_the_animator_nothing()
  {
    using TestWorld world = Stand(1);
    var behavior = world
      .GetBlockEntity(Here)!
      .GetBehavior<ExRightClickConstructable>();
    int told = 0;
    behavior.OnShapeChanged += _ => told++;

    behavior.ToTreeAttributes(new TreeAttribute());
    behavior.ToTreeAttributes(new TreeAttribute());

    Assert.Equal(0, told);
  }

  // Fails when UpdateShape stops telling the animator of a stage: the animator keeps the old elements.
  [Fact]
  public void A_stage_paid_tells_the_animator_once_through_serialising()
  {
    using TestWorld world = Stand(0);
    var behavior = world
      .GetBlockEntity(Here)!
      .GetBehavior<ExRightClickConstructable>();
    int told = 0;
    behavior.OnShapeChanged += _ => told++;

    PayOnServer(world, 1);
    behavior.ToTreeAttributes(new TreeAttribute());
    behavior.ToTreeAttributes(new TreeAttribute());

    Assert.Equal(1, told);
    Assert.Equal(8, DrawnCell.Of(world, Here).Vertices);
  }

  // Fails when ToTreeAttributes reshapes on the client: a read of a twin whose stage moved tells the animator.
  [Fact]
  public void Serialising_on_the_client_tells_the_animator_nothing()
  {
    (TestWorld world, ClientTwin twin) = StandUnpaid();
    using TestWorld _ = world;
    var behavior = twin.Twin.GetBehavior<ExRightClickConstructable>();
    ReflectionHelpers.SetField(
      ReflectionHelpers.GetField(behavior, "rcc")!,
      "CurrentCompletedStage",
      2
    );
    int told = 0;
    behavior.OnShapeChanged += _ => told++;

    behavior.ToTreeAttributes(new TreeAttribute());

    Assert.Equal(0, told);
  }
}
#endif
