using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;

namespace ExpandedLib.Testing;

/// <summary>A block whose entity, or one of its behaviours, writes block info declares the lines it
/// may print as <see cref="InfoLines"/>.</summary>
public static class DeclaredLineLaw {
  internal const string Name = "declaredlines";

  /// <summary>Places the first variant of each blocktype of <paramref name="domain"/> that names an
  /// entity class at a fresh cell of <paramref name="world"/> as <see cref="InfoLaw.Run"/> does, and
  /// looks at its entity and behaviours, those of construction not counted.</summary>
  /// <remarks>A finding is a blocktype whose entity or one of whose behaviours overrides
  /// <c>GetBlockInfo</c> while the blocktype has no <c>infoLines</c> attribute. A structure filler cell
  /// answers for its principal and is not judged. A placement that fails is left to
  /// <see cref="InfoLaw"/>.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged.</param>
  /// <param name="domain">The domain whose blocks are placed.</param>
  /// <returns>The law's blocktypes, entities placed and findings, one per blocktype, as
  /// <c>{block code} writes block info and declares no infoLines</c>.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain) {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    ) {
      Block[] entities = [.. type.Where(b => b.EntityClass != null)];
      if (entities.Length == 0)
        continue;
      blocks++;
      cases++;
      Block block = entities[0];
      var step = new BlockLaws.EntityCase(world, block, sites.Next(), findings);
      if (!step.Place(judged: false) || step.Entity is not { } entity)
        continue;
      if (
        entity is BlockEntityStructureFiller
        || InfoLines.Of(block) != null
        || !WritesInfo(entity)
      )
        continue;
      findings.Add($"{block.Code} writes block info and declares no infoLines");
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static bool WritesInfo(BlockEntity entity) =>
    Overrides(entity.GetType(), typeof(BlockEntity))
    || entity.Behaviors.Any(b =>
      b is not ExRightClickConstructable
      && Overrides(b.GetType(), typeof(BlockEntityBehavior))
    );

  private static bool Overrides(System.Type type, System.Type root) =>
    type.GetMethod(
      nameof(BlockEntity.GetBlockInfo),
      [typeof(IPlayer), typeof(System.Text.StringBuilder)]
    )?.DeclaringType != root;
}
