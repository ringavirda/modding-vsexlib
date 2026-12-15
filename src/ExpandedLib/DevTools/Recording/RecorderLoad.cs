#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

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

  private static readonly ConcurrentDictionary<string, long> lightBy = new();
  private static readonly string[] SkippedFrames =
  [
    "Vintagestory.Common.",
    "HarmonyLib.",
    "ExpandedLib.DevTools.RecorderLoad",
    "Vintagestory.Client.NoObf.ClientWorldMap.",
  ];

  /// <summary>Whether the light hooks work out a caller key for each change; set while a client recording runs,
  /// since the stack walk costs more than the count.</summary>
  internal static volatile bool Keying;

  /// <summary>Counts one light change under <paramref name="key"/>.</summary>
  internal static void CountLightChange(string key)
  {
    CountLightChange();
    lightBy.AddOrUpdate(key, 1, (_, n) => n + 1);
  }

  /// <summary>Takes the counts by key made since the last call.</summary>
  /// <returns>Each key with its count, largest first; empty when none were counted.</returns>
  internal static List<KeyValuePair<string, long>> TakeLightBy()
  {
    var taken = new List<KeyValuePair<string, long>>();
    foreach (string key in lightBy.Keys)
      if (lightBy.TryRemove(key, out long n))
        taken.Add(new(key, n));
    return [.. taken.OrderByDescending(p => p.Value).ThenBy(p => p.Key)];
  }

  /// <summary>The key a light change is counted under.</summary>
  /// <param name="method">The hooked method's name.</param>
  /// <param name="frames">The call stack as <c>Namespace.Type.Method</c>, innermost first.</param>
  /// <param name="block">The code of the block whose light changed.</param>
  /// <param name="pos">The cell whose light changed.</param>
  /// <returns>The method, the first two frames outside the engine's common layer, Harmony, this hook and the hooked
  /// type, the block code and the cell as <c>x,y,z</c>, joined by <c>|</c>.</returns>
  internal static string KeyOf(
    string method,
    IEnumerable<string> frames,
    string block,
    BlockPos pos
  ) =>
    string.Join(
      "|",
      new[] { method }
        .Concat(
          frames
            .Where(f =>
              !SkippedFrames.Any(s => f.StartsWith(s, StringComparison.Ordinal))
            )
            .Take(2)
        )
        .Append(block)
        .Append($"{pos.X},{pos.Y},{pos.Z}")
    );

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

    private static void Postfix(
      object __instance,
      MethodBase __originalMethod,
      object[] __args
    )
    {
      bool update = __originalMethod.Name == "UpdateLighting";
      if (update && !Equals(__args[0], __args[1]))
        return;
      if (!Keying)
      {
        CountLightChange();
        return;
      }
      CountLightChange(
        KeyOf(
          __originalMethod.Name,
          new StackTrace(false)
            .GetFrames()
            .Select(f => f.GetMethod())
            .Where(m => m?.DeclaringType != null)
            .Select(m => $"{m!.DeclaringType!.FullName}.{m.Name}"),
          BlockCodeAt(
            __instance,
            update ? (int)__args[1] : -1,
            (BlockPos)__args[^1]
          ),
          (BlockPos)__args[^1]
        )
      );
    }

    private static string BlockCodeAt(object map, int id, BlockPos pos)
    {
      try
      {
        if (id < 0)
          id = (int)
            Traverse
              .Create(map)
              .Method("UncheckedGetBlockId", pos.X, pos.Y, pos.Z)
              .GetValue();
        return Traverse
          .Create(map)
          .Property("Blocks")
          .GetValue<IList<Block>>()[id]
          .Code.ToString();
      }
      catch (Exception)
      {
        return "?";
      }
    }
  }
}
#endif
