#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>What the player reads of a mod's blocks and items holds no raw code: no lang key, no
/// code with a domain, no wildcard, no unfilled argument, in the current <see cref="Lang"/>
/// language (<see cref="RealLang.Use"/> stands the real one).</summary>
public static class RawTextLaw
{
  internal const string Name = "rawtext";

  /// <summary>Reads the name, the held tooltip and the handbook page text of every item and block
  /// of <paramref name="domain"/> in <paramref name="world"/>.</summary>
  /// <remarks>Collectibles whose creative stacks the stand-in world leaves unresolved lose them, and
  /// the mechanical power mod is started when absent. A finding is a raw code in a read
  /// (<see cref="RawText.In"/>), a handbook page that throws, a name that is empty and a bill line or station the page leaves out
  /// because it matches no collectible. A
  /// tooltip that throws is skipped: the stand-in world lacks the game systems some vanilla
  /// tooltips read. Reads are in the language current when it is called.</remarks>
  /// <param name="world">A world that loaded the domain's real items and blocks.</param>
  /// <param name="domain">The domain whose collectibles are read.</param>
  /// <returns>The law's collectibles read (as blocks and cases) and findings, each starting with
  /// the collectible's code.</returns>
  public static BlockLaws.Law Handbook(TestWorld world, string domain)
  {
    var findings = new List<string>();
    int cases = 0;
    ClearUnresolvedStacks(world);
    if (world.Mods.GetModSystem<MechanicalPowerMod>() == null)
    {
      var power = new MechanicalPowerMod();
      world.Mods.Register(power);
      power.Start(world.Api);
    }
    foreach (
      CollectibleObject c in world.World.Collectibles.Where(c =>
        c?.Code?.Domain == domain
      )
    )
    {
      cases++;
      var stack = new ItemStack(c);
      Read(findings, c.Code, "name", () => stack.GetName(), required: true);
      Read(
        findings,
        c.Code,
        "tooltip",
        () =>
        {
          var info = new StringBuilder();
          c.GetHeldItemInfo(
            new DummySlot(stack, new DummyInventory(world.Api)),
            info,
            world.World,
            false
          );
          return info.ToString();
        }
      );
      foreach (string code in HandbookBill.Dropped(world.ClientApi.World, c))
        findings.Add(
          $"{c.Code} bill leaves out '{code}', which matches nothing"
        );
      Read(
        findings,
        c.Code,
        "handbook",
        () => string.Join("\n", HandbookText.Lines(world.ClientApi, stack))
      );
    }
    return new BlockLaws.Law(Name, cases, cases, findings);
  }

