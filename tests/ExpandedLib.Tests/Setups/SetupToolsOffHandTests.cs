#if GAME_GE_1_22
using System;
using ExpandedLib.Blocks;
using ExpandedLib.Scenarios;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>The stack a construction stage's off hand holds when no pack supplies it.</summary>
public sealed class SetupToolsOffHandTests : IDisposable
{
  private readonly TestWorld _world = new();
  private readonly Item _chisel;
  private readonly Item _saw;

  public SetupToolsOffHandTests()
  {
    _chisel = _world.RegisterItem("test:chisel");
    _chisel.Tool = EnumTool.Chisel;
    _saw = _world.RegisterItem("test:saw");
    _world.RegisterItem("test:vise");
  }

  public void Dispose() => _world.Dispose();

  private ItemStack? OffHand(ExConstructionStage stage, Item main) =>
    SetupTools.OffHand(_world.World, stage, new ItemStack(main), null, out _);

  // Fails when a chisel stage with no off-hand tool draws nothing, or something other than a hammer.
  [Fact]
  public void A_chisel_stage_takes_a_hammer_by_default()
  {
    ItemStack? held = OffHand(new ExConstructionStage(), _chisel);

    Assert.Equal("game:hammer-iron", held?.Collectible.Code.ToString());
  }

  // Fails when a stage whose main tool is no chisel and names no off-hand tool is given one.
  [Fact]
  public void A_stage_that_is_no_chisel_stage_takes_nothing()
  {
    Assert.Null(OffHand(new ExConstructionStage(), _saw));
  }

  // Fails when the declared off-hand tool is ignored for the chisel default.
  [Fact]
  public void A_declared_off_hand_tool_wins_over_the_chisel_default()
  {
    ItemStack? held = OffHand(
      new ExConstructionStage { OffHandTool = "test:vise" },
      _chisel
    );

    Assert.Equal("test:vise", held?.Collectible.Code.ToString());
  }

  // Fails when a missing hammer is passed over silently.
  [Fact]
  public void A_chisel_stage_with_no_hammer_loaded_is_refused()
  {
    using var bare = new TestWorld();
    // A world with no item whose Tool is Hammer.
    bare.GetItem(new AssetLocation("game:hammer-iron"))!.Tool = null;
    Item chisel = bare.RegisterItem("test:chisel");
    chisel.Tool = EnumTool.Chisel;

    var e = Assert.Throws<InvalidOperationException>(() =>
      SetupTools.OffHand(
        bare.World,
        new ExConstructionStage(),
        new ItemStack(chisel),
        null,
        out _
      )
    );

    Assert.Equal("no loaded item is a hammer.", e.Message);
  }
}
#endif
