using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A part fitted onto a block comes off alone through <see cref="IHandFitTakeOff"/>, whether the block fits through <see cref="IHandFitTarget"/> or <see cref="IHandFitCellTarget"/>.</summary>
public class HandFitTakeOffTests {
  private static readonly BlockPos Cell = new(64, 16, 64, 0);

  private const string Spec =
    """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":1,"perFit":2}}""";

  private static string English(string key, object[] args) =>
    key + ":" + string.Join(",", args);

  // Fails when the server serves a part take-off only for an IHandFitCellTarget (the click then takes the piece with all three keys), or the part's keys stay in the joint record and come back again with the piece.
  [Fact]
  public void A_part_fitted_through_IHandFitTarget_comes_off_alone() {
    var scene = TakeOffScene.Fitted();

    Assert.Null(scene.TakeOff());

    Assert.False(scene.Post.Fitted);
    Assert.Same(scene.Post, scene.World.GetBlock(Cell));
    Assert.Equal(3, scene.Carried(scene.Shaft));
    Assert.Equal(10, scene.Carried(scene.Bolt));
    Assert.Equal(1, scene.Record.Joint!.StackSize);

    Assert.Null(scene.TakeOff());

    Assert.Equal(0, scene.World.GetBlock(Cell).Id);
    Assert.Equal(11, scene.Carried(scene.Bolt));
  }

  // Fails when the client tests for IHandFitCellTarget: a click on the fitted part then shows the piece's take-off line.
  [Fact]
  public void The_client_aims_a_part_fitted_through_IHandFitTarget() {
    var scene = TakeOffScene.Fitted();
    scene.Player.Hold(new ItemStack(scene.Wrench));
    var control = scene.Control();

    control.Refresh(scene.World.World, scene.Player.Player, TakeOffScene.Aim);

    string? line = control.TakeOffLine(
      scene.World.World,
      scene.Player.Player,
      English
    );
    Assert.Equal(
      HandAssemblyHud.TakeOffLine(
        English,
        new ItemStack(scene.Shaft).GetName(),
        [(HandAssemblyServer.FastenerName(scene.World.World, "test:bolt"), 2)],
        false,
        false
      ),
      line
    );
    Assert.False(control.Short);
  }

  // Fails when the aim drops the part once its own tool is not in the hand: the spec's take-off tool held then aims the piece with no shortfall.
  [Fact]
  public void A_fitted_part_aim_holds_without_its_tool() {
    var scene = TakeOffScene.Fitted();
    scene.Post.RemovalTool = "test:crowbar-*";
    scene.Player.Hold(new ItemStack(scene.Wrench));
    var control = scene.Control();

    control.Refresh(scene.World.World, scene.Player.Player, TakeOffScene.Aim);

    Assert.True(control.Short);
    Assert.Contains(
      new ItemStack(scene.Shaft).GetName(),
      control.TakeOffLine(scene.World.World, scene.Player.Player, English)
    );
  }

