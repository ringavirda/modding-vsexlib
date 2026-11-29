using System;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A construction stage paid by a click with its tool: the tool in the main hand, the off-hand
/// tool, the wear, and the materials taken at the click.</summary>
public class ConstructionToolTests {
  private sealed class StubBlockEntity : BlockEntity;

  private sealed class Site {
    public readonly TestWorld World = new();
    public readonly IAnimationManager Animations =
      Substitute.For<IAnimationManager>();
    public readonly ExRightClickConstructable Behavior;
    public readonly TestPlayer Payer;
    public readonly Item Hammer;
    public readonly Item Chisel;
    public readonly Item Tongs;
    public readonly Item Rod;

    public Site(
      System.Func<
        Definitions.ConstructionStages,
        Definitions.ConstructionStages
      >? stages = null,
      JObject? properties = null,
      bool client = false,
      string? expectedError = null
    ) {
      if (expectedError != null)
        World.Log.Expect(EnumLogType.Error, expectedError);
      Hammer = World.RegisterItem("game:hammer-iron");
      Hammer.Tool = EnumTool.Hammer;
      Hammer.Durability = 100;
      Chisel = World.RegisterItem("test:chisel-iron");
      Chisel.Tool = EnumTool.Chisel;
      Chisel.Durability = 100;
      Tongs = World.RegisterItem("test:tongs-iron");
      Tongs.Durability = 100;
      Rod = World.RegisterItem("test:rod");
      foreach (Item tool in new[] { Hammer, Chisel, Tongs })
        tool.StorageFlags |= EnumItemStorageFlags.Offhand;
      ICoreAPI api = client ? World.ClientApi : World.Api;
      var be = new StubBlockEntity {
        Block = TestBlocks.Configure(new Block(), "stub:toolwork", 5101),
        Pos = new BlockPos(0, 0, 0, 0),
      };
      be.Initialize(api);
      Behavior = new ExRightClickConstructable(be);
      Behavior.Initialize(
        api,
        new JsonObject(
          properties
            ?? (
              stages
              ?? (
                s =>
                  s.Stage(_ => { })
                    .Stage(t => t.Tool("game:hammer-*").Require("test:rod", 1))
              )
            )(new Definitions.ConstructionStages())
              .Build()
        )
      );
      Payer = World.Player();
      Payer.GameMode = EnumGameMode.Survival;
      Payer.Entity.AnimManager = Animations;
      Payer.Hotbar[1].Itemstack = new ItemStack(Rod, 2);
      Payer.Hold(new ItemStack(Hammer));
    }

    public int Stage => Behavior.CurrentCompletedStage;

    public int Durability =>
      Hammer.GetRemainingDurability(Payer.ActiveSlot.Itemstack);

    public int ChiselDurability =>
      Chisel.GetRemainingDurability(Payer.ActiveSlot.Itemstack);

    public int TongsDurability =>
      Tongs.GetRemainingDurability(Payer.ActiveSlot.Itemstack);

    public int Rods => Payer.Hotbar[1].Itemstack?.StackSize ?? 0;

    public bool Start(TestPlayer? by = null) {
      EnumHandling handling = EnumHandling.PassThrough;
      return Behavior.OnBlockInteractStart(
        World.World,
        (by ?? Payer).Player,
        new BlockSelection { Position = new BlockPos(0, 0, 0, 0) },
        ref handling
      );
    }
  }

  private static Definitions.ConstructionStages ChiselStage(
    Definitions.ConstructionStages s
  ) =>
    s.Stage(_ => { })
      .Stage(t => t.Tool("test:chisel-*").Require("test:rod", 1));

  // Fails when a click on a tool stage counts hits instead of paying at once.
  [Fact]
  public void A_click_with_the_tool_pays_the_stage_and_takes_the_materials() {
    var site = new Site();

    Assert.True(site.Start());

    Assert.Equal(1, site.Stage);
    Assert.Equal(1, site.Rods);
  }

