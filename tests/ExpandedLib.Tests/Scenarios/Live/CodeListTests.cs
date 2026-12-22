using System.Collections.Generic;
using ExpandedLib.Testing.Live;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Scenarios.Live;

/// <summary>The names <c>/exmod probe codes</c> writes.</summary>
public class CodeListTests {
  private sealed class OwnEntity : BlockEntity { }

  // Fails when a game code or a placeholder is listed, a block entity is named by the string its
  // blocktype declares rather than the one it is saved under, or items are left out.
  [Fact]
  public void The_list_holds_the_mods_codes_and_saved_class_names() {
    var world = Substitute.For<IWorldAccessor>();
    world
      .Blocks.Returns(
        new List<Block>
        {
          new() { Code = new AssetLocation("game:air") },
          new()
          {
            Code = new AssetLocation("iiex:hearth"),
            EntityClass = "Hearth",
          },
          new()
          {
            Code = new AssetLocation("iiex:gone"),
            IsMissing = true,
          },
          new()
          {
            Code = new AssetLocation("iiex:chest"),
            EntityClass = "GenericTypedContainer",
          },
        }
      );
    world
      .Items.Returns(
        new List<Item>
        {
          new() { Code = new AssetLocation("exlib:wrench") },
          new() { Code = new AssetLocation("game:stick") },
        }
      );
    var classes = Substitute.For<IClassRegistryAPI>();
    classes.GetBlockEntity("Hearth").Returns(typeof(OwnEntity));
    classes.GetBlockEntityClass(typeof(OwnEntity)).Returns("iiex.BlockEntityHearth");
    classes
      .GetBlockEntity("GenericTypedContainer")
      .Returns(typeof(BlockEntity));

    Assert.Equal(
      [
        "block iiex:chest",
        "block iiex:hearth",
        "blockentity iiex.BlockEntityHearth",
        "item exlib:wrench",
      ],
      CodeList.Of(world, classes)
    );
  }
}
