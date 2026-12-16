using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A stage with two bills that both accept one stack takes from that stack only what it has left after the first bill.</summary>
public class SharedStackStageTests {
  private static readonly BlockPos Machine = new(10, 1, 10, 0);

  private sealed class HostEntity : BlockEntity;

  private sealed class Site {
    public readonly TestWorld World = new();
    public readonly TestPlayer Player;
    public readonly Item Brick;
    public readonly ExRightClickConstructable Host;

    public Site(params int[] stacks) {
      Brick = World.RegisterItem("test:brick");
      Player = World.Player();
      Player.GameMode = EnumGameMode.Survival;
      for (int i = 0; i < stacks.Length; i++)
        Player.Hotbar[i].Itemstack = new ItemStack(Brick, stacks[i]);

      var entity = new HostEntity();
      World.Place(
        Machine,
        TestBlocks.Configure(new Block(), "test:brickhost", 741),
        entity
      );
      World.Initialize(entity);
      Host = new ExRightClickConstructable(entity);
      entity.Behaviors.Add(Host);
      Host.Initialize(
        World.Api,
        new JsonObject(
          JToken.Parse(
            """
            {"stages":[
              {},
              {"requireStacks":[
                {"type":"item","code":"test:brick","quantity":2},
                {"type":"item","code":"test:brick","quantity":3}
              ]}
            ]}
            """
          )
        )
      );
    }

    public int Carried => Player.Hotbar.Sum(s => s.Itemstack?.StackSize ?? 0);

    public bool Click() {
      EnumHandling handling = EnumHandling.PassThrough;
      return Host.OnBlockInteractStart(
        World.World,
        Player.Player,
        new BlockSelection { Position = Machine.Copy() },
        ref handling
      );
    }
  }

  // Fails when TryConsumeIngredients counts a slot's whole stack for each bill instead of what it has left.
  [Fact]
  public void One_stack_short_of_both_bills_is_refused_and_left_whole() {
    var site = new Site(4);

    site.Click();

    Assert.Equal(0, site.Host.CurrentCompletedStage);
    Assert.Equal(4, site.Carried);
  }

  // Fails when TryConsumeIngredients takes more than the stack holds, or leaves the stack short of the sum.
  [Fact]
  public void One_stack_holding_both_bills_pays_exactly_their_sum() {
    var site = new Site(7);

    Assert.True(site.Click());

    Assert.Equal(1, site.Host.CurrentCompletedStage);
    Assert.Equal(2, site.Carried);
  }

  // Fails when TryConsumeIngredients counts a slot's whole stack for each bill, so the second stack is never reached.
  [Fact]
  public void Two_stacks_pay_one_bill_each() {
    var site = new Site(2, 3);

    Assert.True(site.Click());

    Assert.Equal(1, site.Host.CurrentCompletedStage);
    Assert.Equal(0, site.Carried);
  }
}
