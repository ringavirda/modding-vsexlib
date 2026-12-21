#if GAME_GE_1_22
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>The ray click's dispatch (<see cref="TestPlayer.Click"/>): the client's right-click order between
/// the clicked block, the held item and a held block's build.</summary>
public class SetupRayClickTests
{
  private sealed class Fixture : Block
  {
    public int Starts;
    public bool Takes;

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      Starts++;
      return Takes;
    }
  }

  private sealed class Lamp : Item
  {
    public int Starts;
    public bool Takes = true;

    public override void OnHeldUseStart(
      ItemSlot slot,
      EntityAgent byEntity,
      BlockSelection blockSel,
      EntitySelection entitySel,
      EnumHandInteract useType,
      bool firstEvent,
      ref EnumHandHandling handling
    )
    {
      Starts++;
      if (Takes)
        handling = EnumHandHandling.PreventDefault;
    }
  }

  private sealed class Brick : Block
  {
    public override bool TryPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      ItemStack itemstack,
      BlockSelection blockSel,
      ref string failureCode
    )
    {
      world.BlockAccessor.SetBlock(Id, blockSel.Position);
      return true;
    }
  }

  private static readonly BlockPos At = new(0, 1, 0);

  private static (
    Fixture Block,
    ItemStack Stack,
    TestWorld World,
    TestPlayer Player
  ) StandWithBrick(bool blockTakes)
  {
    var world = new TestWorld();
    var block = TestBlocks.Configure(new Fixture(), "test:fixture", 1);
    block.Takes = blockTakes;
    world.Place(At, block);
    var brick = TestBlocks.Configure(new Brick(), "test:brick", 2);
    world.Place(new BlockPos(5, 1, 5), brick);
    TestPlayer player = world.Player();
    player.GameMode = EnumGameMode.Survival;
    var stack = new ItemStack(brick, 2);
    player.Hold(stack);
    return (block, stack, world, player);
  }

  private static (Fixture Block, Lamp Lamp, TestPlayer Player) Stand(
    bool priority,
    bool blockTakes
  )
  {
    var world = new TestWorld();
    var block = TestBlocks.Configure(new Fixture(), "test:fixture", 1);
    block.Takes = blockTakes;
    world.Place(At, block);
    var lamp = new Lamp
    {
      Code = new AssetLocation("test:lamp"),
      ItemId = 900,
      HeldPriorityInteract = priority,
    };
    world.Register(lamp);
    TestPlayer player = world.Player();
    player.Hold(new ItemStack(lamp));
    return (block, lamp, player);
  }

  private static BlockSelection Top() =>
    new()
    {
      Position = At.Copy(),
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.5),
    };

  // Fails when a sneaking ray click with a held-priority item reaches the block before the item (step 2 dropped).
  [Fact]
  public void A_sneaking_click_with_a_priority_item_runs_the_item_and_not_the_block()
  {
    var (block, lamp, player) = Stand(priority: true, blockTakes: true);

    Assert.True(player.Click(Top(), true, false, false, 0f, null));

    Assert.Equal(1, lamp.Starts);
    Assert.Equal(0, block.Starts);
  }

  // Fails when a non-sneaking click whose block takes it still starts the held item.
  [Fact]
  public void A_click_the_block_takes_never_starts_the_item()
  {
    var (block, lamp, player) = Stand(priority: true, blockTakes: true);

    Assert.True(player.Click(Top(), false, false, false, 0f, null));

    Assert.Equal(1, block.Starts);
    Assert.Equal(0, lamp.Starts);
  }

  // Fails when a non-sneaking click whose block declines does not fall through to the held item.
  [Fact]
  public void A_click_the_block_declines_starts_the_item()
  {
    var (block, lamp, player) = Stand(priority: false, blockTakes: false);

    Assert.True(player.Click(Top(), false, false, false, 0f, null));

    Assert.Equal(1, block.Starts);
    Assert.Equal(1, lamp.Starts);
  }

  // Fails when a sneaking click with an ordinary item skips it for the block (the item runs at step 5, before the block's step 6).
  [Fact]
  public void A_sneaking_click_with_an_ordinary_item_starts_the_item_before_the_block()
  {
    var (block, lamp, player) = Stand(priority: false, blockTakes: true);

    Assert.True(player.Click(Top(), true, false, false, 0f, null));

    Assert.Equal(1, lamp.Starts);
    Assert.Equal(0, block.Starts);
  }

  // Fails when a sneaking click whose item declines does not end at the block.
  [Fact]
  public void A_sneaking_click_the_item_declines_ends_at_the_block()
  {
    var (block, lamp, player) = Stand(priority: false, blockTakes: true);
    lamp.Takes = false;

    Assert.True(player.Click(Top(), true, false, false, 0f, null));

    Assert.Equal(1, lamp.Starts);
    Assert.Equal(1, block.Starts);
  }

  // Fails when a non-sneaking click that the block and the held block both decline places nothing: the client builds last.
  [Fact]
  public void A_click_the_block_declines_places_the_held_block_against_the_face()
  {
    var (block, stack, world, player) = StandWithBrick(blockTakes: false);

    Assert.False(player.Click(Top(), false, false, false, 0f, null));

    Assert.Equal(1, block.Starts);
    Assert.Equal(1, stack.StackSize);
    Assert.Equal(2, world.Accessor.GetBlock(At.UpCopy()).Id);
  }

  // Fails when the last placement runs after a click the block takes.
  [Fact]
  public void A_click_the_block_takes_places_no_held_block()
  {
    var (_, stack, world, player) = StandWithBrick(blockTakes: true);

    Assert.True(player.Click(Top(), false, false, false, 0f, null));

    Assert.Equal(2, stack.StackSize);
    Assert.Equal(0, world.Accessor.GetBlock(At.UpCopy()).Id);
  }

  // Fails when a player in neither survival nor creative mode places the held block on a click.
  [Fact]
  public void A_guest_click_places_nothing()
  {
    var (_, stack, world, player) = StandWithBrick(blockTakes: false);
    player.GameMode = EnumGameMode.Guest;

    player.Click(Top(), false, false, false, 0f, null);

    Assert.Equal(2, stack.StackSize);
    Assert.Equal(0, world.Accessor.GetBlock(At.UpCopy()).Id);
  }

  // Fails when the last placement runs with the shift key down, where the first placement owns the click.
  [Fact]
  public void The_last_placement_refuses_a_shift_click()
  {
    var (_, stack, world, player) = StandWithBrick(blockTakes: false);
    player.Entity.Controls.ShiftKey = true;

    bool placed = ClientClick.PlacesLast(
      world.World,
      player.Player,
      Top(),
      out _
    );

    Assert.False(placed);
    Assert.Equal(2, stack.StackSize);
    Assert.Equal(0, world.Accessor.GetBlock(At.UpCopy()).Id);
  }
}
#endif
