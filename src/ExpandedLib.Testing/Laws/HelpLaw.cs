#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A built block's help matches what its clicks do: a control that answers an empty-hand
/// click offers a help line on every face, and no line offered on a control, a part or a box with
/// no id is a click that changes nothing; a click that reaches a station's window toggle, or lands
/// a block for a place line that lists no items, is a change.</summary>
public static partial class HelpLaw
{
  internal const string Name = "help";

  private const string RotateLine = "exlib:blockhelp-rotate";

  private const int MaxLength = 32;

  private static readonly string[] KeyWords =
  [
    "click",
    "clicks",
    "right-click",
    "left-click",
    "sneak",
    "shift",
    "ctrl",
    "let go",
    "hold",
  ];

  private static readonly string[] RequirementWords =
  [
    "need",
    "needs",
    "needed",
    "require",
    "requires",
    "required",
    "must",
    "off hand",
  ];

  [GeneratedRegex(@"<[^>]*>")]
  private static partial Regex Tags();

  [GeneratedRegex(@"\([^()]*\)")]
  private static partial Regex Brackets();

  [GeneratedRegex(@"\{[^}]*\}")]
  private static partial Regex Placeholders();

  [GeneratedRegex(
    @"^(?<body>.*?) \((?:hold|(?<tool>[^()]+) in off hand)\)$",
    RegexOptions.Singleline
  )]
  private static partial Regex Exempt();

  private static readonly BlockFacing[] Faces =
  [
    BlockFacing.UP,
    .. BlockFacing.HORIZONTALS,
  ];

