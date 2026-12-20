using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Networks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>Asks whether joints a placement would add close a ring that cannot turn, for a side that holds no "mpshaft" run: the shafts and links around the cell are read from the loaded blocks, and the joints are tried by the same code <see cref="BlockNetwork"/> runs of type "mpshaft" try them with.</summary>
public static class MpRingTrace {
  /// <summary>True when a run, found by following the placed shafts and links from the cells, holds two or more of them and the links close a ring in it whose ratio product is not 1. A ring whose senses alone disagree fits; the run holds it jammed.</summary>
  /// <param name="world">The accessor members and block entities are read through.</param>
  /// <param name="pos">The cell the links start from; a member of the "mpshaft" network already stands there.</param>
  /// <param name="member">The member that would stand at <paramref name="pos"/>, answering the links as <paramref name="links"/> says.</param>
  /// <param name="links">The links <paramref name="pos"/> would hold, with their keys, ratios and signs.</param>
  /// <param name="others">The cells the links end in.</param>
  /// <param name="linksAt">The links a placed cell holds; <c>MpShaftJoints.LinksOf</c> on the server's block entities, or what the caller reads off the blocks where the entities do not hold them.</param>
  /// <returns>False when no followed run holds two of the cells, since joining separate runs closes no ring.</returns>
  public static bool Jams(
    IBlockAccessor world,
    BlockPos pos,
    INetworkMember member,
    IReadOnlyList<IMpEnergyLink> links,
    IEnumerable<BlockPos> others,
    System.Func<BlockPos, IEnumerable<IMpEnergyLink>> linksAt
  ) {
    const string type = "mpshaft";
    INetworkMember? MemberAt(BlockPos p) =>
      NetworkMembership.Resolve(world, p, type);
    BlockPos[] cells = [pos, .. others];
    HashSet<BlockPos> claimed = [];
    foreach (BlockPos start in cells) {
      if (claimed.Contains(start))
        continue;
      HashSet<NodeKey> keys = Follow(
        world,
        start,
        MemberAt,
        linksAt,
        out var run
      );
      claimed.UnionWith(run);
      if (cells.Count(run.Contains) < 2)
        continue;
      if (
        MpShaftJoints.Jams(
          world,
          new MpShaftStore(),
          keys,
          pos,
          member,
          links,
          MemberAt,
          linksAt
        )
      )
        return true;
    }
    return false;
  }

  private static HashSet<NodeKey> Follow(
    IBlockAccessor world,
    BlockPos start,
    System.Func<BlockPos, INetworkMember?> memberAt,
    System.Func<BlockPos, IEnumerable<IMpEnergyLink>> linksAt,
    out HashSet<BlockPos> run
  ) {
    HashSet<NodeKey> keys = [];
    HashSet<BlockPos> reached = [start];
    run = reached;
    Queue<BlockPos> queue = new([start]);
    while (queue.Count > 0) {
      BlockPos cell = queue.Dequeue();
      if (memberAt(cell) is not { } member)
        continue;
      foreach (byte slot in member.Slots(world, cell)) {
        var key = new NodeKey(cell, slot);
        keys.Add(key);
        foreach (NodeCrossing crossing in member.Crossings(world, key))
          Visit(cell.AddCopy(crossing.Face));
      }
      foreach (IMpEnergyLink link in linksAt(cell))
        if (link.Engaged) {
          Visit(link.From.Pos);
          Visit(link.To.Pos);
        }
    }
    return keys;

    void Visit(BlockPos next) {
      if (reached.Add(next))
        queue.Enqueue(next);
    }
  }
}
