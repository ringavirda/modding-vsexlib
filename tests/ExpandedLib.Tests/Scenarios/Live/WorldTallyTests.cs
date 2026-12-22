using ExpandedLib.Testing.Live;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests.Scenarios.Live;

/// <summary>The counts a saved world's report holds; the column loading and the player table only the
/// live run proves.</summary>
public class WorldTallyTests
{
  private const int Plate = 5;
  private const int Ghost = 6;
  private const int Crock = 7;

  private static IWorldAccessor World()
  {
    var world = Substitute.For<IWorldAccessor>();
    world
      .GetItem(Plate)
      .Returns(new Item(Plate) { Code = new AssetLocation("game:plate") });
    world
      .GetItem(Ghost)
      .Returns(
        new Item(Ghost)
        {
          Code = new AssetLocation("iiex:gone"),
          IsMissing = true,
        }
      );
    world
      .GetBlock(Crock)
      .Returns(
        new Block { BlockId = Crock, Code = new AssetLocation("game:crock") }
      );
    return world;
  }

  private static ItemstackAttribute Items(int id, int size) =>
    new(
      new ItemStack
      {
        Class = EnumItemClass.Item,
        Id = id,
        StackSize = size,
      }
    );

  /// <summary>Fails when a nested tree, a tree array or a stack's own attributes are not walked, or a
  /// stack counts as one.</summary>
  [Fact]
  public void Stacks_are_summed_wherever_the_tree_holds_them()
  {
    var crock = new ItemStack
    {
      Class = EnumItemClass.Block,
      Id = Crock,
      StackSize = 1,
    };
    crock.Attributes["content"] = Items(Plate, 4);
    var slots = new TreeAttribute();
    slots["0"] = Items(Plate, 3);
    slots["1"] = new ItemstackAttribute(null);
    slots["2"] = new ItemstackAttribute(crock);
    var row = new TreeAttribute();
    row["stack"] = Items(Plate, 2);
    var tree = new TreeAttribute();
    tree["inventory"] = slots;
    tree["rows"] = new TreeArrayAttribute([row]);
    var tally = new WorldTally();

    tally.AddStacks(tree, World());

    Assert.Equal(9, tally.Stacks["item game:plate"]);
    Assert.Equal(1, tally.Stacks["block game:crock"]);
    Assert.Empty(tally.Unknown);
  }

  /// <summary>Fails when a missing item or an id the game cannot resolve passes as known.</summary>
  [Fact]
  public void A_missing_or_unresolved_stack_is_unknown()
  {
    var tree = new TreeAttribute();
    tree["a"] = Items(Ghost, 2);
    tree["b"] = Items(99, 1);
    var tally = new WorldTally();

    tally.AddStacks(tree, World());

    Assert.Equal(["item #99", "item iiex:gone"], tally.Unknown);
    Assert.Equal(2, tally.Stacks["item iiex:gone"]);
  }

  /// <summary>Fails when air is counted or a placeholder block passes as known.</summary>
  [Fact]
  public void Air_is_not_counted_and_a_missing_block_is_unknown()
  {
    var tally = new WorldTally();

    tally.AddBlock(
      new Block { BlockId = 0, Code = new AssetLocation("game:air") },
      10
    );
    tally.AddBlock(
      new Block
      {
        BlockId = 3,
        Code = new AssetLocation("iiex:gone"),
        IsMissing = true,
      },
      2
    );
    tally.AddBlock(
      new Block { BlockId = 4, Code = new AssetLocation("game:rock") },
      7
    );

    Assert.Equal(["game:rock", "iiex:gone"], tally.Blocks.Keys);
    Assert.Equal(["block iiex:gone"], tally.Unknown);
  }

  /// <summary>Fails when a report key is renamed; `exmod worlds` reads these.</summary>
  [Fact]
  public void The_report_names_its_columns_and_tables()
  {
    var tally = new WorldTally { Columns = 2, Skipped = 1 };
    tally.AddBlockEntity(new Block { Code = new AssetLocation("game:chest") });
    tally.AddBlockEntity(new Block { Code = new AssetLocation("game:chest") });

    JObject json = JObject.Parse(tally.ToJson());

    Assert.Equal(2, (int)json["columns"]!);
    Assert.Equal(1, (int)json["skipped"]!);
    Assert.Equal(2, (int)json["blockEntities"]!["game:chest"]!);
    Assert.NotNull(json["blocks"]);
    Assert.NotNull(json["stacks"]);
    Assert.NotNull(json["unknown"]);
  }
}