  // Fails when FitCell logs the principal's block as it stood before the fit.
  [Fact]
  public void A_cell_fit_may_turn_the_block_into_another() {
    var world = new TestWorld();
    var player = world.Player();
    player.StandAt(Cell, BlockFacing.SOUTH);
    player.GameMode = EnumGameMode.Survival;
    Item shaft = world.RegisterItem("test:shaft");
    Item bolt = world.RegisterItem("test:bolt");
    var wrench = new Item {
      Code = new AssetLocation("test:wrench-iron"),
      ItemId = 900,
      Durability = 100,
      StorageFlags =
        EnumItemStorageFlags.General | EnumItemStorageFlags.Offhand,
    };
    world.Register(wrench);
    player.Hold(new ItemStack(shaft, 3));
    player.Hotbar[1].Itemstack = new ItemStack(bolt, 10);
    player.HoldOffHand(new ItemStack(wrench));
    player.Player.InventoryManager.Inventories["backpack-test"] =
      TestInventory.Of(world, 4, "backpack-test");
    var state = new SwapState();
    var second = new SwapPost(world, state, shaft, null) {
      Attributes = new JsonObject(JToken.Parse(Spec)),
    };
    TestBlocks.Configure(second, "test:second", 401);
    var first = new SwapPost(world, state, shaft, second) {
      Attributes = new JsonObject(JToken.Parse(Spec)),
    };
    TestBlocks.Configure(first, "test:first", 400);
    world.Register(first);
    world.Register(second);
    world.Place(
      Cell.AddCopy(BlockFacing.DOWN),
      TestBlocks.Configure(new Block(), "game:rock", 5)
    );
    var entity = new BlockEntityAssembled();
    entity.Behaviors.Add(new BEBehaviorAssembled(entity));
    world.Place(Cell, first, entity);
    world.Initialize(entity);

    AssemblyResult? result = HandAssemblyServer.Fit(
      world.World,
      player.Player,
      new AssemblyFit {
        X = Cell.X,
        Y = Cell.Y,
        Z = Cell.Z,
        Dimension = Cell.dimension,
        Slot = player.ActiveNumber,
        ItemCode = shaft.Code.ToString(),
        HitX = 0.5,
        HitY = 0.5,
        HitZ = 0.5,
      }
    );

    Assert.Null(result);
    Assert.Same(second, world.GetBlock(Cell));
    Assert.Contains(
      world.Log.Entries,
      e =>
        e.Message.Contains("handassembly fit")
        && e.Message.Contains("piece=test:second")
    );
    var at = new HandFitPoint(Cell, new Vec3d(0.5, 0.5, 0.5));
    var taking = (IHandFitTakeOff)world.GetBlock(Cell);
    HandFitRemoval removal = taking.FittedAt(world.Accessor, Cell, at)!;
    Assert.Equal(shaft, Assert.Single(removal.Parts).Collectible);
    Assert.Equal(2, removal.Fasteners);
    Assert.True(taking.TakeOff(world.World, Cell, at, player.Player));
    Assert.False(state.Fitted);
  }

  private sealed class TakeOffScene {
    public static readonly BlockSelection Aim = new() {
      Position = Cell.Copy(),
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 0.5, 0.5),
    };

    private TakeOffScene() {
      World = new TestWorld();
      Player = World.Player();
      Player.StandAt(Cell, BlockFacing.SOUTH);
      Player.GameMode = EnumGameMode.Survival;
      Wrench = new Item {
        Code = new AssetLocation("test:wrench-iron"),
        ItemId = 900,
        Durability = 100,
        StorageFlags =
          EnumItemStorageFlags.General | EnumItemStorageFlags.Offhand,
      };
      World.Register(Wrench);
      Bolt = World.RegisterItem("test:bolt");
      Shaft = World.RegisterItem("test:shaft");
      Player.Hold(new ItemStack(Shaft, 3));
      Player.Hotbar[1].Itemstack = new ItemStack(Bolt, 10);
      Player.HoldOffHand(new ItemStack(Wrench));
      Player.Player.InventoryManager.Inventories["backpack-test"] =
        TestInventory.Of(World, 4, "backpack-test");
      Post = new ThrustPost(Shaft) {
        Attributes = new JsonObject(JToken.Parse(Spec)),
      };
      TestBlocks.Configure(Post, "test:post", 400);
      World.Register(Post);
      World.Place(
        Cell.AddCopy(BlockFacing.DOWN),
        TestBlocks.Configure(new Block(), "game:rock", 5)
      );
      var entity = new BlockEntityAssembled();
      entity.Behaviors.Add(new BEBehaviorAssembled(entity));
      World.Place(Cell, Post, entity);
      World.Initialize(entity);
      Record.Joint = new ItemStack(Bolt, 1);
    }

    public TestWorld World { get; }
    public TestPlayer Player { get; }
    public Item Wrench { get; }
    public Item Bolt { get; }
    public Item Shaft { get; }
    public ThrustPost Post { get; }
    public BEBehaviorAssembled Record =>
      BEBehaviorAssembled.At(World.Accessor, Cell)!;

