using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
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
    Assert.NotNull(scene.Player.ServerPlayer);
    Assert.Empty(
      scene
        .Player.ServerPlayer.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == "SendMessage")
    );

    Assert.Null(scene.TakeOff());

    Assert.Equal(0, scene.World.GetBlock(Cell).Id);
    Assert.Equal(11, scene.Carried(scene.Bolt));
  }

  // Fails when the client tests for IHandFitCellTarget (the aim then has no fitted part), or the control shows the piece's line on a fitted part's aim.
  [Fact]
  public void The_client_aims_a_part_fitted_through_IHandFitTarget() {
    var scene = TakeOffScene.Fitted();
    scene.Player.Hold(new ItemStack(scene.Wrench));
    var control = scene.Control();

    control.Refresh(scene.World.World, scene.Player.Player, TakeOffScene.Aim);

    Assert.NotNull(control.FitRemoval);
    Assert.Equal(
      new ItemStack(scene.Shaft).GetName(),
      control.FitRemoval!.Parts[0].GetName()
    );
    Assert.False(control.Short);
    scene.Record.Joint = null;
    scene.Record.JointFree = true;
    Assert.Null(
      control.TakeOffLine(scene.World.World, scene.Player.Player, English)
    );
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
    Assert.NotNull(control.FitRemoval);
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

  // Fails when Press sends or shows anything for a fitted-part take-off the held item cannot make: a sneak click is then eaten with an empty hand or the wrong tool.
  [Fact]
  public void A_sneak_click_at_a_fitted_part_without_its_tool_falls_through() {
    var scene = TakeOffScene.Fitted();
    BlockSelection aim = TakeOffScene.Aim;
    var shown = new List<string>();

    scene.Player.Hold(null);
    var bare = new HandAssemblyControlTests.SentPackets();
    var emptyHand = new HandAssemblyControl(bare, (code, _) => shown.Add(code));
    bool eaten = emptyHand.Press(
      scene.World.World,
      scene.Player.Player,
      aim,
      true
    );

    scene.Player.Hold(new ItemStack(scene.Wrench));
    scene.Post.RemovalTool = "test:crowbar-*";
    var wrong = new HandAssemblyControlTests.SentPackets();
    var wrongTool = new HandAssemblyControl(
      wrong,
      (code, _) => shown.Add(code)
    );
    bool eatenByWrench = wrongTool.Press(
      scene.World.World,
      scene.Player.Player,
      aim,
      true
    );

    Assert.True(emptyHand.Short);
    Assert.True(wrongTool.Short);
    Assert.False(eaten);
    Assert.False(eatenByWrench);
    Assert.Empty(bare.Sent);
    Assert.Empty(wrong.Sent);
    Assert.Empty(shown);
  }

  // Fails when Press does not send the take-off for a fitted part while the right tool is in the main hand.
  [Fact]
  public void A_sneak_click_at_a_fitted_part_with_its_tool_sends_the_take_off() {
    var scene = TakeOffScene.Fitted();
    scene.Player.Hold(new ItemStack(scene.Wrench));
    var channel = new HandAssemblyControlTests.SentPackets();
    var control = new HandAssemblyControl(channel, (_, _) => { });

    bool taken = control.Press(
      scene.World.World,
      scene.Player.Player,
      TakeOffScene.Aim,
      true
    );

    Assert.True(taken);
    Assert.IsType<AssemblyTakeOff>(Assert.Single(channel.Sent));
  }

  // Fails when a creative take-off moves keys out of the joint record that a creative fit never added.
  [Fact]
  public void A_creative_take_off_leaves_the_joint_record_as_before_the_fit() {
    var scene = TakeOffScene.Fitted(creative: true);

    Assert.Equal(1, scene.Record.Joint!.StackSize);
    Assert.Null(scene.TakeOff());

    Assert.False(scene.Post.Fitted);
    Assert.Equal(1, scene.Record.Joint?.StackSize);
  }

  // Fails when a creative fit take-off gives no part, or gives the fasteners recorded with it.
  [Fact]
  public void A_creative_fit_take_off_gives_the_part_and_no_fastener() {
    var scene = TakeOffScene.Fitted(creative: true);
    int shafts = scene.Carried(scene.Shaft);
    int bolts = scene.Carried(scene.Bolt);

    Assert.Null(scene.TakeOff());

    Assert.Equal(shafts + 1, scene.Carried(scene.Shaft));
    Assert.Equal(bolts, scene.Carried(scene.Bolt));
  }

  // Fails when FitLine drops its refusal argument: the line then ends with the cost clause.
  [Fact]
  public void The_fit_line_ends_with_the_refusal() {
    string line = HandAssemblyHud.FitLine(
      English,
      "Shaft",
      2,
      "Key",
      4,
      null,
      "not here"
    );

    Assert.EndsWith(" | not here", line);
    Assert.DoesNotContain(ExlibLang.HandassemblyHudCost, line);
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
    public static TakeOffScene Fitted(bool creative = false) {
      var scene = new TakeOffScene();
      if (creative)
        scene.Player.GameMode = EnumGameMode.Creative;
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
      if (!creative)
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
