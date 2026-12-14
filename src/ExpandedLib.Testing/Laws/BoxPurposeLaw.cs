#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>Every box a built block offers is there for something: a control's box takes a click
/// or gives info of its own, a part is one box in a cell unless another id's box cuts it, a cell
/// carries at most four boxes with no id, and every collision box lies under a selection
/// box.</summary>
public static class BoxPurposeLaw
{
  internal const string Name = "box purpose";

  private const float Overlap = 1e-4f;

  private const int Unnamed = 4;

  private static readonly BlockFacing[] Faces =
  [
    BlockFacing.UP,
    .. BlockFacing.HORIZONTALS,
  ];

  /// <summary>Stands each blocktype of <paramref name="domain"/> with controls or a footprint up
  /// built, as <see cref="HelpLaw"/> does, and reads each cell's selection and collision
  /// boxes.</summary>
  /// <remarks>A <c>part</c> row or an id the table lacks is a part, <c>instrument</c> an instrument,
  /// any other kind (doors too) a control. Findings: a control box whose info equals a body box's
  /// (no id, or a part) and that no click answers, an empty hand on its top face or each stack its
  /// right-click help shows, each on a fresh structure, an ingame error an answer; a part with
  /// several boxes in a cell not each abutting a face of another id's box over their joint bounds,
  /// other cells' boxes reaching in included; over four boxes with no id in a cell, or in a door's
  /// cell over four and its collision boxes; collision boxes no selection box, own or reaching in,
  /// overlaps by over 1e-4 on every axis. Variants are facings; one that fails to stand is
  /// skipped.</remarks>
  /// <param name="world">A world holding every variant judged and exlib's filler.</param>
  /// <param name="domain">The domain whose blocks are judged.</param>
  /// <returns>The law's blocktypes, cells read and findings, keyed by variant code.</returns>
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
      Block[] judged =
      [
        .. MultiblockLaw.FirstFacing(
          type.Where(b =>
            (
              BlockLaws.Signals(world, b).Controls
              || BlockLaws.Signals(world, b).Footprint.Count > 0
            ) && !InteractionLaw.Unplaceable(b)
          )
        ),
      ];
      if (judged.Length == 0)
        continue;
      blocks++;
      foreach (Block block in judged)
        cases += Judge(world, player, solid, block, sites, findings);
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  /// <summary>One cell of a built structure with the boxes its block gives there.</summary>
  private sealed record Cell(
    BlockPos Pos,
    Cuboidf[] Selection,
    Cuboidf[] Collision
  );

  private static int Judge(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    List<string> findings
  )
  {
    BlockLaws.EntityCase? survey = BuiltStructure.Stand(
      world,
      block,
      sites.Next(),
      solid
    );
    if (survey == null)
      return 0;
    BlockPos principal = survey.At.Copy();
    List<Cell> cells;
    var mute =
      new List<(
        BuiltStructure.BoxAt Box,
        List<(WorldInteraction Line, BlockFacing Face)> Lines
      )>();
    try
    {
      cells =
      [
        .. InteractionLaw
          .Cells(world, survey)
          .Select(pos => new Cell(
            pos,
            world.GetBlock(pos).GetSelectionBoxes(world.Accessor, pos) ?? [],
            world.GetBlock(pos).GetCollisionBoxes(world.Accessor, pos) ?? []
          )),
      ];
      foreach (Cell cell in cells)
      {
        string where = Where(cell.Pos, principal);
        findings.AddRange(Split(block, cell, cells, where));
        if (Crowded(block, cell, where) is { } crowded)
          findings.Add(crowded);
        if (Unselected(block, cell, cells, where) is { } unselected)
          findings.Add(unselected);
      }

      List<BuiltStructure.BoxAt> boxes =
      [
        .. cells.SelectMany(c =>
          c.Selection.Select(
            (b, i) => new BuiltStructure.BoxAt(c.Pos, i, b, IdOf(b))
          )
        ),
      ];
      foreach (
        BuiltStructure.BoxAt box in boxes
          .Where(b => IsControl(block, b.Id))
          .DistinctBy(b => (b.Id, b.Cell.X, b.Cell.Y, b.Cell.Z))
      )
      {
        BuiltStructure.BoxAt body =
          boxes.FirstOrDefault(b =>
            b.Cell.Equals(box.Cell) && IsPart(block, b.Id)
          )
          ?? boxes.FirstOrDefault(b => IsPart(block, b.Id))
          ?? box with
          {
            Id = null,
          };
        if (!Info(world, player, box).SequenceEqual(Info(world, player, body)))
          continue;
        mute.Add(
          (
            box,
            [
              .. Faces.SelectMany(face =>
                survey
                  .Help(box.Cell, BuiltStructure.Aim(box, face), player.Player)
                  .Where(l => l.MouseButton == EnumMouseButton.Right)
                  .Select(l => (l, face))
              ),
            ]
          )
        );
      }
    }
    finally
    {
      world.Free(principal, InteractionLaw.SiteReach);
    }

    foreach (
      (
        BuiltStructure.BoxAt box,
        List<(WorldInteraction Line, BlockFacing Face)> lines
      ) in mute
    )
      if (!Answers(world, player, solid, block, sites, principal, box, lines))
        findings.Add(
          $"{block.Code} has a {box.Name(principal)} that no click answers "
            + "and whose info is the body's"
        );
    return cells.Count;
  }

