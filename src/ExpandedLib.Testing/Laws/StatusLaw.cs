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
/// <see cref="MaxLines"/> status lines of at most <see cref="MaxWidth"/> visible characters, no
/// statement of what the block takes and no instruction.</summary>
public static partial class StatusLaw {
  internal const string Name = "status";

  /// <summary>The most status lines one state of a block prints, the lines of its construction
  /// stages not counted.</summary>
  [CheckHelper("the limit Run holds a state's status lines to")]
  public const int MaxLines = 6;

  /// <summary>The most visible characters (VTML tags removed) one line of a state may hold, the
  /// lines of its construction stages included.</summary>
  [CheckHelper("the width Run holds a state's lines to")]
  public const int MaxWidth = 60;

  // Lang keys whose line states what the player set or a reading, not what the block takes.
  private static readonly string[] TakesKeys =
  [
    "iiex:bench-takes",
    "iiex:bench-takes-count",
    "iiex:bench-takes-nothing",
    "iiex:rollingmill-takes",
    "iiex:rollingmill-takes-none",
    "exlib:mp-takeoff-info-taken",
  ];

  private static readonly HashSet<string> InstructionWords =
  [
    "add",
    "click",
    "fit",
    "hold",
    "lay",
    "light",
    "place",
    "pour",
    "press",
    "put",
    "reheat",
    "remove",
    "right-click",
    "take",
    "use",
  ];

  [GeneratedRegex("<[^>]*>")]
  private static partial Regex Tag();

  [GeneratedRegex(@"\b(takes|accepts)\b", RegexOptions.IgnoreCase)]
  private static partial Regex Takes();

  [GeneratedRegex(
    @"(?<!\w)(click|clicks|right-click|left-click|sneak|shift|ctrl|let go|hold)(?!\w)",
    RegexOptions.IgnoreCase
  )]
  private static partial Regex KeyWord();

  [GeneratedRegex(@"^[\w-]+")]
  private static partial Regex FirstWord();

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
  /// <see cref="ExRightClickConstructable"/> prints for its stages are removed, a line over
  /// <see cref="MaxWidth"/> visible characters (the construction lines included), a line that is
  /// not a construction line and holds "takes" or "accepts" unless it renders from one of the
  /// lang keys that state what the player set, and a line that is not a construction line and
  /// opens, or opens after " - " or ": ", with an instruction verb or holds a key word (click,
  /// sneak, shift, ctrl, let go, hold outside "(hold)"). A placement, tick,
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
    List<string> construction = ConstructionLines(world, step);
    foreach (string line in lines)
      if (Visible(line).Length > MaxWidth)
        findings.Add(
          $"{block.Code} {when} prints a line over {MaxWidth} characters: {line.Trim()}"
        );
    foreach (string line in construction)
      lines.Remove(line);
    if (lines.Count > MaxLines)
      findings.Add(
        $"{block.Code} {when} prints {lines.Count} status lines, over {MaxLines}"
      );
    string[] allowed = TakesKeys
      .Select(AllowedPattern)
      .OfType<string>()
      .ToArray();
    foreach (string line in lines) {
      string seen = Visible(line);
      if (Takes().IsMatch(seen) && !allowed.Any(p => Regex.IsMatch(seen, p)))
        findings.Add(
          $"{block.Code} {when} prints what it takes: {line.Trim()}"
        );
      if (IsInstruction(seen))
        findings.Add(
          $"{block.Code} {when} prints an instruction: {line.Trim()}"
        );
    }
  }

  private static string Visible(string line) => Tag().Replace(line, "").Trim();

  private static string? AllowedPattern(string key) {
    string template = Lang.GetUnformatted(key);
    if (template.Length == 0 || template == key)
      return null;
    string[] parts = Regex.Split(template, @"\{\d+[^}]*\}");
    return "^" + string.Join(".*", parts.Select(Regex.Escape)) + "$";
  }

  private static bool IsInstruction(string visible) {
    string text = visible.TrimStart();
    while (text.StartsWith("- ") || text.StartsWith("> "))
      text = text[2..].TrimStart();
    text = text.Replace("(hold)", "", StringComparison.OrdinalIgnoreCase);
    if (KeyWord().IsMatch(text))
      return true;
    foreach (
      string segment in text.Split([" - ", ": "], StringSplitOptions.None)
    ) {
      Match first = FirstWord().Match(segment.TrimStart().ToLowerInvariant());
      if (first.Success && InstructionWords.Contains(first.Value))
        return true;
    }
    return false;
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
