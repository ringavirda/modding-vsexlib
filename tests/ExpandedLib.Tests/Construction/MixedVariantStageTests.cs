using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A stage whose wildcard bill and any-of bill both accept the same bricks is judged for one
/// material on what each bill would actually take.</summary>
public class MixedVariantStageTests {
  private sealed class HostEntity : BlockEntity;

  private sealed class Site {
    public readonly TestWorld World = new();
    public readonly TestPlayer Player;
    public readonly ExRightClickConstructable Host;

    public Site(string[] stacks, bool exactFirst = false) {
      foreach (string tier in new[] { "a", "b" })
        World.RegisterItem($"test:brick-{tier}").VariantStrict["tier"] = tier;
      World.RegisterItem("test:clay");
      Player = World.Player();
      Player.GameMode = EnumGameMode.Survival;
      for (int i = 0; i < stacks.Length; i++)
        Player.Hotbar[i].Itemstack = new ItemStack(
          World.GetItem(new AssetLocation(stacks[i].Split(' ')[0])),
          int.Parse(stacks[i].Split(' ')[1])
        );
      var entity = new HostEntity {
        Block = TestBlocks.Configure(new Block(), "test:brickcourse", 742),
        Pos = new BlockPos(0, 0, 0, 0),
      };
      entity.Initialize(World.Api);
      Host = new ExRightClickConstructable(entity);
      JObject properties = new Definitions.ConstructionStages()
        .Stage(_ => { })
        .Stage(s => {
          if (exactFirst) {
            s.Require("test:brick-a", 2)
              .Require(
                "test:brick-*",
                3,
                storeWildCard: "tier",
                allowedVariants: ["a", "b"],
                storeAs: "brick"
              );
            return;
          }
          s.Require(
              "test:brick-*",
              2,
              storeWildCard: "tier",
              allowedVariants: ["a", "b"],
              storeAs: "brick"
            )
            .RequireAnyOf(["test:clay", "test:brick-*"], 3, storeAs: "fire");
        })
        .Build();
      Host.Initialize(World.Api, new JsonObject(properties));
    }

    public int Carried => Player.Hotbar.Sum(s => s.Itemstack?.StackSize ?? 0);

    public int Click() {
      EnumHandling handling = EnumHandling.PassThrough;
      Host.OnBlockInteractStart(
        World.World,
        Player.Player,
        new BlockSelection { Position = new BlockPos(0, 0, 0, 0) },
        ref handling
      );
      return (int)
        ReflectionHelpers.GetField(
          ReflectionHelpers.GetField(Host, "rcc")!,
          "CurrentCompletedStage"
        )!;
    }

    public string? Stored(string key) =>
      (
        (Dictionary<string, string>)
          ReflectionHelpers.GetField(
            ReflectionHelpers.GetField(Host, "rcc")!,
            "StoredWildCards"
          )!
      ).GetValueOrDefault(key);
  }

  // Fails when ConstructionPayment.MixedVariant counts each slot's whole stack for every bill.
  [Fact]
  public void Each_bill_paid_from_its_own_stack_is_admitted() {
    var site = new Site(["test:brick-b 2", "test:brick-a 3"]);

    Assert.Equal(1, site.Click());
    Assert.Equal(0, site.Carried);
    Assert.Equal("b", site.Stored("brick"));
    Assert.Equal("test:brick-a", site.Stored("fire"));
  }

  // Fails when ConstructionPayment.MixedVariant counts each slot's whole stack for every bill.
  [Fact]
  public void An_any_of_bill_split_across_two_bricks_is_refused() {
    var site = new Site(["test:brick-a 3", "test:brick-b 2"]);

    Assert.Equal(0, site.Click());
    Assert.Equal(5, site.Carried);
  }

  // Fails when AdmitsOneMaterial skips the bills that store nothing, so the exact bill never drains its stack.
  [Fact]
  public void An_exact_bill_listed_first_drains_its_stack_before_a_storing_bill_reads_it() {
    var site = new Site(["test:brick-a 2", "test:brick-b 3"], exactFirst: true);

    Assert.Equal(1, site.Click());
    Assert.Equal(0, site.Carried);
    Assert.Equal("b", site.Stored("brick"));
  }
}
