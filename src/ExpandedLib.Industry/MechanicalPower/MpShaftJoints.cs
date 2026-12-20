using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Networks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>One shaft joint the graph asks of an "mpshaft" run, as <see cref="MpShaftStore.TryAddEdge"/> takes it. A
/// crossing joint carries the face each end crosses on its own cell, the rating each end's segment gives across it,
/// and the product of the junction senses (<see cref="IMpEnergySense"/>) at its two ends as its sign; a link joint
/// has no face and a negative rating, which leaves the node's rating to apply.</summary>
internal readonly record struct MpShaftJoint(
  NodeKey Input,
  NodeKey Output,
  float Ratio,
  int Sign,
  float Stiffness,
  IMpEnergyLink? Link,
  BlockFacing? InputFace = null,
  BlockFacing? OutputFace = null,
  float InputRatingNm = -1f,
  float OutputRatingNm = -1f
);

/// <summary>Reads the joints of an "mpshaft" run off the world: a unit joint across every face crossing two members share, and the geared joint of each engaged link.</summary>
internal static class MpShaftJoints {
  /// <summary>The joints among <paramref name="keys"/>, in key order, each pair once.</summary>
  /// <param name="world">The accessor members and their block entities are read through.</param>
  /// <param name="keys">Every node of the run, plus any node a placement would add.</param>
  /// <param name="memberAt">How the cell at a position takes part in the run, or null when it does not.</param>
  /// <param name="linksAt">The links held at a position.</param>
  public static List<MpShaftJoint> Gather(
    IBlockAccessor world,
    IEnumerable<NodeKey> keys,
    System.Func<BlockPos, INetworkMember?> memberAt,
    System.Func<BlockPos, IEnumerable<IMpEnergyLink>> linksAt
  ) {
    var ordered = keys.OrderBy(k => k.Pos.X)
      .ThenBy(k => k.Pos.Y)
      .ThenBy(k => k.Pos.Z)
      .ThenBy(k => k.Slot)
      .ToList();
    var present = new HashSet<NodeKey>(ordered);
    var byCell = ordered.ToLookup(k => k.Pos);
    var joints = new List<MpShaftJoint>();
    var seen = new HashSet<(NodeKey, NodeKey)>();
    foreach (NodeKey key in ordered) {
      INetworkMember? member = memberAt(key.Pos);
      if (member == null)
        continue;
      foreach (NodeCrossing crossing in member.Crossings(world, key)) {
        BlockPos beside = key.Pos.AddCopy(crossing.Face);
        INetworkMember? other = memberAt(beside);
        if (other == null)
          continue;
        foreach (NodeKey near in byCell[beside]) {
          var back = new NodeCrossing(crossing.Face.Opposite, crossing.Edge);
          if (!other.Crossings(world, near).Contains(back))
            continue;
          var pair = Order(key, near);
          if (seen.Add(pair)) {
            bool keyFirst = pair.Item1.Equals(key);
            BlockFacing keyFace = crossing.Face;
            BlockFacing nearFace = back.Face;
            float keyRating = RatingAt(world, key.Pos, keyFace);
            float nearRating = RatingAt(world, beside, nearFace);
            int sign =
              SenseAcross(world, key, keyFace) * SenseAcross(world, near, nearFace);
            joints.Add(
              new MpShaftJoint(
                pair.Item1,
                pair.Item2,
                1f,
                sign,
                Stiffness(world, key.Pos, beside),
                null,
                keyFirst ? keyFace : nearFace,
                keyFirst ? nearFace : keyFace,
                keyFirst ? keyRating : nearRating,
                keyFirst ? nearRating : keyRating
              )
            );
          }
        }
      }
    }
    var cells = new HashSet<BlockPos>(ordered.Select(k => k.Pos));
    foreach (
      BlockPos cell in cells.OrderBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z)
    )
      foreach (IMpEnergyLink link in linksAt(cell))
        if (
          link.Engaged
          && present.Contains(link.From)
          && present.Contains(link.To)
        )
          joints.Add(
            new MpShaftJoint(link.From, link.To, link.Ratio, link.Sign, 1f, link)
          );
    return joints;
  }

  /// <summary>Tries the joints a member would add at a cell, with every joint among the cells already there, on <paramref name="scratch"/>.</summary>
  /// <param name="world">The accessor members and their block entities are read through.</param>
  /// <param name="scratch">A store holding the run's nodes and joints, or empty; extended, so a copy.</param>
  /// <param name="keys">The nodes of the cells already there.</param>
  /// <param name="pos">The cell the member would fill.</param>
  /// <param name="member">The member that would stand at <paramref name="pos"/>.</param>
  /// <param name="links">The links the member would hold at <paramref name="pos"/>.</param>
  /// <param name="memberAt">How the cell at another position takes part in the run, or null when it does not.</param>
  /// <param name="linksAt">The links held at another position.</param>
  /// <returns>True when a joint touching <paramref name="pos"/> closes a ring whose ratio product is not 1. A ring whose
  /// ratio product is 1 and sign product -1 does not count: it fits, and the run holds it jammed.</returns>
  internal static bool Jams(
    IBlockAccessor world,
    MpShaftStore scratch,
    IEnumerable<NodeKey> keys,
    BlockPos pos,
    INetworkMember member,
    IEnumerable<IMpEnergyLink> links,
    System.Func<BlockPos, INetworkMember?> memberAt,
    System.Func<BlockPos, IEnumerable<IMpEnergyLink>> linksAt
  ) {
    var all = new HashSet<NodeKey>(keys);
    foreach (byte slot in member.Slots(world, pos))
      all.Add(new NodeKey(pos, slot));
    foreach (var key in all)
      if (!scratch.Nodes.ContainsKey(key))
        scratch.AddNode(key, scratch.AddGroup(), 0f, 0f);
    var joints = Gather(
      world,
      all,
      p => p.Equals(pos) ? member : memberAt(p),
      p => p.Equals(pos) ? links : linksAt(p)
    );
    bool Touches(MpShaftJoint j) =>
      j.Input.Pos.Equals(pos) || j.Output.Pos.Equals(pos);
    Apply(scratch, joints.Where(j => !Touches(j)));
    return Apply(scratch, joints.Where(Touches))
      .Any(j => !Reverses(scratch, j));
  }

  /// <summary>True when <paramref name="store"/> refused <paramref name="joint"/> only because its ring's senses
  /// disagree (<see cref="MpShaftStore.Reverses"/>).</summary>
  internal static bool Reverses(MpShaftStore store, MpShaftJoint joint) =>
    store.Reverses(
      store.IndexOf(joint.Input),
      store.IndexOf(joint.Output),
      joint.Ratio,
      joint.Sign
    );

  // The junction sense the node's block entity, or its principal's, gives a joint across face; +1 where none answers.
  private static int SenseAcross(
    IBlockAccessor world,
    NodeKey key,
    BlockFacing face
  ) {
    if (MpShaftNetwork.EntityOf(world, key.Pos) is not { } be)
      return 1;
    var sense =
      be as IMpEnergySense
      ?? be.Behaviors.OfType<IMpEnergySense>().FirstOrDefault();
    return sense != null && sense.SenseAt(key.Slot, face) < 0 ? -1 : 1;
  }

  /// <summary>The links a placed cell holds: its block entity and the behaviours on it, and the links of each that is an <see cref="IMpEnergyLinkHolder"/>.</summary>
  public static IEnumerable<IMpEnergyLink> LinksOf(
    IBlockAccessor world,
    BlockPos pos
  ) {
    BlockEntity? be = world.GetBlockEntity(pos);
    if (be is IMpEnergyLink own)
      yield return own;
    foreach (IMpEnergyLink link in be?.Behaviors.OfType<IMpEnergyLink>() ?? [])
      yield return link;
    if (be is IMpEnergyLinkHolder ownHolder)
      foreach (IMpEnergyLink link in ownHolder.Links)
        yield return link;
    foreach (
      IMpEnergyLinkHolder holder in be?.Behaviors.OfType<IMpEnergyLinkHolder>()
        ?? []
    )
      foreach (IMpEnergyLink link in holder.Links)
        yield return link;
  }

  /// <summary>Adds <paramref name="joints"/> to <paramref name="store"/> in order, skipping those it already holds.</summary>
  /// <param name="store">The store to extend; every key of a joint must be a node of it. A node meeting a joint of a ratio other than its group's must be alone in its group.</param>
  /// <param name="joints">The joints to add.</param>
  /// <returns>The joints the store refused as closing a jamming ring; none of them was added.</returns>
  public static List<MpShaftJoint> Apply(
    MpShaftStore store,
    IEnumerable<MpShaftJoint> joints
  ) {
    var refused = new List<MpShaftJoint>();
    foreach (MpShaftJoint joint in joints) {
      int input = store.IndexOf(joint.Input);
      int output = store.IndexOf(joint.Output);
      if (store.EdgeIndex(input, output) >= 0)
        continue;
      if (
        !store.TryAddEdge(
          input,
          output,
          joint.Ratio,
          joint.Sign,
          joint.Stiffness,
          joint.InputFace,
          joint.OutputFace,
          joint.InputRatingNm,
          joint.OutputRatingNm
        )
      )
        refused.Add(joint);
    }
    return refused;
  }

  private static float RatingAt(
    IBlockAccessor world,
    BlockPos pos,
    BlockFacing face
  ) =>
    world.GetBlockEntity(pos) is IMpEnergySegment segment
      ? segment.RatingAcross(face)
      : -1f;

  private static (NodeKey, NodeKey) Order(NodeKey a, NodeKey b) =>
    (a.Pos.X, a.Pos.Y, a.Pos.Z, a.Slot).CompareTo(
      (b.Pos.X, b.Pos.Y, b.Pos.Z, b.Slot)
    ) <= 0
      ? (a, b)
      : (b, a);

  // The two cells' segments in series, or the only one that has a stiffness; ring solves read only the ratios between joints.
  private static float Stiffness(IBlockAccessor world, BlockPos a, BlockPos b) {
    float ka =
      (world.GetBlockEntity(a) as IMpEnergySegment)?.StiffnessNmPerRad ?? 0f;
    float kb =
      (world.GetBlockEntity(b) as IMpEnergySegment)?.StiffnessNmPerRad ?? 0f;
    if (ka > 0f && kb > 0f)
      return ka * kb / (ka + kb);
    return ka > 0f ? ka
      : kb > 0f ? kb
      : 1f;
  }
}
