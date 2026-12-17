using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Tests a stage ingredient that any one of several codes across item families pays.
/// </summary>
public class ConstructionAnyOfTests {
  private sealed class StubBlockEntity : BlockEntity;

  private static readonly string[] Alternatives =
  [
    "game:burnedbrick-fire",
    "game:refractorybrick-fired-tier*",
  ];

  private sealed record Site(
    TestWorld World,
    ExRightClickConstructable Behavior,
    TestPlayer Payer
  );

  // Stage 1 takes two bricks of any alternative; stage 2 takes two again under its own key.
  private static Site Brickwork(JObject? stages = null) {
    var world = new TestWorld();
    foreach (
      string code in new[]
      {
        "game:burnedbrick-fire",
        "game:burnedbrick-blue",
        "game:refractorybrick-fired-tier1",
        "game:refractorybrick-fired-tier2",
        "game:refractorybrick-raw-tier1",
      }
    )
      world.RegisterItem(code);
    var be = new StubBlockEntity {
      Block = TestBlocks.Configure(new Block(), "stub:brickwork", 5004),
      Pos = new BlockPos(0, 0, 0, 0),
    };
    be.Initialize(world.Api);
    var behavior = new ExRightClickConstructable(be);
    JObject properties =
      stages
      ?? new ConstructionStages()
        .Stage(_ => { })
        .Stage(s => s.RequireAnyOf(Alternatives, 2, "stub:brick"))
        .Stage(s => s.RequireAnyOf(Alternatives, 2, "stub:brick"))
        .Build();
    behavior.Initialize(world.Api, new JsonObject(properties));
    return new Site(world, behavior, world.Player());
  }

  private static void Offer(Site site, params string[] stacks) {
    for (int i = 0; i < site.Payer.Hotbar.Count; i++)
      site.Payer.Hotbar[i].Itemstack =
        i < stacks.Length
          ? new ItemStack(
            site.World.GetItem(new AssetLocation(stacks[i].Split(' ')[0])),
            int.Parse(stacks[i].Split(' ')[1])
          )
          : null;
  }

  private static ExRightClickConstruction Rcc(
    ExRightClickConstructable behavior
  ) => (ExRightClickConstruction)ReflectionHelpers.GetField(behavior, "rcc")!;

  private static Dictionary<string, string> Stored(
    ExRightClickConstructable behavior
  ) =>
    (Dictionary<string, string>)
      ReflectionHelpers.GetField(Rcc(behavior), "StoredWildCards")!;

  private static int Interact(Site site) {
    EnumHandling handling = EnumHandling.PassThrough;
    site.Behavior.OnBlockInteractStart(
      site.World.World,
      site.Payer.Player,
      new BlockSelection { Position = new BlockPos(0, 0, 0, 0) },
      ref handling
    );
    return (int)
      ReflectionHelpers.GetField(Rcc(site.Behavior), "CurrentCompletedStage")!;
  }

  private static int Held(Site site) => site.Payer.Hotbar.Sum(s => s.StackSize);

  // Fails when the any-of pattern is matched as a plain code or only for its first alternative:
  // the tier brick or the fire brick is then refused.
  [Theory]
  [InlineData("game:burnedbrick-fire")]
  [InlineData("game:refractorybrick-fired-tier1")]
  [InlineData("game:refractorybrick-fired-tier2")]
  public void A_stage_takes_each_alternative(string code) {
    Site site = Brickwork();
    Offer(site, code + " 2");

    Assert.Equal(1, Interact(site));
    Assert.Equal(0, Held(site));
    Assert.Equal(code, Stored(site.Behavior)["anyof1_0"]);
  }

  // Fails when the pattern matches by prefix or by a bare wildcard: a blue or an unfired brick is
  // then taken.
  [Theory]
  [InlineData("game:burnedbrick-blue")]
  [InlineData("game:refractorybrick-raw-tier1")]
  public void A_stage_refuses_a_code_outside_the_alternatives(string code) {
    Site site = Brickwork();
    Offer(site, code + " 2");

    Assert.Equal(0, Interact(site));
    Assert.Equal(2, Held(site));
  }

  // Fails when the payment walks the hotbar in slot order: the first slot's alternative is then taken over the held
  // one, or the two together are refused (mutant: PayingOrder returns the hotbar as it lies).
  [Theory]
  [InlineData(2)]
  [InlineData(1)]
  public void The_held_alternative_pays_before_the_others(int first) {
    Site site = Brickwork();
    Offer(
      site,
      $"game:burnedbrick-fire {first}",
      "game:refractorybrick-fired-tier1 2"
    );
    site.Payer.Select(1);

    Assert.Equal(1, Interact(site));
    Assert.Equal(first, site.Payer.Hotbar[0].StackSize);
    Assert.True(site.Payer.Hotbar[1].Empty);
    Assert.Equal(
      "game:refractorybrick-fired-tier1",
      Stored(site.Behavior)["anyof1_0"]
    );
  }

  // Fails when a stage short of its count takes what it was given.
  [Fact]
  public void A_short_payment_takes_nothing() {
    Site site = Brickwork();
    Offer(site, "game:burnedbrick-fire 1");

    Assert.Equal(0, Interact(site));
    Assert.Equal(1, Held(site));
  }

