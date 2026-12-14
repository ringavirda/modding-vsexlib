#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The keying click: a fixed shaft end that meets a port or an unkeyed shaft, keyed from the main hand with the tool in the off hand, what it checks, takes and records.</summary>
public class HandAssemblyKeyTests
{
  private static readonly string[] Axis = ["ns", "we", "ud"];
  private static readonly BlockPos Cell = new(64, 16, 64, 0);

  private const string SpecJson =
    """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":2,"cap":"test:cap-cast"}}""";

  private sealed class WearCounter : Item
  {
    public int Uses;

    public override void DamageItem(
      IWorldAccessor world,
      Entity byEntity,
      ItemSlot itemslot,
      int amount = 1,
      bool destroyOnZeroDurability = true
    ) => Uses += amount;
  }

  private sealed class KeyScene
  {
    private KeyScene() { }

    public TestWorld World { get; private set; } = null!;
    public TestPlayer Player { get; private set; } = null!;
    public Item Bolt { get; private set; } = null!;
    public WearCounter Wrench { get; private set; } = null!;
    public BEBehaviorAssembled Record { get; private set; } = null!;

    public int Wear => Wrench.Uses;

    public Item Cap { get; private set; } = null!;

    public int Carried => ExCarried.Count(Player.Player, "test:bolt");

    public static KeyScene Standing(
      int bolts = 10,
      bool across = true,
      bool creative = false
    )
    {
      var scene = new KeyScene { World = new TestWorld() };
      TestWorld world = scene.World;
      world.RegisterNetwork("test", sys => new StubNetwork(sys));
      world.Place(
        Cell.AddCopy(BlockFacing.DOWN),
        TestBlocks.Configure(new Block(), "game:rock", 5)
      );
      scene.Player = world.Player();
      scene.Player.StandAt(Cell, BlockFacing.SOUTH);
      scene.Player.GameMode = creative
        ? EnumGameMode.Creative
        : EnumGameMode.Survival;
      scene.Wrench = new WearCounter
      {
        Code = new AssetLocation("test:wrench-iron"),
        ItemId = 900,
        Durability = 100,
        StorageFlags =
          EnumItemStorageFlags.General | EnumItemStorageFlags.Offhand,
      };
      world.Register(scene.Wrench);
      scene.Bolt = world.RegisterItem("test:bolt");
      scene.Cap = world.RegisterItem("test:cap-cast");
      scene.Player.Hold(new ItemStack(scene.Bolt, bolts));
      scene.Player.HoldOffHand(new ItemStack(scene.Wrench));

      TestNetworkBlock[] family = TestNetworkBlock.Family(
        "test",
        "test:shaft",
        "Axis",
        Axis
      );
      foreach (TestNetworkBlock block in family)
      {
        block.Attributes = new JsonObject(JToken.Parse(SpecJson));
        world.Register(block);
      }
      var entity = new OrientableNode
      {
        Orientation = "we",
        PossibleOrientations = Axis,
      };
      scene.Record = new BEBehaviorAssembled(entity) { Fixed = true };
      entity.Behaviors.Add(scene.Record);
      world.Place(Cell, family.First(b => b.Orientation == "we"), entity);
      world.Initialize(entity);
      if (across)
        world.Place(
          Cell.AddCopy(BlockFacing.EAST),
          TestNetworkBlock.Create("test", "we", 710)
        );
      return scene;
    }

    public AssemblyResult? Key(BlockFacing face) =>
      HandAssemblyServer.Key(World.World, Player.Player, Cell, face);

    public void AssertNothingTaken()
    {
      Assert.Equal(10, Carried);
      Assert.Null(Record.FastenerAt(BlockFacing.EAST));
      Assert.False(Record.FreeAt(BlockFacing.EAST));
      Assert.Equal(0, Wear);
    }
  }

  // Fails when Key does not record the spent fasteners on the shaft's end, or takes none for them.
  [Fact]
  public void An_open_joint_is_keyed_and_the_fasteners_are_taken()
  {
    KeyScene scene = KeyScene.Standing();

    Assert.Null(scene.Key(BlockFacing.EAST));

    Assert.Equal(2, scene.Record.FastenerAt(BlockFacing.EAST)!.StackSize);
    Assert.Equal(8, scene.Carried);
    Assert.Null(scene.Record.FastenerAt(BlockFacing.WEST));
  }

  // Fails when the click does not wear the tool in the off hand once.
  [Fact]
  public void A_keying_wears_the_tool_once()
  {
    KeyScene scene = KeyScene.Standing();

    Assert.Null(scene.Key(BlockFacing.EAST));

    Assert.Equal(1, scene.Wear);
  }

  // Fails when a joint that already holds a record is keyed a second time.
  [Fact]
  public void A_keyed_joint_is_refused_with_keyed()
  {
    KeyScene scene = KeyScene.Standing();
    scene.Record.SetFastener(BlockFacing.EAST, new ItemStack(scene.Bolt, 2));

    Assert.Equal(HandAssemblyServer.Keyed, scene.Key(BlockFacing.EAST)!.Code);

    Assert.Equal(10, scene.Carried);
    Assert.Equal(0, scene.Wear);
  }