  private static string? IdOf(Cuboidf box) => (box as CuboidfWithId)?.Id;

  private static bool IsPart(Block block, string? id) =>
    id == null || BlockControls.Find(block, id) is null or { Kind: "part" };

  private static bool IsControl(Block block, string? id) =>
    id != null
    && BlockControls.Find(block, id) is { Kind: not ("part" or "instrument") };

  private static string Where(BlockPos cell, BlockPos principal) =>
    BlockLaws.CellName(
      new Vec3i(
        cell.X - principal.X,
        cell.Y - principal.Y,
        cell.Z - principal.Z
      )
    );

  /// <summary>The lines of the block info at <paramref name="box"/>'s cell with the box as the
  /// player's selection; empty when the read throws, which the readings law reports.</summary>
  private static string[] Info(
    TestWorld world,
    TestPlayer player,
    BuiltStructure.BoxAt box
  )
  {
    player.Player.CurrentBlockSelection.Returns(
      BuiltStructure.Aim(box, BlockFacing.UP)
    );
    try
    {
      return
      [
        .. (
          world
            .GetBlock(box.Cell)
            .GetPlacedBlockInfo(world.World, box.Cell, player.Player)
          ?? ""
        )
          .Split('\n')
          .Select(l => l.Trim())
          .Where(l => l.Length > 0),
      ];
    }
    catch (Exception)
    {
      return [];
    }
    finally
    {
      player.Player.CurrentBlockSelection.Returns((BlockSelection)null!);
    }
  }

  /// <summary>Whether an empty hand on <paramref name="box"/>'s top face, or any of
  /// <paramref name="lines"/> clicked with each stack it shows (an empty hand for none) on its face,
  /// is taken or changes something, each on a structure built afresh.</summary>
  private static bool Answers(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block block,
    BlockLaws.Sites sites,
    BlockPos principal,
    BuiltStructure.BoxAt box,
    List<(WorldInteraction Line, BlockFacing Face)> lines
  )
  {
    var clicks = new List<(
      BlockFacing Face,
      System.Func<BlockSelection, InteractionLaw.Click> Of
    )>
    {
      (
        BlockFacing.UP,
        aim => new InteractionLaw.Click(
          new Vec3i(0, 0, 0),
          InteractionLaw.Keys.None,
          null,
          0,
          null
        )
      ),
    };
    foreach ((WorldInteraction line, BlockFacing face) in lines)
    {
      ItemStack[] stacks =
      [
        .. (line.Itemstacks ?? [])
          .Where(s => s?.Collectible?.Code != null)
          .DistinctBy(s => s.Collectible.Code.ToString()),
      ];
      if (stacks.Length == 0)
        clicks.Add((face, aim => InteractionLaw.ClickOf(line, aim)));
      foreach (ItemStack stack in stacks)
        clicks.Add(
          (
            face,
            aim =>
              InteractionLaw.ClickOf(line, aim) with
              {
                Item = stack.Collectible,
                Count = Math.Max(1, stack.StackSize),
              }
          )
        );
    }
    return clicks.Any(click =>
      HelpLaw.OnFresh(
        world,
        player,
        solid,
        block,
        sites,
        principal,
        box,
        click.Face,
        (fresh, aim, cells) =>
          InteractionLaw.Probe(
            world,
            player,
            fresh,
            click.Of(aim) with
            {
              Aim = aim,
              Offset = new Vec3i(
                aim.Position.X - fresh.At.X,
                aim.Position.Y - fresh.At.Y,
                aim.Position.Z - fresh.At.Z
              ),
            },
            cells,
            errorsCount: true
          )
      )
        is { } result
      && (result.Taken || result.Changed)
    );
  }

