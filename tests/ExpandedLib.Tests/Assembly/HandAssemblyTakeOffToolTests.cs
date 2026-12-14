using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Definitions;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;
using Scene = ExpandedLib.Tests.HandAssemblyFixTests.Scene;

namespace ExpandedLib.Tests;

/// <summary>A part that names a take-off tool comes off with it in the main hand, while the fit tool stays the one in the off hand.</summary>
public class HandAssemblyTakeOffToolTests {
  private static readonly BlockPos Cell = new(64, 16, 64, 0);
  private static readonly BlockPos Ground = new(64, 15, 64, 0);

  private const string KeyedJson =
    """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":2,"takeOff":"test:crowbar-*"}}""";

  public HandAssemblyTakeOffToolTests() => TestModDomain.Register();

  private static (Scene Scene, Item Crowbar) Fixed() {
    var scene = Scene.Standing(["ns"]);
    Item crowbar = scene.World.RegisterItem("test:crowbar-iron");
    crowbar.Durability = 100;
    scene.Bolts(10);
    scene.Parts = 2;
    Assert.Null(scene.Fix("ns", Ground, BlockFacing.UP));
    Assert.Null(scene.Fix("ns", Cell, BlockFacing.NORTH));
    scene.Part("ns").Attributes = new JsonObject(JToken.Parse(KeyedJson));
    scene.Player.Sneaking = true;
    return (scene, crowbar);
  }

  private static AssemblyResult? TakeOff(Scene scene) =>
    HandAssemblyServer.TakeOff(
      scene.World.World,
      scene.Player.Player,
      new AssemblyTakeOff {
        X = Cell.X,
        Y = Cell.Y,
        Z = Cell.Z,
      }
    );

  // Fails when TakeOffPiece matches the fit tool, so the wrench in the main hand takes the piece off.
  [Fact]
  public void A_spec_naming_a_take_off_tool_refuses_the_fit_tool() {
    var (scene, _) = Fixed();
    scene.Player.Hold(new ItemStack(scene.Wrench));

    AssemblyResult? refused = TakeOff(scene);

    Assert.Equal(HandAssemblyServer.NeedsToolMain, refused!.Code);
    Assert.Equal(
      HandAssemblyServer.ToolNoun(scene.World.World, "test:crowbar-*"),
      refused.Args[0]
    );
    Assert.NotEqual(0, scene.World.World.BlockAccessor.GetBlock(Cell).Id);
    Assert.True(scene.RecordAt(Cell).Fixed);
    Assert.Equal(8, scene.Carried);
  }

  // Fails when the wear is not paid once per take-off.
  [Fact]
  public void The_take_off_tool_takes_the_piece_off_returns_its_keys_and_wears_once() {
    var (scene, crowbar) = Fixed();
    scene.Player.Hold(new ItemStack(crowbar));

    Assert.Null(TakeOff(scene));

    Assert.Equal(0, scene.World.World.BlockAccessor.GetBlock(Cell).Id);
    Assert.Equal(10, scene.Carried);
    Assert.Equal(
      99,
      crowbar.GetRemainingDurability(scene.Player.ActiveSlot.Itemstack)
    );
  }

  // Fails when Of drops takeOff, the def does not write it or writes it when null, or TakeOffTool does not fall back to Tool.
  [Fact]
  public void The_take_off_tool_is_read_from_json_and_written_by_the_def() {
    JObject keyed = ExBlockDef
      .Create("test", "c")
      .HandAssembly(
        "game:hammer-*",
        "iiex:shaftkey",
        1,
        takeOff: "game:crowbar-*"
      )
      .ToJson();
    JObject plain = ExBlockDef
      .Create("test", "b")
      .HandAssembly("game:hammer-*", "iiex:shaftkey", 1)
      .ToJson();

    Assert.Equal(
      "game:crowbar-*",
      (string?)keyed["attributes"]!["handAssembly"]!["takeOff"]
    );
    Assert.Null(plain["attributes"]!["handAssembly"]!["takeOff"]);

    HandAssemblySpec read = HandAssemblySpec.Of(
      new Block {
        Attributes = new JsonObject(keyed["attributes"]!.DeepClone()),
      }
    )!;
    HandAssemblySpec bare = HandAssemblySpec.Of(
      new Block {
        Attributes = new JsonObject(plain["attributes"]!.DeepClone()),
      }
    )!;
    Assert.Equal("game:crowbar-*", read.TakeOff);
    Assert.Equal("game:crowbar-*", read.TakeOffTool);
    Assert.Equal("game:hammer-*", read.Tool);
    Assert.Null(bare.TakeOff);
    Assert.Equal("game:hammer-*", bare.TakeOffTool);
  }

  // Fails when the control's fixed-piece aim matches the fit tool: the wrench then sends a take-off and the crowbar does not.
  [Fact]
  public void The_client_aims_a_take_off_with_the_take_off_tool() {
    var (scene, crowbar) = Fixed();
    BlockSelection aim = Scene.Select(Cell, BlockFacing.UP);

    scene.Player.Hold(new ItemStack(scene.Wrench));
    var wrong = new HandAssemblyControlTests.Driver(scene, aim).Start();
    wrong.Control.Press(
      scene.World.World,
      scene.Player.Player,
      aim,
      sneak: true
    );

    scene.Player.Hold(new ItemStack(crowbar));
    var right = new HandAssemblyControlTests.Driver(scene, aim).Start();
    right.Control.Press(
      scene.World.World,
      scene.Player.Player,
      aim,
      sneak: true
    );

    Assert.Empty(wrong.Channel.Sent);
    Assert.IsType<AssemblyTakeOff>(Assert.Single(right.Channel.Sent));
  }
}
