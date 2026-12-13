#if GAME_GE_1_22
using System;
using ExpandedLib.Blocks;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Lets the ray walk select <see cref="ReachBox"/>es where they stand. In the carrying cell its
/// reach boxes are passed over; in a cell <see cref="FreeCellReach"/> lists as reached, the reach boxes of
/// each carrying cell are tried against the cell's own hit: the nearer wins, the cell's own on a tie, and a
/// reach hit reports the carrying cell's position, block, box index and id. A selection walk only; the
/// collide walk is left as it is.</summary>
[HarmonyPatch]
internal static class FreeCellRayPatch
{
  private static readonly AccessTools.FieldRef<
    AABBIntersectionTest,
    Block
  > BlockIntersected = AccessTools.FieldRefAccess<AABBIntersectionTest, Block>(
    "blockIntersected"
  );

  // Vanilla's DecorSelectionBox is internal to the API assembly.
  private const string DecorBox = "DecorSelectionBox";

  [ThreadStatic]
  private static Cuboidd? _box;

  [ThreadStatic]
  private static Vec3d? _hit;

  [ThreadStatic]
  private static BlockPos? _owner;

  [HarmonyPatch(
    typeof(AABBIntersectionTest),
    nameof(AABBIntersectionTest.RayIntersectsBlockSelectionBox)
  )]
  [HarmonyPrefix]
  public static void Remember(
    BlockPos pos,
    out (int X, int Y, int Z) __state
  ) => __state = (pos.X, pos.InternalY, pos.Z);

  [HarmonyPatch(
    typeof(AABBIntersectionTest),
    nameof(AABBIntersectionTest.RayIntersectsBlockSelectionBox)
  )]
  [HarmonyPostfix]
  public static void ServeReaches(
    AABBIntersectionTest __instance,
    BlockPos pos,
    BlockFilter? filter,
    bool testCollide,
    (int X, int Y, int Z) __state,
    ref bool __result
  )
  {
    // A moved pos is a decor box's PosAdjust; the hit belongs to another cell.
    if (
      testCollide
      || !FreeCellReach.Any
      || __state != (pos.X, pos.InternalY, pos.Z)
    )
      return;
    if (__result)
      PassOverOwn(__instance, pos, ref __result);
    if (FreeCellReach.OwnersAt(pos.X, pos.InternalY, pos.Z) is { } owners)
      TryOwners(__instance, pos, filter, owners, ref __result);
  }

  private static void PassOverOwn(
    AABBIntersectionTest test,
    BlockPos pos,
    ref bool result
  )
  {
    IWorldIntersectionSupplier tester = test.bsTester;
    Block fluid = tester.blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid);
    Cuboidf[]? boxes = fluid.SideSolid.Any
      ? fluid.GetSelectionBoxes(tester.blockAccessor, pos)
      : tester.GetBlockIntersectionBoxes(pos);
    int hit = test.hitOnSelectionBox;
    if (boxes == null || hit >= boxes.Length || boxes[hit] is not ReachBox)
      return;

    bool found = false;
    bool wasDecor = false;
    double best = double.MaxValue;
    for (int i = 0; i < boxes.Length; i++)
    {
      if (
        boxes[i] is ReachBox
        || !Hits(test, boxes[i], pos, out BlockFacing face)
      )
        continue;
      bool isDecor = boxes[i].GetType().Name == DecorBox;
      double dist = _hit!.SquareDistanceTo(test.ray.origin);
      if (found && (!wasDecor || isDecor) && best <= dist)
        continue;
      found = true;
      wasDecor = isDecor;
      best = dist;
      Take(test, boxes, i, face);
    }
    result = found;
  }

  private static void TryOwners(
    AABBIntersectionTest test,
    BlockPos pos,
    BlockFilter? filter,
    (int X, int Y, int Z)[] owners,
    ref bool result
  )
  {
    IWorldIntersectionSupplier tester = test.bsTester;
    double own = result
      ? test.hitPosition.SquareDistanceTo(test.ray.origin)
      : double.MaxValue;
    double best = own;
    (int X, int Y, int Z) won = default;
    Block? wonBlock = null;
    BlockPos owner = _owner ??= new BlockPos(0, 0, 0, 0);
    foreach ((int X, int Y, int Z) at in owners)
    {
      owner.SetAndCorrectDimension(at.X, at.Y, at.Z);
      Block block = tester.GetBlock(owner);
      if (filter?.Invoke(owner, block) == false)
        continue;
      Cuboidf[]? boxes = tester.GetBlockIntersectionBoxes(owner);
      if (boxes == null)
        continue;
      for (int i = 0; i < boxes.Length; i++)
      {
        if (
          boxes[i] is not ReachBox reach
          || reach.Reach.X != pos.X - at.X
          || reach.Reach.Y != pos.InternalY - at.Y
          || reach.Reach.Z != pos.Z - at.Z
          || !Hits(test, boxes[i], owner, out BlockFacing face)
        )
          continue;
        double dist = _hit!.SquareDistanceTo(test.ray.origin);
        if (dist >= best)
          continue;
        best = dist;
        won = at;
        wonBlock = block;
        Take(test, boxes, i, face);
      }
    }
    if (wonBlock == null)
      return;
    pos.Set(won.X, won.Y % BlockPos.DimensionBoundary, won.Z);
    BlockIntersected(test) = wonBlock;
    result = true;
  }

  private static bool Hits(
    AABBIntersectionTest test,
    Cuboidf box,
    BlockPos at,
    out BlockFacing face
  )
  {
    face = BlockFacing.DOWN;
    Cuboidd world = (_box ??= new Cuboidd())
      .Set(box)
      .Translate(at.X, at.InternalY, at.Z);
    Vec3d hit = _hit ??= new Vec3d();
    return test.RayIntersectsWithCuboid(world, ref face, ref hit);
  }

  private static void Take(
    AABBIntersectionTest test,
    Cuboidf[] boxes,
    int index,
    BlockFacing face
  )
  {
    test.hitOnSelectionBox = index;
    test.hitOnSelectionBoxId = (boxes[index] as CuboidfWithId)?.Id;
    test.hitOnBlockFace = face;
    test.hitPosition.Set(_hit!);
  }
}
#endif