  // Fails when the stage is paid with another stack, or with none, in the main hand.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void Without_the_tool_in_the_main_hand_the_stage_refuses(
    bool otherTool
  ) {
    var site = new Site();
    site.Payer.Hold(otherTool ? new ItemStack(site.Tongs) : null);

    Assert.False(site.Start());

    Assert.Equal(0, site.Stage);
    Assert.Equal(2, site.Rods);
  }

  // Fails when a stage without its materials is paid, or wears the tool before the materials are
  // found.
  [Fact]
  public void A_stage_without_its_materials_refuses_and_wears_nothing() {
    var site = new Site();
    site.Payer.Hotbar[1].Itemstack = null;

    Assert.False(site.Start());

    Assert.Equal(0, site.Stage);
    Assert.Equal(100, site.Durability);
  }

  // Fails when a click wears the tool by anything but one.
  [Fact]
  public void Each_click_wears_the_tool_by_one() {
    var site = new Site();

    site.Start();

    Assert.Equal(99, site.Durability);
  }

  // Fails when a client wears the tool, which the server decides.
  [Fact]
  public void A_client_click_wears_nothing() {
    var site = new Site(client: true);

    Assert.True(site.Start());

    Assert.Equal(100, site.Durability);
  }

  // Fails when a creative player holding Ctrl needs the tool, or wears it.
  [Fact]
  public void A_creative_player_holding_ctrl_builds_at_the_click_without_the_tool() {
    var site = new Site();
    site.Payer.GameMode = EnumGameMode.Creative;
    site.Payer.CtrlHeld = true;
    site.Payer.Hold(null);

    Assert.True(site.Start());

    Assert.Equal(1, site.Stage);
    Assert.Equal(2, site.Rods);
  }

  // Fails when a chisel stage is paid with no hammer in the off hand, or with a tool that is no hammer.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_chisel_stage_needs_a_hammer_in_the_off_hand(bool tongsInOffHand) {
    var site = new Site(ChiselStage);
    site.Payer.Hold(new ItemStack(site.Chisel));
    site.Payer.HoldOffHand(tongsInOffHand ? new ItemStack(site.Tongs) : null);

    Assert.False(site.Start());

    Assert.Equal(0, site.Stage);
    Assert.Equal(2, site.Rods);
    Assert.Equal(100, site.ChiselDurability);
  }

  // Fails when a chisel stage with a hammer in the off hand does not pay, or wears the hammer.
  [Fact]
  public void A_chisel_stage_is_paid_with_a_hammer_in_the_off_hand() {
    var site = new Site(ChiselStage);
    site.Payer.Hold(new ItemStack(site.Chisel));
    site.Payer.HoldOffHand(new ItemStack(site.Hammer));

    Assert.True(site.Start());

    Assert.Equal(1, site.Stage);
    Assert.Equal(99, site.ChiselDurability);
    Assert.Equal(
      100,
      site.Hammer.GetRemainingDurability(site.Payer.OffHandSlot.Itemstack)
    );
  }

  // Fails when a stage naming an off-hand tool is paid with another, or no, stack there.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_named_off_hand_tool_is_asked_of_any_main_tool(
    bool hammerInOffHand
  ) {
    var site = new Site(s =>
      s.Stage(_ => { })
        .Stage(t =>
          t.Tool("game:hammer-*", "test:tongs-*").Require("test:rod", 1)
        )
    );
    site.Payer.HoldOffHand(hammerInOffHand ? new ItemStack(site.Hammer) : null);

    Assert.False(site.Start());
    site.Payer.HoldOffHand(new ItemStack(site.Tongs));
    Assert.True(site.Start());

    Assert.Equal(1, site.Stage);
  }

  // Fails when the tool's refusal names the first matching tool instead of the tool's kind.
  [Fact]
  public void A_client_holding_the_wrong_tool_is_told_the_tool_kind() {
    var site = new Site(client: true);
    var clientPlayer = Substitute.For<IClientPlayer>();
    clientPlayer.PlayerUID.Returns("test");
    site.World.AddPlayer("test", clientPlayer);
    site.Payer.Hold(new ItemStack(site.Tongs));

    Assert.False(site.Start());

    site.World.ClientApi.Received(1)
      .TriggerIngameError(Arg.Any<object>(), "missingtool", Arg.Any<string>());
    TestLang
      .Service.Received()
      .Get(
        "exlib:ingameerror-construction-missingtool",
        Arg.Is<object[]>(args =>
          args.Length == 1
          && (string)args[0] == "exlib:construction-toolkind-hammer"
        )
      );
  }

  // Fails when the off-hand refusal is not shown, or names no kind.
  [Fact]
  public void A_client_missing_the_off_hand_tool_is_told_its_kind() {
    var site = new Site(ChiselStage, client: true);
    var clientPlayer = Substitute.For<IClientPlayer>();
    clientPlayer.PlayerUID.Returns("test");
    site.World.AddPlayer("test", clientPlayer);
    site.Payer.Hold(new ItemStack(site.Chisel));

    Assert.False(site.Start());

    site.World.ClientApi.Received(1)
      .TriggerIngameError(
        Arg.Any<object>(),
        "missingoffhand",
        Arg.Any<string>()
      );
    TestLang
      .Service.Received()
      .Get(
        "exlib:ingameerror-construction-missingoffhand",
        Arg.Is<object[]>(args =>
          args.Length == 1
          && (string)args[0] == "exlib:construction-toolkind-hammer"
        )
      );
  }

  // Fails when the click plays the material's place sound, or not the stage's own sound.
  [Fact]
  public void A_stage_sound_plays_once_at_the_click() {
    var site = new Site(s =>
      s.Stage(_ => { })
        .Stage(t =>
          t.Tool("game:hammer-*", null, "sounds/effect/clang")
            .Require("test:rod", 1)
        )
    );

    site.Start();

    site.World.World.Received(1)
      .PlaySoundAt(
        Arg.Is<AssetLocation>(l => l.Path == "sounds/effect/clang"),
        Arg.Any<double>(),
        Arg.Any<double>(),
        Arg.Any<double>(),
        Arg.Any<IPlayer>(),
        Arg.Any<bool>(),
        Arg.Any<float>(),
        Arg.Any<float>()
      );
  }

  // Fails when the help does not offer the stage's tool beside its materials.
  [Fact]
  public void The_interaction_help_names_the_tool() {
    var site = new Site();

    WorldInteraction[] help = site.Behavior.GetConstructionInteractionHelp()!;

    Assert.Equal("exlib:rcc-hold-tool", help[0].ActionLangCode);
    Assert.Equal(
      ["game:hammer-iron"],
      help[0].Itemstacks.Select(s => s.Collectible.Code.ToString())
    );
    Assert.Equal(2, help.Length);
  }

  // Fails when the help leaves out the off-hand tool of a stage that wants one.
  [Fact]
  public void The_interaction_help_names_the_off_hand_tool_of_a_chisel_stage() {
    var site = new Site(ChiselStage);

    WorldInteraction[] help = site.Behavior.GetConstructionInteractionHelp()!;

    Assert.Equal("exlib:rcc-offhand-tool", help[1].ActionLangCode);
    Assert.Equal(
      ["game:hammer-iron"],
      help[1].Itemstacks.Select(s => s.Collectible.Code.ToString())
    );
  }

  // Fails when the builder writes the tool under other keys.
  [Fact]
  public void The_builder_writes_the_tool_stage() {
    JObject built = new Definitions.ConstructionStages()
      .Stage(s => s.Tool("game:chisel-*", "game:hammer-*", "sounds/x"))
      .Build();

    JToken stage = built["stages"]![0]!;
    Assert.Equal("game:chisel-*", (string?)stage["tool"]);
    Assert.Equal("game:hammer-*", (string?)stage["offHandTool"]);
    Assert.Equal("sounds/x", (string?)stage["sound"]);
  }

  // Fails when a second Tool call replaces the first or adds a step.
  [Fact]
  public void A_second_Tool_call_on_a_stage_throws() {
    var stage = new Definitions.ConstructionStage().Tool("game:hammer-*");

    Assert.Throws<InvalidOperationException>(() => stage.Tool("test:tongs-*"));
  }

  // Fails when the error of a second Tool call on a stage of a construction leaves out the stage's
  // index.
  [Fact]
  public void A_second_Tool_call_names_the_stage_it_follows_on() {
    var e = Assert.Throws<InvalidOperationException>(() =>
      new Definitions.ConstructionStages()
        .Stage(_ => { })
        .Stage(s => s.Tool("game:hammer-*").Tool("test:tongs-*"))
    );

    Assert.StartsWith("Stage 1 names one tool", e.Message);
  }

  // Fails when a stage that sets `steps` loads without a word.
  [Fact]
  public void A_stage_in_JSON_with_steps_logs_an_error() {
    var site = new Site(
      properties: JObject.Parse(
        """{ "stages": [ {}, { "steps": [ { "tool": "game:hammer-*" } ] } ] }"""
      ),
      expectedError: "steps"
    );

    Assert.Contains(site.World.Log.Errors, m => m.Contains("'steps'"));
  }

  // Fails when `hits` is read as a count or ignored without a word.
  [Fact]
  public void A_stage_in_JSON_with_hits_logs_an_error() {
    var site = new Site(
      properties: JObject.Parse(
        """{ "stages": [ {}, { "tool": "game:hammer-*", "hits": 3 } ] }"""
      ),
      expectedError: "hits"
    );

    Assert.Contains(site.World.Log.Errors, m => m.Contains("'hits'"));
  }

  // Fails when a tool pattern that matches no item loads without a word.
  [Fact]
  public void A_tool_matching_no_item_logs_an_error_at_load() {
    var site = new Site(
      properties: JObject.Parse(
        """{ "stages": [ {}, { "tool": "test:nothing-*" } ] }"""
      ),
      expectedError: "tool 'test:nothing-*' matches no item"
    );

    Assert.Contains(
      site.World.Log.Errors,
      m => m.Contains("stage 1 tool 'test:nothing-*' matches no item")
    );
  }

  // Fails when an off-hand pattern that matches no item loads without a word.
  [Fact]
  public void An_off_hand_tool_matching_no_item_logs_an_error_at_load() {
    var site = new Site(
      properties: JObject.Parse(
        """{ "stages": [ {}, { "tool": "game:hammer-*", "offHandTool": "test:nothing-*" } ] }"""
      ),
      expectedError: "offHandTool 'test:nothing-*' matches no item"
    );

    Assert.Contains(
      site.World.Log.Errors,
      m => m.Contains("stage 1 offHandTool 'test:nothing-*' matches no item")
    );
  }

  // Fails when an off-hand tool on a stage with no tool loads without a word.
  [Fact]
  public void An_off_hand_tool_on_a_stage_with_no_tool_logs_an_error_at_load() {
    var site = new Site(
      properties: JObject.Parse(
        """{ "stages": [ {}, { "offHandTool": "game:hammer-*" } ] }"""
      ),
      expectedError: "with no tool"
    );

    Assert.Contains(
      site.World.Log.Errors,
      m => m.Contains("stage 1 sets offHandTool 'game:hammer-*' with no tool")
    );
  }

  // Fails when an empty tool or off-hand tool loads.
  [Theory]
  [InlineData("""{ "tool": "" }""")]
  [InlineData("""{ "tool": "game:hammer-*", "offHandTool": "" }""")]
  public void An_empty_tool_is_refused_at_load(string stage) {
    Assert.Throws<InvalidOperationException>(() =>
      new Site(
        properties: JObject.Parse($$"""{ "stages": [ {}, {{stage}} ] }""")
      )
    );
  }
}
