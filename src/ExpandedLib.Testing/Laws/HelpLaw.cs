#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A built block's help matches what its clicks do: a control that answers an empty-hand
/// click offers a help line on every face, and no line offered on a control, a part or a box with
/// no id is a click that changes nothing; a click that reaches a station's window toggle, or lands
/// a block for a place line that lists no items, is a change.</summary>
public static class HelpLaw
{
  internal const string Name = "help";

  private const string RotateLine = "exlib:blockhelp-rotate";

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
  /// de-duplicated per control, action and face; the rotate line of a network node is not judged.</remarks>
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
        cases += Judge(world, player, solid, block, sites, findings);
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static int Judge(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    List<string> findings
  )
  {
    int cases = 0;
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
      foreach (
        WorldInteraction line in RightClick(world, player, survey, box, face)
      )
        if (
          !offered.Any(o =>
            o.Face == face
            && o.Line.ActionLangCode == line.ActionLangCode
            && SameControl(o.Box, box, principal)
          )
        )
          offered.Add((box, line, face));
    }
    finally
    {
      world.Free(principal, InteractionLaw.SiteReach);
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

  private static IEnumerable<WorldInteraction> RightClick(
    TestWorld world,
    TestPlayer player,
    BlockLaws.EntityCase survey,
    BuiltStructure.BoxAt box,
    BlockFacing face
  ) =>
    survey
      .Help(box.Cell, BuiltStructure.Aim(box, face), player.Player)
      .Where(l =>
        l.MouseButton == EnumMouseButton.Right && l.ActionLangCode != RotateLine
      );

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
        && world.GetBlock(target).BlockId == block.BlockId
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
