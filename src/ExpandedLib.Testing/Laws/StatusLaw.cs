using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using ExpandedLib.Checks;
using ExpandedLib.Industry.Casting;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A placed block's info, as <see cref="Block.GetPlacedBlockInfo"/> builds it, is status
/// and need only: no world position, no copy of the block's description, at most
/// <see cref="MaxLines"/> status lines of at most <see cref="MaxWidth"/> visible characters, no
/// statement of what the block takes and no instruction, and, for a block that declares
/// <see cref="InfoLines"/>, no line whose key it does not declare.</summary>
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

  // The tree key a sand station persists its sand level under, and the level of fully rammed sand.
  private const string RammedSandKey = "cc_sand";
  private const int RammedSandLevel = (int)SandStationLevel.Full;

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
    "ram",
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

  [GeneratedRegex(@"^[a-z0-9_]+:[a-z0-9_.\-]+$")]
  private static partial Regex KeyShapeLine();

  [GeneratedRegex(@":\s*")]
  private static partial Regex ColonBreak();

  [GeneratedRegex(@"(?<![\w.])-?\d+, ?-?\d+, ?-?\d+(?![\w.])")]
  private static partial Regex Position();

  /// <summary>Places every variant of each block of <paramref name="domain"/> at a fresh cell of
  /// <paramref name="world"/> as <see cref="InfoLaw.Run"/> does and reads its
  /// <see cref="Block.GetPlacedBlockInfo"/> for a test player: fresh, and for a block with an
  /// entity class also after 5 s of entity time, after <see cref="TestWorld.Reload"/> and, for an entity that
  /// persists a sand level, with its sand rammed full.</summary>
  /// <remarks>A finding is a coordinate triple, the block's <c>blockdesc-</c> text, more than
  /// <see cref="MaxLines"/> lines (construction stage lines not counted), a line over
  /// <see cref="MaxWidth"/> visible characters (construction lines counted), or a non-construction
  /// line that states what the block takes or reads as an instruction. A step that throws or logs
  /// is left to <see cref="InfoLaw"/> and the state is skipped.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged.</param>
  /// <param name="domain">The domain whose blocks are placed.</param>
  /// <returns>The law's blocktypes, variants placed and findings.</returns>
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
        Judge(
          world,
          block,
          step.Entity,
          "fresh",
          fresh,
          findings,
          describes: true,
          printed: null
        );
        if (block.EntityClass == null)
          continue;
        if (!step.Tick(judged: false))
          continue;
        if (step.Placed(player, "ticked") is { } ticked)
          Judge(
            world,
            block,
            step.Entity,
            "ticked",
            ticked,
            findings,
            false,
            null
          );
        if (!step.Reload(judged: false) || step.Entity == null)
          continue;
        if (step.Placed(player, "reloaded") is { } reloaded)
          Judge(
            world,
            block,
            step.Entity,
            "reloaded",
            reloaded,
            findings,
            false,
            null
          );
        if (
          !step.SetPersistedInt(RammedSandKey, RammedSandLevel, judged: false)
        )
          continue;
        if (step.Placed(player, "rammed") is { } rammed)
          Judge(
            world,
            block,
            step.Entity,
            "rammed",
            rammed,
            findings,
            false,
            null
          );
      }
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  /// <summary>Reads <see cref="Block.GetPlacedBlockInfo"/> of each block entity now in
  /// <paramref name="world"/> for <paramref name="player"/>, the state a setup has brought it to,
  /// and judges it as <see cref="Run"/> does.</summary>
  /// <exception cref="Exception">A block's info read throws.</exception>
  /// <param name="world">A world holding a setup's placed blocks.</param>
  /// <param name="player">The player the info is read for.</param>
  /// <param name="printed">When set, receives the lang keys each block code printed, by block code
  /// in ordinal order; a line whose key cannot be told is left out.</param>
  /// <returns>The findings, one per line, each naming the block's code, a structure filler's
  /// followed by <c>of</c> and the code of its principal, then <c>in setup</c>; empty when every
  /// state holds.</returns>
  public static IReadOnlyList<string> Read(
    TestWorld world,
    IPlayer player,
    IDictionary<string, SortedSet<string>>? printed = null
  ) => Read(world, player, printed, null);

  /// <summary>What each cell printed when it was last judged: the code of the block that wrote the text and the
  /// text, by the cell the text is read at and the code of the block looked at.</summary>
  internal sealed class Judged
    : Dictionary<(BlockPos Read, string Code), (string Writer, string Text)>;

  /// <summary>As <see cref="Read(TestWorld, IPlayer, IDictionary{string, SortedSet{string}}?)"/>, leaving out what
  /// <paramref name="judged"/> says was judged before.</summary>
  /// <remarks>Every block entity's text is read, a filler's once with its principal's: the filler answers with
  /// that text alone.</remarks>
  /// <param name="world">A world holding a setup's placed blocks.</param>
  /// <param name="player">The player the info is read for.</param>
  /// <param name="printed">As in the public read; the keys of a state left out were added when it was judged.</param>
  /// <param name="judged">The states judged before, to which this adds; the same instance goes with the same
  /// <paramref name="printed"/> and one loaded language. Null judges every state.</param>
  internal static IReadOnlyList<string> Read(
    TestWorld world,
    IPlayer player,
    IDictionary<string, SortedSet<string>>? printed,
    Judged? judged
  ) {
    var findings = new List<string>();
    var texts = new Dictionary<BlockPos, string?>();
    var seen = new HashSet<(BlockPos, string)>();
    foreach ((BlockPos at, BlockEntity entity) in world.BlockEntities.ToArray()) {
      Block block = world.World.BlockAccessor.GetBlock(at);
      BlockPos read = TextCell(world, block, at);
      string code = block.Code.ToString();
      if (judged != null && !seen.Add((read, code)))
        continue;
      if (!texts.TryGetValue(read, out string? text))
        texts[read] = text = block.GetPlacedBlockInfo(world.World, at, player);
      if (text == null)
        continue;
      if (judged != null) {
        var state = (
          world.World.BlockAccessor.GetBlock(read).Code.ToString(),
          text
        );
        if (judged.TryGetValue((read, code), out var last) && last == state)
          continue;
        judged[(read.Copy(), code)] = state;
      }
      Judge(world, block, entity, "in setup", text, findings, false, printed);
    }
    return findings;
  }

  /// <summary>The cell whose block writes the text <paramref name="block"/> prints: its principal's for a filler
  /// that hands the read on, else <paramref name="at"/>.</summary>
  private static BlockPos TextCell(TestWorld world, Block block, BlockPos at) =>
    block.GetType() == typeof(BlockStructureFiller)
    && ((BlockStructureFiller)block).TryGetPrincipal(
      world.World,
      at,
      out BlockPos principal,
      out _
    )
      ? principal
      : at;

  private static void Judge(
    TestWorld world,
    Block block,
    BlockEntity? entity,
    string when,
    string text,
    List<string> findings,
    bool describes,
    IDictionary<string, SortedSet<string>>? printed
  ) {
    List<string> lines = Lines(text);
    string code = block.Code.ToString();
    BlockEntity? writer = entity;
    if (entity is BlockEntityStructureFiller { Principal: { } principal }) {
      code += $" of {world.World.BlockAccessor.GetBlock(principal).Code}";
      writer = world.World.BlockAccessor.GetBlockEntity(principal);
    }
    foreach (string line in lines.Where(l => Position().IsMatch(l)))
      findings.Add($"{code} {when} prints a position: {line.Trim()}");
    if (describes && Description(block) is { } description)
      if (text.Contains(description, StringComparison.Ordinal))
        findings.Add($"{code} {when} prints its description");
    List<string> construction = ConstructionLines(world, writer);
    foreach (string line in lines)
      if (Visible(line).Length > MaxWidth)
        findings.Add(
          $"{code} {when} prints a line over {MaxWidth} characters: {line.Trim()}"
        );
    foreach (string line in construction)
      lines.Remove(line);
    if (lines.Count > MaxLines)
      findings.Add(
        $"{code} {when} prints {lines.Count} status lines, over {MaxLines}: {string.Join(" | ", lines.Select(l => Visible(l)))}"
      );
    string[] allowed = TakesKeys
      .Select(AllowedPattern)
      .OfType<string>()
      .ToArray();
    IReadOnlyList<string>? declared =
      entity != null ? InfoLines.Of(entity) : InfoLines.Of(block);
    foreach (string line in lines) {
      string seen = Visible(line);
      string[] keys = InfoKeys.Of(seen);
      if (declared != null && keys.Length > 0 && !keys.Any(declared.Contains))
        findings.Add(
          $"{code} {when} prints a line outside its infoLines: {keys[0]}"
        );
      if (printed != null && keys.Length > 0) {
        if (
          !printed.TryGetValue(
            block.Code.ToString(),
            out SortedSet<string>? set
          )
        )
          printed[block.Code.ToString()] = set = new(StringComparer.Ordinal);
        set.Add(
          declared == null
            ? keys[0]
            : keys.FirstOrDefault(declared.Contains) ?? keys[0]
        );
      }
      if (
        Takes().IsMatch(seen)
        && !TakesKeys.Contains(seen)
        && !allowed.Any(p => Regex.IsMatch(seen, p))
      )
        findings.Add($"{code} {when} prints what it takes: {line.Trim()}");
      if (IsInstruction(seen))
        findings.Add($"{code} {when} prints an instruction: {line.Trim()}");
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
    foreach (string segment in Segments(text)) {
      Match first = FirstWord().Match(segment.TrimStart().ToLowerInvariant());
      if (first.Success && InstructionWords.Contains(first.Value))
        return true;
    }
    return false;
  }

  private static IEnumerable<string> Segments(string text) =>
    KeyShapeLine().IsMatch(text.Trim())
      ? new[] { text }
      : text.Split([" - "], StringSplitOptions.None)
        .SelectMany(part => ColonBreak().Split(part));

  private static string? Description(Block block) {
    string key =
      $"{block.Code.Domain}:{block.ItemClass.ToString().ToLowerInvariant()}desc-{block.Code.Path}";
    string text = Lang.GetMatching(key);
    return text.Length == 0 || text == key ? null : text;
  }

  private static List<string> ConstructionLines(
    TestWorld world,
    BlockEntity? entity
  ) {
    var text = new System.Text.StringBuilder();
    entity
      ?.GetBehavior<ExRightClickConstructable>()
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
