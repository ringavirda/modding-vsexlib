#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A hand fit aimed at a filler cell of a megablock whose principal implements <see cref="IHandFitCellTarget"/>: what the aim hands the target, what the ghost and the server take from it, and what a take-off returns.</summary>
public class HandFitCellTests
{
  private static readonly BlockPos Principal = new(64, 16, 64, 0);
  private static readonly BlockPos Filler = new(65, 16, 64, 0);

  private const string Spec =
    """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":1,"perFit":2}}""";

  #region Aim

  // Fails when a filler cell resolves to the filler block, or the target is handed the principal's cell instead of the cell clicked or loses the hit.
  [Fact]
  public void Fit_OnFillerReachesPrincipal()
  {
    var scene = CellScene.Standing();
    var hit = new Vec3d(0.25, 0.5, 0.75);

    HandFitAim.Cell? aim = HandFitAim.OfCell(
      scene.World.Accessor,
      Filler,
      hit,
      scene.Player.ActiveSlot.Itemstack!,
      out string? why
    );

    Assert.Null(why);
    Assert.NotNull(aim);
    Assert.Same(scene.Post, aim.Target);
    Assert.Equal(Principal, aim.Principal);
    Assert.Equal(Filler, aim.At.Cell);
    Assert.Equal(hit, aim.At.Hit);
    Assert.Equal(Filler, scene.Post.PlannedAt?.Cell);
  }

  // Fails when the ghost falls back to the default mesh although the target answers its own.
  [Fact]
  public void Fit_GhostFromTarget()
  {
    var scene = CellScene.Standing();
    HandFitAim.Cell aim = HandFitAim.OfCell(
      scene.World.Accessor,
      Filler,
      null,
      scene.Player.ActiveSlot.Itemstack!,
      out _
    )!;

    IReadOnlyList<HandFitMesh>? meshes = HandAssemblyFitGhost.Of(
      Substitute.For<ICoreClientAPI>(),
      aim,
      scene.Player.ActiveSlot.Itemstack!
    );

    Assert.Same(scene.Post.Meshes, meshes);
  }

  // Fails when the aim hands the target's ghost the cell centre instead of the hit the player aims.
  [Fact]
  public void The_ghost_is_asked_at_the_aimed_hit()
  {
    var scene = CellScene.Standing();
    float[] low = ExCellFrames.Turn(BlockFacing.SOUTH, BlockFacing.EAST);
    float[] high = ExCellFrames.Turn(BlockFacing.SOUTH, BlockFacing.WEST);
    scene.Post.FrameAt = at => at.Hit.Z < 0.5 ? low : high;

    foreach ((double z, float[] want) in new[] { (0.25, low), (0.75, high) })
    {
      HandFitAim.Cell aim = HandFitAim.OfCell(
        scene.World.Accessor,
        Filler,
        new Vec3d(0.5, 0.5, z),
        scene.Player.ActiveSlot.Itemstack!,
        out _
      )!;

      IReadOnlyList<HandFitMesh>? meshes = HandAssemblyFitGhost.Of(
        Substitute.For<ICoreClientAPI>(),
        aim,
        scene.Player.ActiveSlot.Itemstack!
      );

      Assert.Equal(want, Assert.Single(meshes!).Frame);
    }
  }

  #endregion

  #region Server

  // Fails when the companions the plan names are not taken from the inventory with the fit.
  [Fact]
  public void Fit_TakesCompanionsFromInventory()
  {
    var scene = CellScene.Standing();

    Assert.Null(scene.Fit());

    Assert.Equal(1, scene.Carried(scene.Washer));
    Assert.Equal(8, scene.Carried(scene.Bolt));
    Assert.Equal(2, scene.Player.ActiveSlot.StackSize);
    Assert.True(scene.Post.Fitted);
  }

