using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The name law against small blocks whose placed title names another block, and
/// megablocks whose fillers name something other than their principal.</summary>
public class NameLawTests {
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static void Prepare(TestWorld world) {
    world.RegisterClass("test-picksother", typeof(PicksOther));
    world.RegisterClass("test-titled", typeof(Titled));
  }

  private static BlockLaws.Law Run(params ExBlockDef[] defs) =>
    NameLaw.Run(BlockLaws.Stand(defs, Exlib, Prepare), "test");

  // Fails when the law finds nothing: the pick-stack row.
  [Fact]
  [PlantedDefect(typeof(NameLaw), nameof(NameLaw.Run))]
  public void A_block_titled_by_its_pick_stack_of_another_block_is_named() {
    BlockLaws.Law law = Run(
      ExBlockDef.Create("test", "picksother").Class("test-picksother"),
      ExBlockDef.Create("test", "plain")
    );

    Assert.Equal(2, law.Blocks);
    string finding = Assert.Single(law.Findings);
    Assert.StartsWith("test:picksother placed is titled", finding);
  }

  // Fails when the filler's override is back to base: it titles itself by the principal's pick stack.
  [Fact]
  [PlantedDefect(typeof(NameLaw), nameof(NameLaw.Run))]
  public void A_filler_titled_other_than_its_principal_is_named() {
    BlockLaws.Law law = Run(
      ExBlockDef
        .Create("test", "titled")
        .Class("test-titled")
        .SideVariant()
        .FillerOffsets([new FillerCellSpec(1, 0, 0)])
    );

    Assert.Empty(law.Findings);
  }

  private sealed class PicksOther : Block {
    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) =>
      new(world.GetBlock(new AssetLocation("test:plain")));
  }

  private sealed class Titled : BlockFilledMegastructure {
    public override string GetPlacedBlockName(
      IWorldAccessor world,
      BlockPos pos
    ) => GetHeldItemName(new ItemStack(this)) + " (running)";
  }
}
