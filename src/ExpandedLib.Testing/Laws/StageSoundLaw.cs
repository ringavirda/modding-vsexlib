#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>Every paid construction stage plays a sound: each stage after stage 0 of a block whose entity carries
/// <see cref="ExRightClickConstructable"/>, paid by a survival player's click on the block, plays at least one
/// sound through the world's <c>PlaySoundAt</c> during that click.</summary>
/// <remarks>The click goes through the block's own <see cref="Block.OnBlockInteractStart"/>, as the game's does,
/// aimed at the top face of the principal cell, with the stage's materials on the hotbar and its tools in hand. A
/// stage that click leaves unpaid is clicked again holding each stack the block's help names there, in order,
/// then each of the stage's materials, until one pays it. A stage no such click pays is a finding, and the
/// variant's later stages are not judged.</remarks>
public static class StageSoundLaw
{
  internal const string Name = "stage sound";

  /// <summary>Pays each stage of each variant of <paramref name="domain"/>'s blocks that carry construction
  /// stages, placed on a solid stand-in, and judges each as <see cref="StageSoundLaw"/> says.</summary>
  /// <remarks>Registers and starts a <see cref="MechanicalPowerMod"/> when the world holds none. Clears the
  /// received calls of <see cref="TestWorld.World"/> before each click. A blocktype counts when one of its
  /// variants has a stage past stage 0. A placement or payment of a block that declares the behaviour that throws
  /// or logs a warning or an error is a finding.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged and the items their stages and
  /// help name. The sounds a paid stage resolves come from the world's collectibles and from
  /// <c>CraftSequenceRegistry.Shared</c>, so a world loaded as the game (<see cref="TestWorld.LoadAsGame"/>)
  /// hears what a server plays; a world of bare stand-ins hears only what the blocks play
  /// themselves.</param>
  /// <param name="domain">The domain whose blocks are paid.</param>
  /// <returns>The law's blocktypes, stages paid and findings, each keyed by the variant's code.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain)
  {
    if (world.Mods.GetModSystem<MechanicalPowerMod>() == null)
    {
      var power = new MechanicalPowerMod();
      world.Mods.Register(power);
      power.Start(world.Api);
    }
    Block solid = BlockLaws.Solid(world);
    var sites = new BlockLaws.Sites();
    var findings = new List<string>();
    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      bool staged = false;
      foreach (Block block in type)
      {
        if (
          block is BlockStructureFiller
          || InteractionLaw.Unplaceable(block)
          || block.BlockEntityBehaviors?.Any(b =>
            b.Name == nameof(ExRightClickConstructable)
          )
            is not true
        )
          continue;
        BlockLaws.EntityCase? step = InteractionLaw.StandUp(
          world,
          block,
          sites.Next(),
          solid,
          null,
          findings
        );
        if (
          step?.Entity?.GetBehavior<ExRightClickConstructable>()
            is not { } construction
          || construction.Construction.Stages.Length < 2
        )
          continue;
        staged = true;
        string code = block.Code.ToString();
        int logged = world.Log.Entries.Count;
        bool unpaid = false;
        try
        {
          StructureBreaks.Pay(
            world,
            step.At,
            block,
            construction,
            construction.Construction.Stages.Length - 1,
            StructureBreaks.Payment.Survival,
            [],
            (stage, payer) =>
            {
              if (!Click(world, step, construction, stage, payer))
              {
                unpaid = true;
                findings.Add(
                  $"{code} stage {stage} is not paid by a click on the block holding its tool, a stack its "
                    + "help names or one of its materials"
                );
                return;
              }
              cases++;
              if (
                !world
                  .World.ReceivedCalls()
                  .Any(c =>
                    c.GetMethodInfo().Name == nameof(IWorldAccessor.PlaySoundAt)
                  )
              )
                findings.Add($"{code} stage {stage} is paid without a sound");
            }
          );
        }
        catch (InvalidOperationException) when (unpaid) { }
        catch (Exception e)
        {
          findings.Add($"{code} threw {BlockLaws.Describe(e)}");
        }
        foreach (
          (EnumLogType kind, string message) in world
            .Log.Entries.Skip(logged)
            .ToList()
        )
        {
          world.Log.Expect(kind, message);
          if (kind is EnumLogType.Warning or EnumLogType.Error)
            findings.Add($"{code} logged {kind}: {message}");
        }
      }
      if (staged)
        blocks++;
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  /// <summary>Clicks the block standing at <paramref name="step"/>'s principal with what the payer holds, then,
  /// while <paramref name="stage"/> is unpaid, with each stack the block's help names in hand, then each stack on
  /// its hotbar past the hand.</summary>
  /// <remarks>Clears the received calls of <see cref="TestWorld.World"/> before each click, so the calls left are
  /// the paying click's own.</remarks>
  /// <returns>Whether <paramref name="stage"/> is paid.</returns>
  private static bool Click(
    TestWorld world,
    BlockLaws.EntityCase step,
    ExRightClickConstructable construction,
    int stage,
    TestPlayer payer
  )
  {
    BlockSelection selection = InteractionLaw.Selection(step.At);
    bool Paid() => construction.Construction.CurrentCompletedStage >= stage;
    world.World.ClearReceivedCalls();
    world
      .GetBlock(step.At)
      .OnBlockInteractStart(world.World, payer.Player, selection);
    if (Paid())
      return true;
    WorldInteraction[] help =
      world
        .GetBlock(step.At)
        .GetPlacedBlockInteractionHelp(world.World, selection, payer.Player)
      ?? [];
    ItemStack[] bill =
    [
      .. payer
        .Hotbar.Skip(1)
        .Select(slot => slot.Itemstack)
        .OfType<ItemStack>(),
    ];
    var tried = new HashSet<string>();
    foreach (
      ItemStack stack in help.SelectMany(h => h.Itemstacks ?? [])
        .OfType<ItemStack>()
        .Concat(bill)
    )
    {
      if (!tried.Add(stack.Collectible.Code.ToString()))
        continue;
      payer.Hold(stack.Clone());
      world.World.ClearReceivedCalls();
      world
        .GetBlock(step.At)
        .OnBlockInteractStart(world.World, payer.Player, selection);
      if (Paid())
        return true;
    }
    return false;
  }
}
#endif
