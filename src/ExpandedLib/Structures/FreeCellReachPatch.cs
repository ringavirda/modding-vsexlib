using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Indexes a reaching structure in <see cref="FreeCellReach"/> when its principal's block entity
/// initialises, and a block of a mod's domain that gives selection boxes past its cell when it is placed
/// and when it is removed. A block entity class that overrides <c>Initialize</c> without calling the base, or
/// a block that overrides <c>OnBlockPlaced</c> or <c>OnBlockRemoved</c> without calling the base, escapes
/// it.</summary>
[HarmonyPatch]
internal static class FreeCellReachPatch {
  [HarmonyPatch(typeof(BlockEntity), nameof(BlockEntity.Initialize))]
  [HarmonyPostfix]
  public static void TrackPrincipal(BlockEntity __instance, ICoreAPI api) {
    if (__instance.Pos != null && api?.World?.BlockAccessor is { } accessor)
      FreeCellReach.Track(accessor, __instance.Pos);
  }

  [HarmonyPatch(typeof(Block), nameof(Block.OnBlockPlaced))]
  [HarmonyPostfix]
  public static void TrackPlaced(
    Block __instance,
    IWorldAccessor world,
    BlockPos blockPos
  ) {
    if (CellSplitBlocks.Gives(__instance))
      FreeCellReach.Track(world.BlockAccessor, blockPos);
  }

  [HarmonyPatch(typeof(Block), nameof(Block.OnBlockRemoved))]
  [HarmonyPostfix]
  public static void ForgetRemoved(Block __instance, BlockPos pos) {
    if (CellSplitBlocks.Gives(__instance))
      FreeCellReach.Forget(pos);
  }
}
