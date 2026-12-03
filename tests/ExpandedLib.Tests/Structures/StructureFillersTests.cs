using System.Reflection;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="StructureFillers.CanPlace"/> falls back to "not placeable" when the shared
/// filler block (<see cref="StructureFillers.FillerCode"/>) is not registered.</summary>
public class StructureFillersTests {
  public StructureFillersTests() => ResetLoggedFlag();

  // The once-per-process flag is a static field; each test resets it.
  private static void ResetLoggedFlag() =>
    typeof(StructureFillers)
      .GetField(
        "_missingFillerLogged",
        BindingFlags.NonPublic | BindingFlags.Static
      )!
      .SetValue(null, false);

  [Fact]
  public void A_missing_filler_block_logs_an_error_once_across_two_calls() {
    var world = new TestWorld();
    world.Log.Expect(EnumLogType.Error, "is not registered");

    // FillerCode defaults to exlib:structurefiller, which this TestWorld never registers.
    Assert.False(StructureFillers.CanPlace(world.World, []));
    Assert.False(StructureFillers.CanPlace(world.World, []));

    Assert.Contains(
      StructureFillers.FillerCode.ToString(),
      Assert.Single(world.Log.Errors)
    );
  }

  private static FillerCell Cell(BlockPos pos) => new(pos, false, null);

  // Fails when RefusingCells stops testing existing.Id != 0: air that no block replaces is then returned as refusing.
  [Fact]
  public void A_stone_cell_among_air_is_the_one_refused() {
    var world = new TestWorld();
    world.Register(world.Filler);
    world.Air.Replaceable = 0;
    var air = new BlockPos(1, 1, 1, 0);
    var stone = new BlockPos(2, 1, 1, 0);
    world.Place(
      stone,
      TestBlocks.Configure(new Block(), "game:rock-granite", 5)
    );

    var refusing = StructureFillers.RefusingCells(
      world.World,
      [Cell(air), Cell(stone), Cell(new BlockPos(3, 1, 1, 0))]
    );

    Assert.Equal([stone], refusing);
  }

  // Fails when RefusingCells stops testing IsReplacableBy, so tallgrass is returned as refusing.
  [Fact]
  public void A_replaceable_cell_is_not_refused() {
    var world = new TestWorld();
    world.Register(world.Filler);
    var grass = new BlockPos(2, 1, 1, 0);
    world.Place(
      grass,
      TestBlocks.Configure(
        new Block { Replaceable = 6000 },
        "game:tallgrass",
        92
      )
    );

    Assert.Empty(StructureFillers.RefusingCells(world.World, [Cell(grass)]));
  }
}
