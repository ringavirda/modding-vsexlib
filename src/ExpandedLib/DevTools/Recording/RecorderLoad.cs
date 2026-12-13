#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace ExpandedLib.DevTools;

/// <summary>Counts the client's block-light changes for the recorder's <c>load</c> entries: the game raises no
/// event for them.</summary>
internal static class RecorderLoad
{
  private static long lightChanges;

  /// <summary>Light changes counted since the process started: every removal of a block light and every
  /// re-light of a block by its own id. Read by difference.</summary>
  internal static long LightChanges => Interlocked.Read(ref lightChanges);

  internal static void CountLightChange() =>
    Interlocked.Increment(ref lightChanges);

  [HarmonyPatch]
  internal static class ClientLight
  {
    private const string MapType = "Vintagestory.Client.NoObf.ClientWorldMap";

    private static bool Prepare() => AccessTools.TypeByName(MapType) != null;

    private static IEnumerable<MethodBase> TargetMethods()
    {
      Type map = AccessTools.TypeByName(MapType);
      yield return AccessTools.Method(map, "RemoveBlockLight");
      yield return AccessTools.Method(map, "UpdateLighting");
    }

    private static void Postfix(MethodBase __originalMethod, object[] __args)
    {
      if (
        __originalMethod.Name == "UpdateLighting"
        && !Equals(__args[0], __args[1])
      )
        return;
      CountLightChange();
    }
  }
}
#endif