  /// <summary>Places every variant of each block of <paramref name="domain"/> as
  /// <see cref="NameLaw"/> does, and reads its placed name, its info and its interaction help for a
  /// test player, fresh and, for a block with a construction, again at each construction stage and
  /// with it completed.</summary>
  /// <remarks>A finding is a raw code in a read; a read that throws is skipped. A block whose placement
  /// throws is left to <see cref="InfoLaw"/>. At each stage the law also reads the refusal that names
  /// the tool and the off-hand tool of the next stage. It does not read the refusal of a stage paid in
  /// two materials, a hand assembly refusal, a block's controls and gauges, a dialog, a chat message,
  /// an entity's name, or a block's tooltip when the stand-in world cannot compose it.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged.</param>
  /// <param name="domain">The domain whose blocks are placed.</param>
  /// <param name="variants">How many variants of each blocktype are placed, in registration order;
  /// 1 or more.</param>
  /// <param name="notPlaceable">Code path prefixes of blocks that cannot stand bare and are
  /// skipped.</param>
  /// <param name="notCompletable">Code path prefixes of blocks <see cref="RccFake.Complete"/>
  /// cannot complete; they are read fresh only.</param>
  /// <returns>The law's blocktypes, variants placed and findings.</returns>
  public static BlockLaws.Law Placed(
    TestWorld world,
    string domain,
    int variants,
    IReadOnlyCollection<string> notPlaceable,
    IReadOnlyCollection<string> notCompletable
  )
  {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    IPlayer reader = world.Player("reader").Player;
    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      blocks++;
      foreach (
        Block block in type.OrderBy(b => b.BlockId)
          .Where(b => !Starts(b, notPlaceable))
          .Take(variants)
      )
      {
        if (block is Structures.BlockStructureFiller)
          continue;
        BlockPos at = sites.Next();
        var step = new BlockLaws.EntityCase(world, block, at, null);
        if (!step.Place(judged: false))
          continue;
        cases++;
        ReadPlaced(world, block, at, reader, "placed", findings);
        if (
          step.Entity != null
          && ConstructionOf(step.Entity) is { } construction
        )
          ReadStages(world, block, at, reader, construction, findings);
        if (
          step.Entity != null
          && !Starts(block, notCompletable)
          && Completable(step.Entity)
        )
        {
          try
          {
            RccFake.Complete(step.Entity);
          }
          catch (Exception)
          {
            continue;
          }
          ReadPlaced(world, block, at, reader, "built", findings);
        }
      }
    }
    return new BlockLaws.Law(Name + "-placed", blocks, cases, findings);
  }

  private static void ClearUnresolvedStacks(TestWorld world)
  {
    foreach (CollectibleObject c in world.ClientApi.World.Collectibles)
      try
      {
        c.GetHandBookStacks(world.ClientApi);
      }
      catch (NullReferenceException)
      {
        c.CreativeInventoryStacks = null;
      }
  }

  private static bool Starts(
    Block block,
    IReadOnlyCollection<string> prefixes
  ) =>
    prefixes.Any(p => block.Code.Path.StartsWith(p, StringComparison.Ordinal));

  private static bool Completable(BlockEntity entity) =>
    ReflectionHelpers.TryGetField(entity, "_rcc", out _)
    || ReflectionHelpers.TryGetField(entity, "_animator", out _);

  private static ExRightClickConstruction? ConstructionOf(BlockEntity entity)
  {
    object? holder = entity;
    if (
      ReflectionHelpers.TryGetField(entity, "_animator", out object? animator)
      && animator != null
    )
      holder = animator;
    if (
      ReflectionHelpers.TryGetField(holder, "_rcc", out object? rcc)
      && rcc is ExRightClickConstructable constructable
    )
      return constructable.Construction;
    return entity.GetBehavior<ExRightClickConstructable>()?.Construction;
  }

  private static void ReadStages(
    TestWorld world,
    Block block,
    BlockPos at,
    IPlayer reader,
    ExRightClickConstruction construction,
    List<string> findings
  )
  {
    int fresh = construction.CurrentCompletedStage;
    try
    {
      for (int stage = 0; stage < construction.Stages.Length; stage++)
      {
        construction.CurrentCompletedStage = stage;
        if (stage > 0)
          ReadPlaced(world, block, at, reader, $"stage {stage}", findings);
        if (stage + 1 < construction.Stages.Length)
          ReadRefusals(
            world,
            block,
            construction.Stages[stage + 1],
            $"stage {stage}",
            findings
          );
      }
    }
    finally
    {
      construction.CurrentCompletedStage = fresh;
    }
  }

  private static void ReadRefusals(
    TestWorld world,
    Block block,
    ExConstructionStage next,
    string state,
    List<string> findings
  )
  {
    if (next.Tool != null)
      Read(
        findings,
        block.Code,
        state + " missing tool",
        () =>
          Lang.Get(
            "exlib:ingameerror-construction-missingtool",
            ExRightClickConstruction.ToolKindName(world.World, next.Tool)
          )
      );
    if (next.OffHandTool != null)
      Read(
        findings,
        block.Code,
        state + " missing off-hand tool",
        () =>
          Lang.Get(
            "exlib:ingameerror-construction-missingoffhand",
            ExRightClickConstruction.ToolKindName(world.World, next.OffHandTool)
          )
      );
  }

  private static void ReadPlaced(
    TestWorld world,
    Block block,
    BlockPos at,
    IPlayer reader,
    string state,
    List<string> findings
  )
  {
    var selection = new BlockSelection { Position = at.Copy() };
    reader.CurrentBlockSelection.Returns(selection);
    Read(
      findings,
      block.Code,
      state + " name",
      () => block.GetPlacedBlockName(world.World, at),
      required: true
    );
    Read(
      findings,
      block.Code,
      state + " info",
      () => block.GetPlacedBlockInfo(world.World, at, reader)
    );
    Read(
      findings,
      block.Code,
      state + " help",
      () =>
        string.Join(
          "\n",
          (
            block.GetPlacedBlockInteractionHelp(world.World, selection, reader)
            ?? []
          ).SelectMany(h =>
            new[] { Lang.Get(h.ActionLangCode) }.Concat(
              (h.Itemstacks ?? []).Select(s => s.GetName())
            )
          )
        )
    );
  }

  private static void Read(
    List<string> findings,
    AssetLocation code,
    string what,
    Func<string?> read,
    bool required = false
  )
  {
    string? text;
    try
    {
      text = read();
    }
    catch (Exception e)
    {
      if (what == "handbook")
        findings.Add($"{code} {what} threw {BlockLaws.Describe(e)}");
      return;
    }
    if (required && string.IsNullOrWhiteSpace(text))
      findings.Add($"{code} {what} is empty");
    foreach (string raw in RawText.In(text))
      findings.Add($"{code} {what} shows {raw}");
  }
}
#endif