    /// <summary>A scene after a fit through <see cref="IHandFitTarget"/>: the part fitted, the record holding the piece's own key and the fit's two.</summary>
    public static TakeOffScene Fitted() {
      var scene = new TakeOffScene();
      Assert.Null(
        HandAssemblyServer.Fit(
          scene.World.World,
          scene.Player.Player,
          new AssemblyFit {
            X = Cell.X,
            Y = Cell.Y,
            Z = Cell.Z,
            Dimension = Cell.dimension,
            Slot = scene.Player.ActiveNumber,
            ItemCode = scene.Shaft.Code.ToString(),
          }
        )
      );
      Assert.Equal(3, scene.Record.Joint!.StackSize);
      return scene;
    }

    public int Carried(Item item) =>
      ExCarried.Count(Player.Player, item.Code.ToString());

    public HandAssemblyControl Control() =>
      new(new HandAssemblyControlTests.SentPackets(), (_, _) => { });

    /// <summary>Takes off at the cell sneaking, with the wrench in the main hand.</summary>
    public AssemblyResult? TakeOff() {
      Player.Sneaking = true;
      Player.Hotbar[3].Itemstack = new ItemStack(Wrench);
      Player.Select(3);
      return HandAssemblyServer.TakeOff(
        World.World,
        Player.Player,
        new AssemblyTakeOff {
          X = Cell.X,
          Y = Cell.Y,
          Z = Cell.Z,
          HitX = 0.5,
          HitY = 0.5,
          HitZ = 0.5,
        }
      );
    }
  }

  private sealed class ThrustPost(Item shaft)
    : Block,
      IHandFitTarget,
      IHandFitTakeOff {
    public bool Fitted;
    public string? RemovalTool;

    public Block? FitResult(
      IBlockAccessor accessor,
      BlockPos pos,
      ItemStack held,
      out string? failureCode
    ) {
      failureCode = null;
      return held.Collectible == shaft ? this : null;
    }

    public bool Fit(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer player,
      ItemSlot held,
      ref string failureCode
    ) {
      Fitted = true;
      held.TakeOut(1);
      held.MarkDirty();
      return true;
    }

    public HandFitRemoval? FittedAt(
      IBlockAccessor accessor,
      BlockPos principal,
      HandFitPoint at
    ) =>
      Fitted
        ? new HandFitRemoval([new ItemStack(shaft, 1)], 2, RemovalTool)
        : null;

    public bool TakeOff(
      IWorldAccessor world,
      BlockPos principal,
      HandFitPoint at,
      IPlayer player
    ) {
      Fitted = false;
      return true;
    }
  }

  private sealed class SwapState {
    public bool Fitted;
  }

  private sealed class SwapPost(
    TestWorld testWorld,
    SwapState state,
    Item shaft,
    Block? next
  ) : Block, IHandFitCellTarget {
    public HandFitPlan? Plan(
      IBlockAccessor accessor,
      BlockPos principal,
      HandFitPoint at,
      ItemStack held,
      out string? failureCode
    ) {
      failureCode = null;
      return new HandFitPlan([], 0);
    }

    public IReadOnlyList<HandFitMesh>? Ghost(
      ICoreClientAPI capi,
      BlockPos principal,
      HandFitPoint at,
      ItemStack held,
      HandFitPlan plan
    ) => null;

    public bool Fit(
      IWorldAccessor world,
      BlockPos principal,
      HandFitPoint at,
      IPlayer player,
      ItemSlot held,
      ref string failureCode
    ) {
      state.Fitted = true;
      held.TakeOut(1);
      held.MarkDirty();
      if (next != null)
        testWorld.Place(
          principal,
          next,
          world.BlockAccessor.GetBlockEntity(principal)
        );
      return true;
    }

    public HandFitRemoval? FittedAt(
      IBlockAccessor accessor,
      BlockPos principal,
      HandFitPoint at
    ) => state.Fitted ? new HandFitRemoval([new ItemStack(shaft, 1)], 2) : null;

    public bool TakeOff(
      IWorldAccessor world,
      BlockPos principal,
      HandFitPoint at,
      IPlayer player
    ) {
      state.Fitted = false;
      return true;
    }
  }
}
