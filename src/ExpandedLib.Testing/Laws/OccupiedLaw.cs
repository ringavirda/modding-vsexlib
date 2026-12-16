using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A block with a footprint is refused while any cell of that footprint is taken, and the
/// refusal writes nothing: no cell of the footprint, nor the cell it was aimed at, is
/// changed.</summary>
public static class OccupiedLaw {
  internal const string Name = "occupied";

  /// <summary>Places each blocktype of <paramref name="domain"/> that declares a footprint, as a
  /// survival player holding it would from the first stand and face that lands it in a clear
  /// world, reads the cells its fillers took, clears them, then places it again once per such cell
  /// with a solid block standing there.</summary>
  /// <remarks>A finding is a block that lands from no stand (its footprint cannot be judged), a
  /// placement that throws, one that lands over the taken cell, one that replaces the solid block, and
  /// one that refuses but leaves a block in the cell aimed at or in another cell of its footprint.
  /// The cells judged are the ones the placement raised fillers on; a block with none is not
  /// judged. A block assembled by hand is placed through its fixing and lands over the taken cell
  /// only when the facing the server offered covers it.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged and exlib's structure
  /// filler (<see cref="BlockLaws.Run"/> stands one).</param>
  /// <param name="domain">The domain whose blocks are placed.</param>
  /// <returns>The law's blocktypes, placements made and findings, each keyed by the held variant's
  /// code.</returns>
  public static BlockLaws.Law Run(TestWorld world, string domain) {
    var findings = new List<string>();
    var sites = new BlockLaws.Sites();
    int blocks = 0,
      cases = 0;
    TestPlayer player = world.Player("occupier");
    player.GameMode = EnumGameMode.Survival;
    player.Entity.LocalEyePos.Returns(new Vec3d());
    Block solid = BlockLaws.Solid(world);
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    ) {
      Block[] hosts =
      [
        .. MultiblockLaw.FirstFacing(
          type.Where(b =>
            BlockLaws.Signals(world, b).Footprint.Count > 0
            && !InteractionLaw.Unplaceable(b)
          )
        ),
      ];
      if (hosts.Length == 0)
        continue;
      blocks++;
      foreach (Block held in hosts)
        cases += Judge(world, player, solid, held, sites, findings);
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  private static int Judge(
    TestWorld world,
    TestPlayer player,
    Block solid,
    Block held,
    BlockLaws.Sites sites,
    List<string> findings
  ) {
    int cases = 0;
    BlockPos control = sites.Next();
    BlockPos principal = control;
    bool handAssembled = HandAssemblySpec.Of(held) != null;
    (string Where, Vec3d Eye)? stand = null;
    BlockFacing? against = null;
    Vec3i[] offsets = [];
    try {
      foreach ((string where, Vec3d eye) in PlacementLaw.Stands)
        foreach (BlockFacing face in BlockFacing.ALLFACES) {
          cases++;
          if (
            !PlacementLaw.PlaceAt(world, player, held, control, eye, face, out _)
          )
            continue;
          principal = PlacementLaw.Landed(world, held, control);
          stand = (where, eye);
          against = face;
          offsets =
          [
            .. BlockLaws
            .FillersOf(world, principal)
            .Select(p => new Vec3i(
              p.X - principal.X,
              p.Y - principal.Y,
              p.Z - principal.Z
            )),
        ];
          break;
        }
    } catch (Exception e) {
      findings.Add(
        $"{held.Code} placed in a clear world threw {BlockLaws.Describe(e)}"
      );
      return cases;
    }
    if (stand is not { } from || against is not { } face0) {
      findings.Add(
        $"{held.Code} lands from no stand against no face in a clear world, so its footprint "
          + "cannot be judged"
      );
      return cases;
    }
    world.Accessor.SetBlock(0, principal);

    foreach (Vec3i offset in offsets) {
      cases++;
      BlockPos at = sites.Next();
      BlockPos origin = PlacementLaw.Landed(world, held, at);
      BlockPos taken = origin.AddCopy(offset.X, offset.Y, offset.Z);
      string cell = BlockLaws.CellName(offset);
      world.Accessor.SetBlock(solid.BlockId, taken);
      try {
        bool went = PlacementLaw.PlaceAt(
          world,
          player,
          held,
          at,
          from.Eye,
          face0,
          out _
        );
        if (went) {
          if (!handAssembled || world.GetBlock(taken).BlockId != solid.BlockId)
            findings.Add(
              $"{held.Code} placed {from.Where} with {cell} taken landed anyway"
            );
        } else if (world.GetBlock(taken).BlockId != solid.BlockId)
          findings.Add(
            $"{held.Code} placed {from.Where} with {cell} taken was refused and replaced the "
              + "block there"
          );
        else {
          string[] written =
          [
            .. offsets
              .Select(o => (Pos: origin.AddCopy(o.X, o.Y, o.Z), Cell: o))
              .Append((Pos: origin, Cell: new Vec3i(0, 0, 0)))
              .Where(c => !c.Pos.Equals(taken) && world.GetBlock(c.Pos).Id != 0)
              .Select(c => BlockLaws.CellName(c.Cell)),
          ];
          if (written.Length > 0)
            findings.Add(
              $"{held.Code} placed {from.Where} with {cell} taken was refused but wrote "
                + string.Join(", ", written)
            );
        }
      } catch (Exception e) {
        findings.Add(
          $"{held.Code} placed {from.Where} with {cell} taken threw {BlockLaws.Describe(e)}"
        );
      } finally {
        world.Free(at, InteractionLaw.SiteReach);
      }
    }
    return cases;
  }
}