  // Fails when a companion that is the held item's own code counts the held one in its count: a stack of two fits as a pair, a stack of one is refused.
  [Fact]
  public void Fit_CompanionMayBeTheHeldItem()
  {
    var scene = CellScene.Standing(washers: 0);
    scene.Post.CompanionCode = "test:shaft";
    scene.Post.CompanionCount = 1;
    scene.Player.Hold(new ItemStack(scene.Shaft, 2));

    Assert.Null(scene.Fit());

    Assert.Equal(0, scene.Carried(scene.Shaft));
    Assert.True(scene.Post.Fitted);

    var single = CellScene.Standing(washers: 0);
    single.Post.CompanionCode = "test:shaft";
    single.Post.CompanionCount = 1;
    single.Player.Hold(new ItemStack(single.Shaft, 1));

    Assert.Equal(HandAssemblyServer.NeedsCompanion, single.Fit()!.Code);
    Assert.Equal(1, single.Carried(single.Shaft));
  }

  // Fails when a missing companion is not refused by name, or anything is taken despite the refusal.
  [Fact]
  public void Fit_RefusedWhenACompanionIsMissing()
  {
    var scene = CellScene.Standing(washers: 1);

    AssemblyResult? refusal = scene.Fit();

    Assert.Equal(HandAssemblyServer.NeedsCompanion, refusal!.Code);
    Assert.Equal("2", refusal.Args[0]);
    Assert.Equal(1, scene.Carried(scene.Washer));
    Assert.Equal(10, scene.Carried(scene.Bolt));
    Assert.Equal(3, scene.Player.ActiveSlot.StackSize);
    Assert.Equal(0, scene.Wear);
    Assert.False(scene.Post.Fitted);
  }

  // Fails when the arguments a target appends to its failure code stay in the code (mutant: FitRefusal passes the failure whole).
  [Fact]
  public void Fit_RefusedWithTheArgumentsTheTargetAppended()
  {
    var scene = CellScene.Standing();
    scene.Post.FitFailure = "testrefused|stone|2";

    AssemblyResult? refusal = scene.Fit();

    Assert.Equal("testrefused", refusal!.Code);
    Assert.Equal(["stone", "2"], refusal.Args);
    Assert.False(scene.Post.Fitted);
  }

  #endregion

  #region Take-off

  // Fails when a take-off of the fitted part leaves out the fasteners the fit spent.
  [Fact]
  public void FitTakeOff_ReturnsPartAndFasteners()
  {
    var scene = CellScene.Fitted();

    Assert.Null(scene.TakeOff());

    Assert.Equal(10, scene.Carried(scene.Bolt));
    Assert.Equal(3, scene.Carried(scene.Shaft));
    Assert.False(scene.Post.Fitted);
  }

  // Fails when the companions the fit took are not returned with the part.
  [Fact]
  public void FitTakeOff_ReturnsCompanions()
  {
    var scene = CellScene.Fitted();

    Assert.Null(scene.TakeOff());

    Assert.Equal(3, scene.Carried(scene.Washer));
  }

  // Fails when the take-off asks the fit's own tool: the target names the wrench for the take-off and the fit's tool is a hammer, so the hammer in the main hand is refused and the wrench takes the part off.
  [Fact]
  public void FitTakeOff_UsesTheTargetsTool()
  {
    var scene = CellScene.Fitted();
    scene.Post.RemovalTool = "test:wrench-*";
    scene.SpecTool("test:hammer-*");

    Assert.Equal(
      HandAssemblyServer.NeedsToolMain,
      scene.TakeOff(withTool: true, tool: "test:hammer-iron")!.Code
    );
    Assert.True(scene.Post.Fitted);
    Assert.Null(scene.TakeOff());
    Assert.False(scene.Post.Fitted);
  }

  // Fails when a fitted part whose removal names no tool is taken off with the fit's tool, not the spec's take-off tool.
  [Fact]
  public void FitTakeOff_WithoutItsOwnToolWantsTheTakeOffTool()
  {
    var scene = CellScene.Fitted();
    scene.SpecTakeOff("test:crowbar-*");
    scene.World.RegisterItem("test:crowbar-iron").Durability = 100;

    Assert.Equal(
      HandAssemblyServer.NeedsToolMain,
      scene.TakeOff(withTool: true, tool: "test:hammer-iron")!.Code
    );
    Assert.True(scene.Post.Fitted);
    Assert.Null(scene.TakeOff(withTool: true, tool: "test:crowbar-iron"));
    Assert.False(scene.Post.Fitted);
  }