  // Fails when the one-material rule skips an ingredient with no variant group: two alternatives
  // are then taken in one stage.
  [Fact]
  public void A_stage_refuses_two_alternatives_paid_together() {
    Site site = Brickwork();
    Offer(
      site,
      "game:burnedbrick-fire 1",
      "game:refractorybrick-fired-tier1 1"
    );

    Assert.Equal(0, Interact(site));
    Assert.Equal(2, Held(site));
    Assert.Empty(Stored(site.Behavior));
  }

  // Fails when a second slot of the alternative already taken counts as a second alternative.
  [Fact]
  public void A_stage_paid_in_one_alternative_over_two_slots_is_taken() {
    Site site = Brickwork();
    Offer(
      site,
      "game:refractorybrick-fired-tier2 1",
      "game:refractorybrick-fired-tier2 1"
    );

    Assert.Equal(1, Interact(site));
    Assert.Equal(0, Held(site));
  }

  // Fails when stage 2 is bound to the alternative stage 1 was paid in: each stage is paid
  // in any alternative.
  [Fact]
  public void Each_stage_is_paid_in_its_own_alternative() {
    Site site = Brickwork();
    Offer(site, "game:burnedbrick-fire 2");
    Interact(site);
    Offer(site, "game:refractorybrick-fired-tier2 2");

    Assert.Equal(2, Interact(site));
    Assert.Equal(
      "game:refractorybrick-fired-tier2",
      Stored(site.Behavior)["anyof2_0"]
    );
  }

  // Fails when a broken construction returns nothing for an any-of stage, or the first
  // alternative instead of the one paid.
  [Fact]
  public void Breaking_returns_the_alternative_paid() {
    Site site = Brickwork();
    Offer(site, "game:refractorybrick-fired-tier2 2");
    Interact(site);

    ItemStack drop = Assert.Single(
      site.Behavior.GetConstructionDrops(1f, new Random(1))
    );

    Assert.Equal(
      "game:refractorybrick-fired-tier2",
      drop.Collectible.Code.ToString()
    );
    Assert.Equal(2, drop.StackSize);
  }

  // Fails when an any-of ingredient resolves to no stacks: the hint then lists nothing or only
  // one family.
  [Fact]
  public void The_hint_lists_every_alternative() {
    Site site = Brickwork();

    WorldInteraction[]? hint = site.Behavior.GetConstructionInteractionHelp();

    WorldInteraction interaction = Assert.Single(hint!);
    Assert.Equal(
      [
        "game:burnedbrick-fire 2",
        "game:refractorybrick-fired-tier1 2",
        "game:refractorybrick-fired-tier2 2",
      ],
      interaction
        .Itemstacks.Select(s => $"{s.Collectible.Code} {s.StackSize}")
        .Order(StringComparer.Ordinal)
    );
  }

  // Fails when the held stack is not matched against the pattern, so a brick in hand does not
  // light the stage's cue.
  [Fact]
  public void The_next_stage_takes_a_held_alternative_only() {
    Site site = Brickwork();
    ItemStack Of(string code) =>
      new(site.World.GetItem(new AssetLocation(code)), 1);

    Assert.True(Rcc(site.Behavior).NextStageTakes(Of("game:burnedbrick-fire")));
    Assert.True(
      Rcc(site.Behavior).NextStageTakes(Of("game:refractorybrick-fired-tier1"))
    );
    Assert.False(
      Rcc(site.Behavior).NextStageTakes(Of("game:burnedbrick-blue"))
    );
  }

  // Fails when the helper writes the pattern anywhere but the whole code: a leading domain or a
  // trailing alternative would then match too much or nothing.
  [Fact]
  public void AnyOfCode_composes_one_anchored_pattern() {
    Assert.Equal(
      "@(game:burnedbrick-fire|game:refractorybrick-fired-tier.*)",
      ConstructionStage.AnyOfCode(Alternatives)
    );
    Assert.Equal("@(a:b\\.c)", ConstructionStage.AnyOfCode("a:b.c"));
  }

  // Fails when a JSON stage writing the "@" code is not read as the helper's: the declarative form
  // takes the same code and the same alternatives.
  [Fact]
  public void The_declarative_form_takes_the_same_alternatives() {
    var stages = new JObject {
      ["stages"] = new JArray
      {
        new JObject(),
        new JObject
        {
          ["requireStacks"] = new JArray
          {
            new JObject
            {
              ["type"] = "item",
              ["code"] =
                "@(game:burnedbrick-fire|game:refractorybrick-fired-tier1)",
              ["quantity"] = 1,
              ["storeAs"] = "brick",
            },
          },
        },
      },
    };
    Site site = Brickwork(stages);
    Offer(site, "game:refractorybrick-fired-tier1 1");

    Assert.Equal(1, Interact(site));
    Offer(site, "game:refractorybrick-fired-tier2 1");
    Assert.Equal(
      "game:refractorybrick-fired-tier1",
      Stored(site.Behavior)["brick"]
    );
  }
}
