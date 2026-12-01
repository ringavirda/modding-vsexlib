#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Structures;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The stand-ins <see cref="BlockLaws.Stand"/> registers for the ingredients of a
/// construction.</summary>
public class StandInIngredientsTests
{
  // Fails when StandInIngredients registers an any-of code without a wildcard as an item of its own.
  [Fact]
  public void An_any_of_ingredient_is_not_registered_as_an_item()
  {
    ExBlockDef def = ExBlockDef
      .Create("test", "anyofstand")
      .Construction(c =>
        c.Stage(s => s.Require("game:stick", 1))
          .Stage(s => s.RequireAnyOf(["game:flint", "game:stick"], 1))
      );

    using TestWorld world = BlockLaws.Stand(
      [def],
      [typeof(BlockStructureFiller).Assembly],
      null,
      []
    );

    Assert.DoesNotContain(
      world.World.Items,
      i => i?.Code?.ToString().StartsWith('@') == true
    );
  }
}
#endif
