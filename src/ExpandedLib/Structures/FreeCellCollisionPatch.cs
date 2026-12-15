#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using ExpandedLib.Blocks;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Lets entities collide with <see cref="ReachBox"/>es where they stand. The terrain walks read only
/// the cells around an entity, so a carrying cell outside them, whose collision holds its reach boxes, is
/// missed: its reach boxes into the cells walked are added to the box list, and a colliding test that found
/// nothing tries them and answers the carrying cell's block.</summary>
[HarmonyPatch]
internal static class FreeCellCollisionPatch
{
  [ThreadStatic]
  private static BlockPos? _owner;

  [ThreadStatic]
  private static List<(int X, int Y, int Z)>? _found;

  [HarmonyPatch(typeof(CollisionTester), "GenerateCollisionBoxList")]
  [HarmonyPrefix]
  public static void RememberRange(
    CollisionTester __instance,
    out (int, int, int, int, int, int) __state
  ) => __state = RangeOf(__instance);

  [HarmonyPatch(typeof(CollisionTester), "GenerateCollisionBoxList")]
  [HarmonyPostfix]
  public static void AddReaches(
    CollisionTester __instance,
    IBlockAccessor blockAccessor,
    (int, int, int, int, int, int) __state
  ) => AddReachesOf(__instance, blockAccessor, __state);

  [HarmonyPatch(typeof(CachingCollisionTester), "GenerateCollisionBoxList")]
  [HarmonyPrefix]
  public static void RememberCachingRange(
    CachingCollisionTester __instance,
    out (int, int, int, int, int, int) __state
  ) => __state = RangeOf(__instance);

  [HarmonyPatch(typeof(CachingCollisionTester), "GenerateCollisionBoxList")]
  [HarmonyPostfix]
  public static void AddCachingReaches(
    CachingCollisionTester __instance,
    IBlockAccessor blockAccessor,
    (int, int, int, int, int, int) __state
  ) => AddReachesOf(__instance, blockAccessor, __state);

  [HarmonyPatch(
    typeof(CollisionTester),
    nameof(CollisionTester.GetCollidingBlock)
  )]
  [HarmonyPostfix]
  public static void CollideReaches(
    IBlockAccessor blockAccessor,
    Cuboidf entityBoxRel,
    Vec3d pos,
    bool alsoCheckTouch,
    ref Block? __result
  )
  {
    if (__result != null || !FreeCellReach.Any)
      return;
    double x1 = entityBoxRel.X1 + pos.X;
    double y1 = Math.Round(entityBoxRel.Y1 + pos.Y, 5);
    double z1 = entityBoxRel.Z1 + pos.Z;
    double x2 = entityBoxRel.X2 + pos.X;
    double y2 = entityBoxRel.Y2 + pos.Y;
    double z2 = entityBoxRel.Z2 + pos.Z;
    List<(int X, int Y, int Z)> owners = OwnersInto(
      ((int)x1, (int)y1 - 1, (int)z1),
      ((int)x2, (int)y2, (int)z2)
    );
    if (owners.Count == 0)
      return;
    var entity = new Cuboidd(x1, y1, z1, x2, y2, z2);
    BlockPos owner = _owner ??= new BlockPos(0, 0, 0, 0);
    foreach ((int X, int Y, int Z) at in owners)
    {
      owner.SetAndCorrectDimension(at.X, at.Y, at.Z);
      Block block = blockAccessor.GetBlock(owner, BlockLayersAccess.MostSolid);
      foreach (Cuboidf box in OwnerBoxes(block, blockAccessor, owner))
        if (
          box is ReachBox
          && (
            alsoCheckTouch
              ? entity.IntersectsOrTouches(box, at.X, at.Y, at.Z)
              : entity.Intersects(box, at.X, at.Y, at.Z)
          )
        )
        {
          __result = block;
          return;
        }
    }
  }

  private static (int, int, int, int, int, int) RangeOf(
    CollisionTester tester
  ) =>
    (
      tester.minPos.X,
      tester.minPos.Y,
      tester.minPos.Z,
      tester.maxPos.X,
      tester.maxPos.Y,
      tester.maxPos.Z
    );

  // An unchanged range is vanilla's early return: the list was kept, reaches included.
  private static void AddReachesOf(
    CollisionTester tester,
    IBlockAccessor accessor,
    (int, int, int, int, int, int) before
  )
  {
    if (!FreeCellReach.Any || before == RangeOf(tester))
      return;
    BlockPos min = tester.minPos;
    BlockPos max = tester.maxPos;
    List<(int X, int Y, int Z)> owners = OwnersInto(
      (min.X, min.Y, min.Z),
      (max.X, max.Y, max.Z)
    );
    BlockPos owner = _owner ??= new BlockPos(0, 0, 0, 0);
    foreach ((int X, int Y, int Z) at in owners)
    {
      owner.SetAndCorrectDimension(at.X, at.Y, at.Z);
      Block block = accessor.GetBlock(owner, BlockLayersAccess.MostSolid);
      foreach (Cuboidf box in OwnerBoxes(block, accessor, owner))
        if (box is ReachBox)
          tester.CollisionBoxList.Add(box, at.X, at.Y, at.Z, block);
    }
  }

  /// <summary>The collision boxes of the carrying cell at <paramref name="owner"/>; none, logged once, when its
  /// block throws.</summary>
  private static Cuboidf[] OwnerBoxes(
    Block block,
    IBlockAccessor accessor,
    BlockPos owner
  ) =>
    ControlBoxes.Guarded(
      block,
      owner,
      () => block.GetCollisionBoxes(accessor, owner) ?? [],
      []
    );

  /// <summary>Each carrying cell outside the inclusive range <paramref name="min"/>..<paramref name="max"/>
  /// (x, internal y, z) that reaches into a cell of it, once.</summary>
  /// <returns>A list reused by the next call on this thread.</returns>
  private static List<(int X, int Y, int Z)> OwnersInto(
    (int X, int Y, int Z) min,
    (int X, int Y, int Z) max
  )
  {
    List<(int X, int Y, int Z)> found = _found ??= [];
    found.Clear();
    for (int x = min.X; x <= max.X; x++)
    for (int y = min.Y; y <= max.Y; y++)
    for (int z = min.Z; z <= max.Z; z++)
    {
      if (FreeCellReach.OwnersAt(x, y, z) is not { } owners)
        continue;
      foreach ((int X, int Y, int Z) at in owners)
        if (
          (
            at.X < min.X
            || at.X > max.X
            || at.Y < min.Y
            || at.Y > max.Y
            || at.Z < min.Z
            || at.Z > max.Z
          ) && !found.Contains(at)
        )
          found.Add(at);
    }
    return found;
  }
}
#endif