  /// <summary>Every selection box of <paramref name="cells"/>, moved into
  /// <paramref name="cell"/>'s frame, with its id.</summary>
  private static IEnumerable<(Cuboidf Box, string? Id)> Around(
    Cell cell,
    List<Cell> cells
  ) =>
    cells.SelectMany(other =>
      other.Selection.Select(b =>
        (
          new Cuboidf(
            b.X1 + other.Pos.X - cell.Pos.X,
            b.Y1 + other.Pos.Y - cell.Pos.Y,
            b.Z1 + other.Pos.Z - cell.Pos.Z,
            b.X2 + other.Pos.X - cell.Pos.X,
            b.Y2 + other.Pos.Y - cell.Pos.Y,
            b.Z2 + other.Pos.Z - cell.Pos.Z
          ),
          IdOf(b)
        )
      )
    );

  private static IEnumerable<string> Split(
    Block block,
    Cell cell,
    List<Cell> cells,
    string where
  )
  {
    foreach (
      IGrouping<string, Cuboidf> part in cell
        .Selection.Where(b => IdOf(b) is { } id && IsPart(block, id))
        .GroupBy(b => IdOf(b)!)
    )
    {
      Cuboidf[] pieces = [.. part];
      if (pieces.Length < 2)
        continue;
      var joint = new Cuboidf(
        pieces.Min(p => p.X1),
        pieces.Min(p => p.Y1),
        pieces.Min(p => p.Z1),
        pieces.Max(p => p.X2),
        pieces.Max(p => p.Y2),
        pieces.Max(p => p.Z2)
      );
      Cuboidf[] cutters =
      [
        .. Around(cell, cells)
          .Where(a =>
            a.Id != null && a.Id != part.Key && Intersect(a.Box, joint)
          )
          .Select(a => a.Box),
      ];
      if (!pieces.All(p => cutters.Any(c => Abuts(p, c))))
        yield return $"{block.Code} has part {part.Key} as {pieces.Length} selection boxes in "
          + $"{where} that no other id's box cuts";
    }
  }

  private static string? Crowded(Block block, Cell cell, string where)
  {
    int unnamed = cell.Selection.Count(b => IdOf(b) == null);
    bool door = cell.Selection.Any(b =>
      IdOf(b) is { } id && BlockControls.Find(block, id) is { Kind: "door" }
    );
    int cap = door ? Math.Max(Unnamed, cell.Collision.Length) : Unnamed;
    return unnamed > cap
      ? $"{block.Code} has {unnamed} selection boxes with no id in {where}, over its {cap}"
      : null;
  }

  private static string? Unselected(
    Block block,
    Cell cell,
    List<Cell> cells,
    string where
  )
  {
    Cuboidf[] selected = [.. Around(cell, cells).Select(a => a.Box)];
    int bare = cell.Collision.Count(c => !selected.Any(s => Intersect(s, c)));
    return bare > 0
      ? $"{block.Code} has {bare} collision box(es) under no selection box in {where}"
      : null;
  }

  private static bool Abuts(Cuboidf p, Cuboidf c) =>
    Meets(p.X1, p.X2, c.X1, c.X2)
      && Across(p.Y1, p.Y2, c.Y1, c.Y2)
      && Across(p.Z1, p.Z2, c.Z1, c.Z2)
    || Meets(p.Y1, p.Y2, c.Y1, c.Y2)
      && Across(p.X1, p.X2, c.X1, c.X2)
      && Across(p.Z1, p.Z2, c.Z1, c.Z2)
    || Meets(p.Z1, p.Z2, c.Z1, c.Z2)
      && Across(p.X1, p.X2, c.X1, c.X2)
      && Across(p.Y1, p.Y2, c.Y1, c.Y2);

  private static bool Meets(float p1, float p2, float c1, float c2) =>
    Math.Abs(p2 - c1) <= Overlap || Math.Abs(p1 - c2) <= Overlap;

  private static bool Across(float p1, float p2, float c1, float c2) =>
    Math.Min(p2, c2) - Math.Max(p1, c1) > Overlap;

  private static bool Intersect(Cuboidf a, Cuboidf b) =>
    Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1) > Overlap
    && Math.Min(a.Y2, b.Y2) - Math.Max(a.Y1, b.Y1) > Overlap
    && Math.Min(a.Z2, b.Z2) - Math.Max(a.Z1, b.Z1) > Overlap;
}
#endif
