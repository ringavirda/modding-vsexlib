using System.Linq;
using ExpandedLib.Machines;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The tool seat a machine's logic and drawing share: a stack that does not fit counts as no tooling for
/// both, and is still there to take out.</summary>
public class ToolMountTests {
  private const int Seat = 1;

  private static ItemStack Stack(string code) =>
    new(new Item { Code = new AssetLocation(code) }, 1);

  private static readonly ToolMount Mount = new(
    Seat,
    stack => stack.Collectible.Code.Path.StartsWith("die-")
  );

  private static IInventory Holding(ItemStack? stack) {
    var inventory = Substitute.For<IInventory>();
    inventory.Count.Returns(3);
    inventory[Arg.Any<int>()].Returns(_ => new DummySlot());
    inventory[Seat].Returns(new DummySlot(stack));
    return inventory;
  }

  // Fails when a fitting stack is not answered as fitted.
  [Fact]
  public void A_fitting_stack_is_fitted_and_drawn() {
    IInventory inventory = Holding(Stack("test:die-bolt"));

    Assert.True(Mount.IsFitted(inventory));
    Assert.Equal("die-bolt", Mount.Fitted(inventory)!.Collectible.Code.Path);
    Assert.Equal(
      ["DieBolt/*"],
      Mount.Drawn(inventory, _ => new[] { "DieBolt/*" })
    );
    Assert.Empty(Mount.HiddenUnlessFitted(inventory, ["Die"]));
  }

  // Fails when a stack that does not fit is drawn as fitted: the class of fault where the drawing shows a cutter or
  // die the machine does not work with.
  [Fact]
  public void A_misfit_is_neither_fitted_nor_drawn_but_can_be_taken() {
    IInventory inventory = Holding(Stack("test:plank"));

    Assert.False(Mount.IsFitted(inventory));
    Assert.Null(Mount.Fitted(inventory));
    Assert.Empty(Mount.Drawn(inventory, _ => new[] { "Die/*" }));
    Assert.Equal(
      ["Die"],
      Mount.HiddenUnlessFitted(inventory, ["Die"]).ToArray()
    );
    Assert.True(Mount.Holds(inventory));
    Assert.True(Mount.HoldsMisfit(inventory));
  }

  // Fails when an empty seat answers anything but bare.
  [Fact]
  public void An_empty_seat_is_bare() {
    IInventory inventory = Holding(null);

    Assert.False(Mount.IsFitted(inventory));
    Assert.False(Mount.Holds(inventory));
    Assert.False(Mount.HoldsMisfit(inventory));
  }

  // Fails when a seat past the inventory's end throws instead of answering bare.
  [Fact]
  public void A_seat_past_the_inventory_is_bare() {
    var inventory = Substitute.For<IInventory>();
    inventory.Count.Returns(1);

    Assert.False(Mount.Holds(inventory));
  }
}