  // Fails when the tool in the main hand is not required: a take-off with the tool elsewhere changes nothing.
  [Fact]
  public void FitTakeOff_RefusedWithoutTool()
  {
    var scene = CellScene.Fitted();

    Assert.Equal(
      HandAssemblyServer.NeedsToolMain,
      scene.TakeOff(withTool: false)!.Code
    );

    Assert.True(scene.Post.Fitted);
    Assert.Equal(8, scene.Carried(scene.Bolt));
  }

  #endregion

  #region Refusal

  // Fails when OfCell drops the plan on a code: the refused fit loses its plan, its ghost and its refusal.
  [Fact]
  public void A_refused_cell_fit_keeps_its_ghost_in_the_refused_colour()
  {
    var scene = CellScene.Standing();
    scene.Post.RefusedCode = "testrefused";
    HandAssemblyControl control = scene.Control(out _, out _);

    control.Refresh(scene.World.World, scene.Player.Player, scene.Aim);

    Assert.Equal(Filler, control.FitAt);
    Assert.NotNull(control.FitCell);
    Assert.Equal("testrefused", control.FitCell.Refusal);
    Assert.Equal("testrefused", control.FitRefusal);
    Assert.True(control.Short);
    Assert.Equal(
      ProjectionColors.Refused,
      HandAssemblyClient.GhostColor(0, control.Short)
    );
  }

  // Fails when the fit ghost is not read, its refusal reads as short, or the drawn parts are left out.
  [Fact]
  public void Drawn_ReadsTheRefusedCellFitWithItsPartAndMeshes()
  {
    var scene = CellScene.Standing();
    scene.Post.RefusedCode = "testrefused";
    HandAssemblyControl control = scene.Control(out _, out _);
    control.Refresh(scene.World.World, scene.Player.Player, scene.Aim);

    JObject drawn = HandAssemblyClient.Drawn(
      control,
      scene.World.World,
      false,
      scene.Post.Meshes,
      scene.Shaft.Code
    )!;

    Assert.Equal("fit", (string?)drawn["projection"]);
    Assert.Equal("refused", (string?)drawn["state"]);
    Assert.NotNull(drawn["line"]);
    Assert.Equal("test:post", (string?)drawn["code"]);
    Assert.Equal("test:shaft", (string?)drawn["part"]);
    Assert.Equal(
      [1.0, 0, 0],
      drawn["parts"]![0]!["place"]!.Select(v => (double)v)
    );
  }

  // Fails when Press sends the cell fit while FitRefusal is set.
  [Fact]
  public void A_press_on_a_refused_cell_fit_shows_the_code_and_sends_nothing()
  {
    var scene = CellScene.Standing();
    scene.Post.RefusedCode = "testrefused";
    HandAssemblyControl control = scene.Control(
      out HandAssemblyControlTests.SentPackets channel,
      out List<string> refusals
    );

    Assert.True(
      control.Press(scene.World.World, scene.Player.Player, scene.Aim, true)
    );

    Assert.Equal(["testrefused"], refusals);
    Assert.Empty(channel.Sent);
  }

  // Fails when the ghost's refusal shows the code with its appended arguments still in it (mutant: Press passes FitRefusal whole).
  [Fact]
  public void A_press_on_a_refused_fit_shows_the_code_without_its_arguments()
  {
    var scene = CellScene.Standing();
    scene.Post.RefusedCode = "testrefused|stone";
    HandAssemblyControl control = scene.Control(
      out HandAssemblyControlTests.SentPackets channel,
      out List<string> refusals
    );

    control.Press(scene.World.World, scene.Player.Player, scene.Aim, true);

    Assert.Equal(["testrefused"], refusals);
  }

