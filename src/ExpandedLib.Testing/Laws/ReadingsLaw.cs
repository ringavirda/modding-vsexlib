#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using NSubstitute;

namespace ExpandedLib.Testing;

/// <summary>A built machine shows the principal's readings wherever the player aims: on every
/// selection box of every cell, body or control, the block info holds each line its block entity
/// writes.</summary>
public static class ReadingsLaw
{
  internal const string Name = "readings";

  private const int Listed = 6;

  /// <summary>Stands each blocktype of <paramref name="domain"/> that has a block entity and a
  /// footprint or controls up with every construction stage built, reads the principal's
  /// <see cref="BlockEntity.GetBlockInfo"/> as the readings, and reads the block info of each
  /// selection box of each cell with that box as the player's selection.</summary>
  /// <remarks>A finding is a box whose info lacks a line of the readings, or whose read throws; a
  /// block whose readings are empty is skipped. One finding per block, naming its first boxes.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged and exlib's structure
  /// filler (<see cref="BlockLaws.Run"/> stands one).</param>
  /// <param name="domain">The domain whose blocks are judged.</param>
  /// <returns>The law's blocktypes, boxes read and findings, each keyed by the variant's
  /// code.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain)
  {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    TestPlayer player = InteractionLaw.User(world);
    BlockSelection? aimed = null;
    player.Player.CurrentBlockSelection.Returns(_ => aimed);
    Block solid = BlockLaws.Solid(world);
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      Block[] judged =
      [
        .. MultiblockLaw.FirstFacing(
          type.Where(b =>
            b.EntityClass != null
            && (
              BlockLaws.Signals(world, b).Footprint.Count > 0
              || BlockLaws.Signals(world, b).Controls
            )
            && !InteractionLaw.Unplaceable(b)
          )
        ),
      ];
      if (judged.Length == 0)
        continue;
      blocks++;
      foreach (Block block in judged)
      {
        BlockLaws.EntityCase? step = BuiltStructure.Stand(
          world,
          block,
          sites.Next(),
          solid
        );
        if (step == null)
          continue;
        try
        {
          string[] readings = Lines(step.Info(player.Player, "built", false));
          if (readings.Length == 0)
            continue;
          var lacking = new List<string>();
          foreach (
            BuiltStructure.BoxAt box in BuiltStructure.Boxes(world, step)
          )
          {
            cases++;
            aimed = BuiltStructure.Aim(box, BlockFacing.UP);
            string info;
            try
            {
              info = world
                .GetBlock(box.Cell)
                .GetPlacedBlockInfo(world.World, box.Cell, player.Player);
            }
            catch (Exception e)
            {
              lacking.Add(
                $"{box.Name(step.At)} (threw {BlockLaws.Describe(e)})"
              );
              continue;
            }
            string[] shown = Lines(info);
            if (readings.Any(r => !shown.Contains(r)))
              lacking.Add(box.Name(step.At));
          }
          aimed = null;
          if (lacking.Count > 0)
            findings.Add(
              $"{block.Code} shows no readings on {lacking.Count} selection box(es): "
                + string.Join("; ", lacking.Take(Listed))
                + (
                  lacking.Count > Listed
                    ? $"; and {lacking.Count - Listed} more"
                    : ""
                )
            );
        }
        finally
        {
          world.Free(step.At, InteractionLaw.SiteReach);
        }
      }
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static string[] Lines(string? text) =>
    [
      .. (text ?? "")
        .Split('\n')
        .Select(l => l.Trim())
        .Where(l => l.Length > 0)
        .Distinct(),
    ];
}
#endif