  /// <summary>Stands each blocktype of <paramref name="domain"/> that declares controls up with
  /// every construction stage built, reads the help each selection box offers on its top and four
  /// side faces, and clicks, on a structure built afresh each time, each control's empty hand and
  /// each right-click line once.</summary>
  /// <remarks>A finding is a control that is no part, whose empty-hand click on its top face is
  /// taken or changes something, and that offers no right-click line on a face; a right-click line
  /// on a control, clicked as offered (its first item held, an empty hand for none), that changes
  /// no code, tree, drop or hand and gives the player nothing but an ingame error; and the same
  /// line on a part or a box with no id. A refused empty-hand click that changes nothing exempts a
  /// control, so a control that takes a held item only is not asked for a line. Lines are
  /// de-duplicated per control, action and face; the rotate line of a network node is not judged. Each line offered, of either button, is also read as text (rows HT1 to HT8: at most 32 visible characters, no comma, "or", digit, bracket, key word, "when", "while" or "if", and no requirement word outside the one exempt parenthesis) and as an icon (HI1 to HI3: no tool word where its stacks could show the tool, no stack's name in the words). A line may end in one exempt parenthesis, "(hold)" or "(tool in off hand)", which none of these rows but HI3 read.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged and exlib's structure
  /// filler (<see cref="BlockLaws.Run"/> stands one).</param>
  /// <param name="domain">The domain whose blocks are judged.</param>
  /// <returns>The law's blocktypes, clicks made and findings, each keyed by the variant's
  /// code.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain)
  {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    TestPlayer player = InteractionLaw.User(world);
    Block solid = BlockLaws.Solid(world);
    HashSet<string> tools = ToolWords(world);
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      Block[] declaring =
      [
        .. MultiblockLaw.FirstFacing(
          type.Where(b =>
            BlockLaws.Signals(world, b).Controls
            && !InteractionLaw.Unplaceable(b)
          )
        ),
      ];
      if (declaring.Length == 0)
        continue;
      blocks++;
      foreach (Block block in declaring)
        cases += Judge(world, player, solid, block, sites, tools, findings);
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static int Judge(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    HashSet<string> tools,
    List<string> findings
  )
  {
    int cases = 0;
    var read = new Dictionary<string, WorldInteraction>();
    BlockLaws.EntityCase? survey = BuiltStructure.Stand(
      world,
      block,
      sites.Next(),
      solid
    );
    if (survey == null)
      return cases;
    BlockPos principal = survey.At.Copy();
    List<BuiltStructure.BoxAt> boxes;
    var offered =
      new List<(
        BuiltStructure.BoxAt Box,
        WorldInteraction Line,
        BlockFacing Face
      )>();
    try
    {
      boxes = BuiltStructure.Boxes(world, survey);
      foreach (BuiltStructure.BoxAt box in boxes)
      foreach (BlockFacing face in FacesOf(block, box))
      foreach (WorldInteraction line in Lines(survey, box, face, player))
      {
        read.TryAdd(
          line.ActionLangCode
            + "|"
            + string.Join(
              ",",
              (line.Itemstacks ?? []).Select(s => s.Collectible.Code)
            ),
          line
        );
        if (line.MouseButton != EnumMouseButton.Right)
          continue;
        if (
          !offered.Any(o =>
            o.Face == face
            && o.Line.ActionLangCode == line.ActionLangCode
            && SameControl(o.Box, box, principal)
          )
        )
          offered.Add((box, line, face));
      }
    }
    finally
    {
      world.Free(principal, InteractionLaw.SiteReach);
    }

    foreach (WorldInteraction line in read.Values)
    {
      string visible = Visible(line.ActionLangCode);
      foreach (string row in TextFindings(visible, tools))
        findings.Add(
          $"{block.Code} help line \"{line.ActionLangCode}\" reads \"{visible}\" and breaks {row}"
        );
      foreach (string row in IconRows(visible, StacksOf(line), tools))
        findings.Add(
          $"{block.Code} help line \"{line.ActionLangCode}\" reads \"{visible}\" and breaks {row}"
        );
    }

    var idle =
      new List<(BuiltStructure.BoxAt Box, string Action, List<string> Faces)>();
    foreach (
      (
        BuiltStructure.BoxAt box,
        WorldInteraction line,
        BlockFacing face
      ) in offered
    )
    {
      cases++;
      if (
        Changes(world, player, solid, block, sites, principal, box, line, face)
        != false
      )
        continue;
      if (
        idle.Find(i =>
          i.Action == line.ActionLangCode && SameControl(i.Box, box, principal)
        ) is
        { Faces: { } faces }
      )
        faces.Add(face.Code);
      else
        idle.Add((box, line.ActionLangCode, [face.Code]));
    }
    foreach (
      (BuiltStructure.BoxAt box, string action, List<string> faces) in idle
    )
    {
      string what =
        box.Id != null && !IsPart(block, box.Id) ? "control"
        : box.Id != null ? "part"
        : "box with no id";
      findings.Add(
        $"{block.Code} offers \"{action}\" on its {box.Name(principal)} ({what}), "
          + $"and the click changed nothing on its {string.Join(", ", faces)} face(s)"
      );
    }

    foreach (
      IGrouping<string, BuiltStructure.BoxAt> control in boxes
        .Where(b => b.Id != null && !IsPart(block, b.Id))
        .GroupBy(b => b.Id!)
    )
    {
      BuiltStructure.BoxAt box = control.First();
      cases++;
      if (!Answers(world, player, solid, block, sites, principal, box))
        continue;
      string[] bare =
      [
        .. Faces
          .Where(face =>
            !offered.Any(o => o.Box.Id == box.Id && o.Face == face)
          )
          .Select(f => f.Code),
      ];
      if (bare.Length > 0)
        findings.Add(
          $"{block.Code} answers an empty-hand click on its {box.Name(principal)} and offers "
            + $"no help line on its {string.Join(", ", bare)} face(s)"
        );
    }
    return cases;
  }

  private static BlockFacing[] FacesOf(Block block, BuiltStructure.BoxAt box) =>
    box.Id == null || IsPart(block, box.Id) ? [BlockFacing.UP] : Faces;

  private static bool IsPart(Block block, string id) =>
    BlockControls.Find(block, id) is { Kind: "part" };

  private static bool SameControl(
    BuiltStructure.BoxAt a,
    BuiltStructure.BoxAt b,
    BlockPos principal
  ) =>
    a.Id != null
      ? a.Id == b.Id
      : b.Id == null && a.Cell.Equals(b.Cell) && a.Index == b.Index;

  private static IEnumerable<WorldInteraction> Lines(
    BlockLaws.EntityCase survey,
    BuiltStructure.BoxAt box,
    BlockFacing face,
    TestPlayer player
  ) =>
    survey
      .Help(box.Cell, BuiltStructure.Aim(box, face), player.Player)
      .Where(l => l.ActionLangCode != RotateLine);

  private static string Visible(string actionLangCode) =>
    Placeholders().Replace(Tags().Replace(Lang.Get(actionLangCode), ""), "X");

  private static List<(string Name, string? Tool)> StacksOf(
    WorldInteraction line
  ) =>
    [
      .. (line.Itemstacks ?? []).Select(s =>
        (
          s.Collectible.GetHeldItemName(s),
          s.Collectible.Tool?.ToString().ToLowerInvariant()
        )
      ),
    ];

  private static HashSet<string> ToolWords(TestWorld world)
  {
    var words = new HashSet<string>(
      Enum.GetNames<EnumTool>().Select(n => n.ToLowerInvariant())
    );
    foreach (
      CollectibleObject c in world
        .World.Items.Cast<CollectibleObject>()
        .Concat(world.World.Blocks)
        .Where(c => c?.Tool != null)
    )
      words.Add(c.GetHeldItemName(new ItemStack(c)).ToLowerInvariant());
    return words;
  }

  private static bool HasWord(string text, string word) =>
    Regex.IsMatch(
      text,
      $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(word)}(?![\p{{L}}\p{{N}}])",
      RegexOptions.IgnoreCase
    );