  // Keeps today's drop of a null plan; no mutation of its own beyond the aim-keeping test's.
  [Fact]
  public void A_null_plan_with_a_code_still_drops_the_aim()
  {
    var scene = CellScene.Standing();
    scene.Post.RefusedCode = "testrefused";
    scene.Post.PlansNothing = true;
    HandAssemblyControl control = scene.Control(out _, out _);

    control.Refresh(scene.World.World, scene.Player.Player, scene.Aim);

    Assert.Null(control.FitAt);
    Assert.Null(control.FitCell);
    Assert.Null(control.FitRefusal);
  }

  #endregion

  #region Server

  // Fails when FitCell reads only a null plan as a refusal: the refused fit is made and spends the held item.
  [Fact]
  public void The_server_refuses_a_refused_cell_fit_and_spends_nothing()
  {
    var scene = CellScene.Standing();
    scene.Post.RefusedCode = "testrefused";

    Assert.Equal("testrefused", scene.Fit()?.Code);

    Assert.False(scene.Post.Fitted);
    Assert.Equal(3, scene.Player.ActiveSlot.StackSize);
    Assert.Equal(10, scene.Carried(scene.Bolt));
    Assert.Equal(3, scene.Carried(scene.Washer));
    Assert.Equal(0, scene.Wear);
  }

  #endregion

  private sealed class CellScene
  {
    private CellScene(int washers)
    {
      World = new TestWorld();
      Player = World.Player();
      Player.StandAt(Principal, BlockFacing.SOUTH);
      Player.GameMode = EnumGameMode.Survival;
      Wrench = new WearCounter
      {
        Code = new AssetLocation("test:wrench-iron"),
        ItemId = 900,
        Durability = 100,
        StorageFlags =
          EnumItemStorageFlags.General | EnumItemStorageFlags.Offhand,
      };
      World.Register(Wrench);
      Bolt = World.RegisterItem("test:bolt");
      Shaft = World.RegisterItem("test:shaft");
      Washer = World.RegisterItem("test:washer");
      Player.Hold(new ItemStack(Shaft, 3));
      Player.Hotbar[1].Itemstack = new ItemStack(Bolt, 10);
      Player.Hotbar[2].Itemstack =
        washers > 0 ? new ItemStack(Washer, washers) : null;
      Player.HoldOffHand(new ItemStack(Wrench));
      Player.Player.InventoryManager.Inventories["backpack-test"] =
        TestInventory.Of(World, 4, "backpack-test");
      Post = new CellPost(Shaft, Washer)
      {
        Attributes = new JsonObject(JToken.Parse(Spec)),
      };
      TestBlocks.Configure(Post, "test:post", 400);
      World.Register(Post);
      World.Place(
        Principal.AddCopy(BlockFacing.DOWN),
        TestBlocks.Configure(new Block(), "game:rock", 5)
      );
      World.Place(Principal, Post);
      World.PlaceFiller(Filler, null, Principal);
    }

    public TestWorld World { get; }
    public TestPlayer Player { get; }
    public Item Wrench { get; }
    public int Wear => ((WearCounter)Wrench).Uses;
    public Item Bolt { get; }
    public Item Shaft { get; }
    public Item Washer { get; }
    public CellPost Post { get; }

    /// <summary>Gives the principal's block another fit tool.</summary>
    public void SpecTool(string tool) =>
      Post.Attributes = new JsonObject(
        JToken.Parse(Spec.Replace("test:wrench-*", tool))
      );

    /// <summary>Gives the principal's block a take-off tool apart from its fit tool.</summary>
    public void SpecTakeOff(string tool) =>
      Post.Attributes = new JsonObject(
        JToken.Parse(
          Spec.Replace("\"perFit\":2", $"\"perFit\":2,\"takeOff\":\"{tool}\"")
        )
      );

    public BlockSelection Aim =>
      new()
      {
        Position = Filler,
        Face = BlockFacing.UP,
        HitPosition = new Vec3d(0.5, 0.5, 0.5),
      };

    public HandAssemblyControl Control(
      out HandAssemblyControlTests.SentPackets channel,
      out List<string> refusals
    )
    {
      var sent = new HandAssemblyControlTests.SentPackets();
      var shown = new List<string>();
      channel = sent;
      refusals = shown;
      return new HandAssemblyControl(sent, (code, _) => shown.Add(code));
    }

