using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A placed cell's title, as <see cref="Block.GetPlacedBlockName"/> gives it, starts with
/// the name of the cell's own block, and a structure filler's title is its principal's.</summary>
public static class NameLaw {
  internal const string Name = "name";

  /// <summary>Places every variant of each block of <paramref name="domain"/> at a fresh cell of
  /// <paramref name="world"/> as <see cref="BlockLaws.EntityCase.Place"/> does and reads the title
  /// of the cell and of each filler raised for it.</summary>
  /// <remarks>A finding is a title that does not start with
  /// <see cref="CollectibleObject.GetHeldItemName"/> of a stack of the block (a structure filler
  /// block is judged only as a filler), a filler whose title differs from its principal's, and a
  /// title read that throws. A placement that throws is left to <see cref="MegablockLaw"/> and
  /// <see cref="InfoLaw"/>, and the state is skipped.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged
  /// (<see cref="BlockLaws.Run"/> stands one).</param>
  /// <param name="domain">The domain whose blocks are placed.</param>
  /// <returns>The law's blocktypes, variants placed and findings, each keyed by the variant's
  /// code.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain) {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    ) {
      blocks++;
      foreach (Block block in type) {
        if (block is BlockStructureFiller)
          continue;
        cases++;
        BlockPos at = sites.Next();
        var step = new BlockLaws.EntityCase(world, block, at, null);
        if (!step.Place(judged: false))
          continue;
        string? title = Title(world, block, at, findings, "its cell");
        if (title == null)
          continue;
        string held = block.GetHeldItemName(new ItemStack(block));
        if (!title.StartsWith(held, System.StringComparison.Ordinal))
          findings.Add(
            $"{block.Code} placed is titled \"{title}\", not starting with \"{held}\""
          );
        foreach (BlockPos filler in BlockLaws.FillersOf(world, at)) {
          Block fillerBlock = world.Accessor.GetBlock(filler);
          string? fillerTitle = Title(
            world,
            fillerBlock,
            filler,
            findings,
            $"its filler at {filler}"
          );
          if (fillerTitle != null && fillerTitle != title)
            findings.Add(
              $"{block.Code} placed has its filler at {filler} titled \"{fillerTitle}\", not \"{title}\""
            );
        }
      }
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static string? Title(
    TestWorld world,
    Block block,
    BlockPos at,
    List<string> findings,
    string of
  ) {
    try {
      return block.GetPlacedBlockName(world.World, at);
    } catch (System.Exception e) {
      findings.Add(
        $"{block.Code} placed threw {BlockLaws.Describe(e)} naming {of}"
      );
      return null;
    }
  }
}