  private static string Body(
    string visible,
    IReadOnlySet<string> tools,
    out string? offHandTool
  )
  {
    offHandTool = null;
    Match m = Exempt().Match(visible);
    if (!m.Success)
      return visible;
    if (m.Groups["tool"].Success)
    {
      string tool = m.Groups["tool"].Value.ToLowerInvariant();
      if (!tools.Contains(tool))
        return visible;
      offHandTool = tool;
    }
    return m.Groups["body"].Value;
  }

  /// <summary>The text rows a help line's visible text breaks: HT1 at most 32 characters, HT2 no
  /// comma, HT3 no "or", HT4 no digit, HT5 no bracket, HT6 no key word, HT7 no "when", "while" or
  /// "if", HT8 no requirement word outside brackets.</summary>
  /// <param name="visible">The line's en text with VTML tags removed.</param>
  /// <param name="tools">The lowercased tool words; an off-hand parenthesis names one.</param>
  /// <returns>The ids HT1 to HT8 of the rows broken, none for a clean line.</returns>
  public static List<string> TextFindings(
    string visible,
    IReadOnlySet<string> tools
  )
  {
    string body = Body(visible, tools, out _);
    var rows = new List<string>();
    if (body.Length > MaxLength)
      rows.Add("HT1");
    if (body.Contains(','))
      rows.Add("HT2");
    if (HasWord(body, "or"))
      rows.Add("HT3");
    if (body.Any(char.IsDigit))
      rows.Add("HT4");
    if (body.IndexOfAny(['(', ')', '[', ']', '{', '}']) >= 0)
      rows.Add("HT5");
    if (KeyWords.Any(w => HasWord(body, w)))
      rows.Add("HT6");
    if (new[] { "when", "while", "if" }.Any(w => HasWord(body, w)))
      rows.Add("HT7");
    string unbracketed = Brackets().Replace(body, " ");
    if (RequirementWords.Any(w => HasWord(unbracketed, w)))
      rows.Add("HT8");
    return rows;
  }

  /// <summary>The icon rows a help line breaks.</summary>
  /// <param name="visible">The line's en text with VTML tags removed.</param>
  /// <param name="stacks">The held name and lowercased <see cref="EnumTool"/> name (null for
  /// none) of each stack the line shows.</param>
  /// <param name="tools">The lowercased tool words.</param>
  /// <returns>The ids HI1 to HI3 of the rows broken, none for a clean line.</returns>
  internal static List<string> IconRows(
    string visible,
    List<(string Name, string? Tool)> stacks,
    HashSet<string> tools
  )
  {
    string body = Body(visible, tools, out string? offHand);
    var rows = new List<string>();
    if (stacks.Count == 0 && tools.Any(t => HasWord(body, t)))
      rows.Add("HI1");
    if (stacks.Any(s => s.Name.Length > 0 && HasWord(body, s.Name)))
      rows.Add("HI2");
    if (
      offHand != null
      && stacks.Any(s =>
        s.Tool == offHand
        || string.Equals(s.Name, offHand, StringComparison.OrdinalIgnoreCase)
      )
    )
      rows.Add("HI3");
    return rows;
  }