    public static CellScene Standing(int washers = 3) => new(washers);

    /// <summary>A scene after a fit on the filler: shaft 2 held, 8 bolts, 1 washer carried, the target holding the part.</summary>
    public static CellScene Fitted()
    {
      var scene = new CellScene(3);
      Assert.Null(scene.Fit());
      return scene;
    }

    public int Carried(Item item) =>
      ExCarried.Count(Player.Player, item.Code.ToString());

    public AssemblyResult? Fit() =>
      HandAssemblyServer.Fit(
        World.World,
        Player.Player,
        new AssemblyFit
        {
          X = Filler.X,
          Y = Filler.Y,
          Z = Filler.Z,
          Dimension = Filler.dimension,
          Slot = Player.ActiveNumber,
          ItemCode =
            Player.ActiveSlot.Itemstack?.Collectible.Code.ToString() ?? "",
          HitX = 0.5,
          HitY = 0.5,
          HitZ = 0.5,
        }
      );

    /// <summary>Takes the fitted part off sneaking, with the tool in the main hand when <paramref name="withTool"/> is set and the shaft otherwise.</summary>
    public AssemblyResult? TakeOff(bool withTool = true, string? tool = null)
    {
      Player.Sneaking = true;
      Player.Hotbar[3].Itemstack = new ItemStack(
        tool == null
          ? Wrench
          : World.World.GetItem(new AssetLocation(tool))
            ?? World.RegisterItem(tool)
      );
      Player.Select(withTool ? 3 : 0);
      return HandAssemblyServer.TakeOff(
        World.World,
        Player.Player,
        new AssemblyTakeOff
        {
          X = Filler.X,
          Y = Filler.Y,
          Z = Filler.Z,
          Dimension = Filler.dimension,
          HitX = 0.5,
          HitY = 0.5,
          HitZ = 0.5,
        }
      );
    }
  }

  private sealed class CellPost(Item shaft, Item washer)
    : Block,
      IHandFitCellTarget
  {
    public bool Fitted;
    public string CompanionCode = "test:washer";
    public int CompanionCount = 2;
    public string? RemovalTool;
    public string? RefusedCode;
    public string? FitFailure;
    public bool PlansNothing;
    public HandFitPoint? PlannedAt;
    public System.Func<HandFitPoint, float[]?>? FrameAt;
    public readonly IReadOnlyList<HandFitMesh> Meshes =
    [
      new HandFitMesh(new MeshData(), new Vec3d(1, 0, 0)),
    ];

    public HandFitPlan? Plan(
      IBlockAccessor accessor,
      BlockPos principal,
      HandFitPoint at,
      ItemStack held,
      out string? failureCode
    )
    {
      PlannedAt = at;
      failureCode = RefusedCode;
      if (PlansNothing)
        return null;
      return new HandFitPlan(
        [new HandFitCompanion(CompanionCode, CompanionCount)],
        2
      );
    }

    public IReadOnlyList<HandFitMesh>? Ghost(
      ICoreClientAPI capi,
      BlockPos principal,
      HandFitPoint at,
      ItemStack held,
      HandFitPlan plan
    ) =>
      FrameAt == null
        ? Meshes
        : [new HandFitMesh(Meshes[0].Mesh, Meshes[0].Place, FrameAt(at))];

    public bool Fit(
      IWorldAccessor world,
      BlockPos principal,
      HandFitPoint at,
      IPlayer player,
      ItemSlot held,
      ref string failureCode
    )
    {
      if (FitFailure != null)
      {
        failureCode = FitFailure;
        return false;
      }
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
        ? new HandFitRemoval(
          [new ItemStack(shaft, 1), new ItemStack(washer, 2)],
          2,
          RemovalTool
        )
        : null;

    public bool TakeOff(
      IWorldAccessor world,
      BlockPos principal,
      HandFitPoint at,
      IPlayer player
    )
    {
      Fitted = false;
      return true;
    }
  }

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
}
#endif
