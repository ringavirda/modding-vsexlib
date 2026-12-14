#if GAME_GE_1_22
using System.Collections.Generic;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A sneak click on a filler cell reaches the principal before the held item, and a Ctrl click with an
/// art-pigment item held draws no decor on a cell.</summary>
public class FillerShiftTests
{
  private static readonly BlockPos PrincipalPos = new(10, 5, 10);
  private static readonly BlockPos CellPos = new(11, 5, 10);

  private sealed class Principal : Block
  {
    public bool Takes;
    public readonly List<string> Calls = [];

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      Calls.Add("start");
      return Takes;
    }

    public override bool OnBlockInteractStep(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    )
    {
      Calls.Add("step");
      return true;
    }

    public override void OnBlockInteractStop(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => Calls.Add("stop");
  }

  private sealed class UsedItem : Item
  {
    public int Uses;

    public override void OnHeldInteractStart(
      ItemSlot slot,
      EntityAgent byEntity,
      BlockSelection blockSel,
      EntitySelection entitySel,
      bool firstEvent,
      ref EnumHandHandling handling
    )
    {
      Uses++;
      handling = EnumHandHandling.PreventDefault;
    }
  }

  private sealed class Scene : System.IDisposable
  {
    public readonly TestWorld World = new();
    public readonly TestPlayer Player;
    public readonly Principal Station = new() { Takes = true };
    public readonly UsedItem Item = new()
    {
      Code = new AssetLocation("test:pile"),
      ItemId = 9001,
    };

    public Scene(bool takes = true, bool art = false)
    {
      Station.Takes = takes;
      TestBlocks.Configure(Station, "test:station", 7000);
      World.Place(PrincipalPos, Station);
      World.PlaceFiller(CellPos, null, PrincipalPos);
      Player = World.Player();
      Player.GameMode = EnumGameMode.Survival;
      if (art)
        Item.CollectibleBehaviors = [new CollectibleBehaviorArtPigment(Item)];
    }

    public bool Click(
      bool sneak = false,
      bool ctrl = false,
      float seconds = 0f
    ) => Click(new ItemStack(Item, 4), sneak, ctrl, seconds);

    public bool Click(ItemStack held, bool sneak, bool ctrl, float seconds)
    {
      Player.Hold(held);
      return Player.Click(
        new BlockSelection { Position = CellPos.Copy(), Face = BlockFacing.UP },
        sneak,
        ctrl,
        false,
        seconds,
        null
      );
    }

    public void Dispose() => World.Dispose();
  }

  // Fails when the filler does not set PlacedPriorityInteract: the held item then runs before the principal.
  [Fact]
  public void A_sneak_click_reaches_the_principal_before_the_held_item()
  {
    using var scene = new Scene();

    Assert.True(scene.Click(sneak: true));

    Assert.Equal(["start", "stop"], scene.Station.Calls);
    Assert.Equal(0, scene.Item.Uses);
  }

  // Fails when the filler answers true to a sneak click the principal declined: the held item never runs.
  [Fact]
  public void A_sneak_click_the_principal_declines_goes_to_the_held_item()
  {
    using var scene = new Scene(takes: false);

    Assert.True(scene.Click(sneak: true));

    Assert.Equal(["start"], scene.Station.Calls);
    Assert.Equal(1, scene.Item.Uses);
  }

  // Fails when a sneak click holding a block is swallowed by the cell: the engine then never places it.
  [Fact]
  public void A_sneak_click_with_a_block_is_left_to_the_engine()
  {
    using var scene = new Scene(takes: false);
    Block brick = TestBlocks.Configure(new Block(), "test:brick", 7100);
    scene.World.Register(brick);

    bool taken = scene.Click(new ItemStack(brick, 4), true, false, 0f);

    Assert.False(taken);
  }

  // Fails when the filler lets Ctrl with an art-pigment item held fall to the item, which draws decor on the face.
  [Fact]
  public void A_ctrl_click_with_an_art_pigment_item_is_swallowed()
  {
    using var scene = new Scene(takes: false, art: true);

    Assert.True(scene.Click(ctrl: true));

    Assert.Equal(0, scene.Item.Uses);
  }

  // Fails when the swallow ignores Ctrl: a plain click then draws nothing and reaches no item.
  [Fact]
  public void A_click_without_ctrl_still_reaches_the_item()
  {
    using var scene = new Scene(takes: false, art: true);

    Assert.True(scene.Click());

    Assert.Equal(1, scene.Item.Uses);
  }

  // Fails when a swallowed click's hold is forwarded: the principal then gets a step and a stop it never started.
  [Fact]
  public void A_swallowed_hold_never_reaches_the_principal()
  {
    using var scene = new Scene(takes: false, art: true);

    scene.Click(ctrl: true, seconds: 1f);

    Assert.Equal(["start"], scene.Station.Calls);
  }

  // Fails when the swallow is checked before the principal: a bed would then never take Ctrl+Shift charcoal.
  [Fact]
  public void A_principal_that_takes_the_ctrl_click_keeps_it()
  {
    using var scene = new Scene(takes: true, art: true);

    Assert.True(scene.Click(sneak: true, ctrl: true));

    Assert.Equal(["start", "stop"], scene.Station.Calls);
    Assert.Equal(0, scene.Item.Uses);
  }
}
#endif
