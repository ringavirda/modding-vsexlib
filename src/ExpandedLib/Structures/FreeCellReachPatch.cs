using HarmonyLib;
using Vintagestory.API.Common;

namespace ExpandedLib.Structures;

/// <summary>Indexes a reaching structure in <see cref="FreeCellReach"/> when its principal's block entity
/// initialises. A block entity class that overrides <c>Initialize</c> without calling the base escapes
/// it.</summary>
[HarmonyPatch]
internal static class FreeCellReachPatch {
  [HarmonyPatch(typeof(BlockEntity), nameof(BlockEntity.Initialize))]
  [HarmonyPostfix]
  public static void TrackPrincipal(BlockEntity __instance, ICoreAPI api) {
    if (__instance.Pos != null && api?.World?.BlockAccessor is { } accessor)
      FreeCellReach.Track(accessor, __instance.Pos);
  }
}
