#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Structures;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The stand-ins <see cref="BlockLaws.Stand"/> registers for the ingredients of a
/// construction.</summary>
public class StandInIngredientsTests
{
  // Fails when StandInIngredients registers the any-of code or a wildcard alternative as an item, or skips its whole alternatives.
  [Fact]
  public void An_any_of_ingredient_stands_for_its_whole_alternatives()
  {
    ExBlockDef def = ExBlockDef
      .Create("test", "anyofstand")
      .Construction(c =>
        c.Stage(s => s.Require("game:stick", 1))
          .Stage(s => s.RequireAnyOf(["game:flint", "game:rock-*"], 1))
      );

    using TestWorld world = BlockLaws.Stand(
      [def],
      [typeof(BlockStructureFiller).Assembly],
      null,
      []
    );

    Assert.NotNull(world.GetItem(new AssetLocation("game:flint")));
    Assert.DoesNotContain(
      world.World.Items,
      i =>
        i?.Code?.ToString() is { } c && (c.StartsWith('@') || c.Contains('*'))
    );
  }
}
#endif