  /// <summary>Whether the empty-hand click on <paramref name="box"/>'s top face, on a structure
  /// built afresh, is taken or changes something.</summary>
  private static bool Answers(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    BlockPos principal,
    BuiltStructure.BoxAt box
  ) =>
    OnFresh(
      world,
      player,
      solid,
      block,
      sites,
      principal,
      box,
      BlockFacing.UP,
      (fresh, aim, cells) =>
        InteractionLaw.Probe(
          world,
          player,
          fresh,
          new InteractionLaw.Click(
            new Vec3i(0, 0, 0),
            InteractionLaw.Keys.None,
            null,
            0,
            null
          )
          {
            Aim = aim,
            Offset = Offset(fresh.At, aim.Position),
          },
          cells,
          errorsCount: true
        )
    )
      is { } result
    && (result.Taken || result.Changed);

  /// <summary>Whether clicking <paramref name="line"/> as offered, on a structure built afresh,
  /// changes anything; null when the click could not be made.</summary>
  private static bool? Changes(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    BlockPos principal,
    BuiltStructure.BoxAt box,
    WorldInteraction line,
    BlockFacing face
  ) =>
    OnFresh(
      world,
      player,
      solid,
      block,
      sites,
      principal,
      box,
      face,
      (fresh, aim, cells) =>
        InteractionLaw.ClickOf(line, aim) is { Item: null } && IsPlaceLine(line)
          ? (false, Lands(world, player, solid, aim, cells))
          : InteractionLaw.Probe(
            world,
            player,
            fresh,
            InteractionLaw.ClickOf(line, aim) with
            {
              Aim = aim,
              Offset = Offset(fresh.At, aim.Position),
            },
            cells,
            errorsCount: false
          )
    )?.Changed;

  private static bool IsPlaceLine(WorldInteraction line) =>
    line.ActionLangCode.EndsWith("-place", System.StringComparison.Ordinal);

  /// <summary>Whether <paramref name="block"/>, held by the player, lands against the face
  /// <paramref name="aim"/> names; a face whose neighbour is a cell of the structure itself has
  /// nowhere to land and is not judged.</summary>
  private static bool Lands(
    TestWorld world,
    TestPlayer player,
    Block block,
    BlockSelection aim,
    BlockPos[] structure
  )
  {
    BlockPos target = aim.Position.AddCopy(aim.Face);
    return structure.Any(c => c.Equals(target))
      || (
        PlacementLaw.PlaceAt(
          world,
          player,
          block,
          target,
          PlacementLaw.Stands[0].Eye,
          aim.Face,
          out _
        )
        && world.GetBlock(PlacementLaw.Landed(world, block, target)).BlockId
          == block.BlockId
      );
  }

  private static Vec3i Offset(BlockPos principal, BlockPos cell) =>
    new(cell.X - principal.X, cell.Y - principal.Y, cell.Z - principal.Z);

  /// <summary>Runs <paramref name="act"/> on a structure of <paramref name="block"/> built afresh,
  /// aimed at <paramref name="box"/>'s <paramref name="face"/> side moved to the fresh structure,
  /// with the fresh structure's cells; null when the structure could not be built.</summary>
  internal static (bool Taken, bool Changed)? OnFresh(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    BlockPos principal,
    BuiltStructure.BoxAt box,
    BlockFacing face,
    System.Func<
      BlockLaws.EntityCase,
      BlockSelection,
      BlockPos[],
      (bool Taken, bool Changed)?
    > act
  )
  {
    BlockLaws.EntityCase? fresh = BuiltStructure.Stand(
      world,
      block,
      sites.Next(),
      solid
    );
    if (fresh == null)
      return null;
    try
    {
      Vec3i at = Offset(principal, box.Cell);
      BuiltStructure.BoxAt moved = box with
      {
        Cell = fresh.At.AddCopy(at.X, at.Y, at.Z),
      };
      return act(
        fresh,
        BuiltStructure.Aim(moved, face),
        InteractionLaw.Cells(world, fresh)
      );
    }
    finally
    {
      world.Free(fresh.At, InteractionLaw.SiteReach);
    }
  }
}
#endif
