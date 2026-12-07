using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A new <see cref="TestWorld"/> resolves the vanilla tool patterns a construction stage names.</summary>
public class TestWorldDefaultToolsTests {
  private sealed class StubBlockEntity : BlockEntity;

  // Fails when the constructor registers no default tools, so a stage naming one loads with an error.
  [Theory]
  [InlineData("game:chisel-*", EnumTool.Chisel)]
  [InlineData("game:hammer-*", EnumTool.Hammer)]
  [InlineData("game:wrench-*", EnumTool.Wrench)]
  public void A_stage_naming_a_vanilla_tool_loads_in_a_fresh_world(
    string pattern,
    EnumTool tool
  ) {
    var world = new TestWorld();
    var be = new StubBlockEntity {
      Block = TestBlocks.Configure(new Block(), "stub:toolwork", 5101),
      Pos = new BlockPos(0, 0, 0, 0),
    };
    be.Initialize(world.Api);
    var behavior = new ExRightClickConstructable(be);

    behavior.Initialize(
      world.Api,
      new JsonObject(
        JObject.Parse($$"""{ "stages": [ {}, { "tool": "{{pattern}}" } ] }""")
      )
    );

    Assert.Contains(
      world.World.Collectibles,
      c => c.Code.ToString().StartsWith(pattern[..^1]) && c.Tool == tool
    );
  }

  // Fails when the default hammer and wrench lose their Offhand storage flag (257).
  [Theory]
  [InlineData("game:hammer-iron")]
  [InlineData("game:wrench-iron")]
  public void The_default_hammer_and_wrench_can_be_held_in_the_off_hand(
    string code
  ) {
    using var world = new TestWorld();
    TestPlayer player = world.Player();
    var stack = new ItemStack(world.GetItem(new AssetLocation(code))!);

    player.HoldOffHand(stack);

    Assert.Same(stack, player.OffHandSlot.Itemstack);
  }
}