  // Fails when the off-hand tool is not required in survival.
  [Fact]
  public void No_tool_in_the_off_hand_is_refused_and_nothing_is_taken()
  {
    KeyScene scene = KeyScene.Standing();
    scene.Player.HoldOffHand(null);

    Assert.Equal(
      HandAssemblyServer.NeedsTool,
      scene.Key(BlockFacing.EAST)!.Code
    );

    scene.AssertNothingTaken();
  }

  // Fails when the fasteners carried are not counted against the joint's cost.
  [Fact]
  public void Too_few_fasteners_are_refused_and_nothing_is_taken()
  {
    KeyScene scene = KeyScene.Standing(bolts: 1);

    AssemblyResult? result = scene.Key(BlockFacing.EAST);

    Assert.Equal(HandAssemblyServer.NeedsFasteners, result!.Code);
    Assert.Equal("1", result.Args[2]);
    Assert.Equal(1, scene.Carried);
    Assert.Null(scene.Record.FastenerAt(BlockFacing.EAST));
    Assert.Equal(0, scene.Wear);
  }

  // Fails when creative spends the fasteners, asks the tool or leaves the joint owed fasteners.
  [Fact]
  public void Creative_records_the_joint_free_and_takes_nothing()
  {
    KeyScene scene = KeyScene.Standing(creative: true);
    scene.Player.HoldOffHand(null);

    Assert.Null(scene.Key(BlockFacing.EAST));

    Assert.True(scene.Record.FreeAt(BlockFacing.EAST));
    Assert.Null(scene.Record.FastenerAt(BlockFacing.EAST));
    Assert.Equal(10, scene.Carried);
  }

  // Fails when an end whose neighbour does not mate is keyed anyway.
  [Fact]
  public void A_face_whose_neighbour_does_not_mate_is_refused_with_nojoint()
  {
    KeyScene scene = KeyScene.Standing(across: false);

    Assert.Equal(HandAssemblyServer.NoJoint, scene.Key(BlockFacing.EAST)!.Code);

    scene.AssertNothingTaken();
  }

  // Fails when a capped end is keyed.
  [Fact]
  public void A_capped_end_is_refused_with_nojoint()
  {
    KeyScene scene = KeyScene.Standing();
    scene.Record.SetCap(BlockFacing.EAST, new ItemStack(scene.Cap), null);

    Assert.Equal(HandAssemblyServer.NoJoint, scene.Key(BlockFacing.EAST)!.Code);

    scene.AssertNothingTaken();
  }

  // Fails when an end the shaft has no arm on is keyed.
  [Fact]
  public void A_face_with_no_arm_is_refused_with_notoffered()
  {
    KeyScene scene = KeyScene.Standing();

    Assert.Equal(
      HandAssemblyServer.NotOffered,
      scene.Key(BlockFacing.UP)!.Code
    );

    scene.AssertNothingTaken();
  }

  // Fails when the main hand is not required to hold the spec's fastener.
  [Fact]
  public void Another_item_in_the_main_hand_is_refused_with_notoffered()
  {
    KeyScene scene = KeyScene.Standing();
    scene.Player.Hold(new ItemStack(scene.Wrench));

    Assert.Equal(
      HandAssemblyServer.NotOffered,
      scene.Key(BlockFacing.EAST)!.Code
    );

    Assert.Null(scene.Record.FastenerAt(BlockFacing.EAST));
  }

  // Fails when a piece that was never fixed is keyed.
  [Fact]
  public void A_piece_that_is_not_fixed_is_refused_with_notoffered()
  {
    KeyScene scene = KeyScene.Standing();
    scene.Record.Fixed = false;

    Assert.Equal(
      HandAssemblyServer.NotOffered,
      scene.Key(BlockFacing.EAST)!.Code
    );

    scene.AssertNothingTaken();
  }

  // Fails when the player's distance to the piece is not checked.
  [Fact]
  public void A_piece_beyond_the_picking_range_is_refused()
  {
    KeyScene scene = KeyScene.Standing();
    scene.Player.Entity.Pos.SetPos(Cell.X + 40, Cell.Y, Cell.Z);

    Assert.Equal(
      HandAssemblyServer.OutOfRange,
      scene.Key(BlockFacing.EAST)!.Code
    );

    scene.AssertNothingTaken();
  }

  // Fails when the land claim is not asked.
  [Fact]
  public void A_claimed_cell_is_refused()
  {
    KeyScene scene = KeyScene.Standing();
    scene
      .World.World.Claims.TryAccess(
        Arg.Any<IPlayer>(),
        Arg.Any<BlockPos>(),
        Arg.Any<EnumBlockAccessFlags>()
      )
      .Returns(false);

    Assert.Equal(HandAssemblyServer.Claimed, scene.Key(BlockFacing.EAST)!.Code);

    scene.AssertNothingTaken();
  }

  // Fails when the six neighbours of the piece are not required to be loaded.
  [Fact]
  public void A_piece_beside_an_unloaded_chunk_is_refused()
  {
    KeyScene scene = KeyScene.Standing();
    scene.World.UnloadChunkAt(Cell.AddCopy(BlockFacing.WEST));

    Assert.Equal(
      HandAssemblyServer.Unloaded,
      scene.Key(BlockFacing.EAST)!.Code
    );

    scene.AssertNothingTaken();
  }
}
#endif
