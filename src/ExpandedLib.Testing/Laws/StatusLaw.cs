using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using ExpandedLib.Checks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Testing;

/// <summary>A placed block's info, as <see cref="Block.GetPlacedBlockInfo"/> builds it, is status
/// and need only: no world position, no copy of the block's description, at most
/// <see cref="MaxLines"/> status lines.</summary>
public static partial class StatusLaw {
  internal const string Name = "status";

  /// <summary>The most status lines one state of a block prints, the lines of its construction
  /// stages not counted.</summary>
  [CheckHelper("the limit Run holds a state's status lines to")]
  public const int MaxLines = 12;

  [GeneratedRegex(@"(?<![\w.])-?\d+, ?-?\d+, ?-?\d+(?![\w.])")]
  private static partial Regex Position();

  /// <summary>Places every variant of each block of <paramref name="domain"/> at a fresh cell of
  /// <paramref name="world"/> as <see cref="InfoLaw.Run"/> does and reads the text
  /// <see cref="Block.GetPlacedBlockInfo"/> gives a test player. A block that names an entity class
  /// is read three times: fresh, after 5 s of block entity time, and after
  /// <see cref="TestWorld.Reload"/>; a block without one is read fresh.</summary>
  /// <remarks>A finding is a line that prints a coordinate triple (three signed integers joined by
  /// commas), a text that contains the block's description (the <c>blockdesc-</c> lang text, when
  /// it exists), or a state with more than <see cref="MaxLines"/> non-empty lines once the lines
  /// <see cref="ExRightClickConstructable"/> prints for its stages are removed. A placement, tick,
  /// reload or read that throws or logs is left to <see cref="InfoLaw"/>, and the state is skipped.
  /// The description is judged on every block, entity or not.</remarks>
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
    IPlayer player = world.Player("reader").Player;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    ) {
      blocks++;
      foreach (Block block in type) {
        cases++;
        var step = new BlockLaws.EntityCase(
          world,
          block,
          sites.Next(),
          findings
        );
        if (!step.Place(judged: false))
          continue;
        if (block.EntityClass != null && step.Entity == null)
          continue;
        if (step.Placed(player, "fresh") is not { } fresh)
          continue;
        Judge(world, block, step, "fresh", fresh, findings, describes: true);
        if (block.EntityClass == null)
          continue;
        if (!step.Tick(judged: false))
          continue;
        if (step.Placed(player, "ticked") is { } ticked)
          Judge(world, block, step, "ticked", ticked, findings, false);
        if (!step.Reload(judged: false) || step.Entity == null)
          continue;
        if (step.Placed(player, "reloaded") is { } reloaded)
          Judge(world, block, step, "reloaded", reloaded, findings, false);
      }
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static void Judge(
    TestWorld world,
    Block block,
    BlockLaws.EntityCase step,
    string when,
    string text,
    List<string> findings,
    bool describes
  ) {
    List<string> lines = Lines(text);
    foreach (string line in lines.Where(l => Position().IsMatch(l)))
      findings.Add($"{block.Code} {when} prints a position: {line.Trim()}");
    if (describes && Description(block) is { } description)
      if (text.Contains(description, StringComparison.Ordinal))
        findings.Add($"{block.Code} {when} prints its description");
    foreach (string line in ConstructionLines(world, step))
      lines.Remove(line);
    if (lines.Count > MaxLines)
      findings.Add(
        $"{block.Code} {when} prints {lines.Count} status lines, over {MaxLines}"
      );
  }

  private static string? Description(Block block) {
    string key =
      $"{block.Code.Domain}:{block.ItemClass.ToString().ToLowerInvariant()}desc-{block.Code.Path}";
    string text = Lang.GetMatching(key);
    return text.Length == 0 || text == key ? null : text;
  }

  private static List<string> ConstructionLines(
    TestWorld world,
    BlockLaws.EntityCase step
  ) {
    var text = new System.Text.StringBuilder();
    step.Entity?.GetBehavior<ExRightClickConstructable>()
      ?.Construction.AppendStageInfo(world.World, text);
    return Lines(text.ToString());
  }

  private static List<string> Lines(string text) =>
    [
      .. text.Split('\n')
        .Select(l => l.TrimEnd('\r'))
        .Where(l => l.Trim().Length > 0),
    ];
}
