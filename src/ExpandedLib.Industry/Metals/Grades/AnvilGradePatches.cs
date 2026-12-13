using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using ExpandedLib.Registries;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Industry.Metals;

/// <summary>Carries a work item's <see cref="Grades"/> grade through vanilla's anvil, which drops stack
/// attributes at both steps: a put sets the work item's grade from the piece laid
/// (<c>BlockEntityAnvil.TryPut</c>), and a finished recipe's output takes the work item's grade
/// (<c>BlockEntityAnvil.CheckIfFinished</c>, which the belly helve's hits also finish through).</summary>
[HarmonyPatch(typeof(BlockEntityAnvil))]
internal static class AnvilGradePatches {
  private static readonly MethodInfo SetTemperature = AccessTools.Method(
    typeof(CollectibleObject),
    nameof(CollectibleObject.SetTemperature)
  );

  private static readonly MethodInfo Clone = AccessTools.Method(
    typeof(ItemStack),
    nameof(ItemStack.Clone)
  );

  private static readonly MethodInfo Finish = AccessTools.Method(
    typeof(AnvilGrades),
    nameof(AnvilGrades.Finish)
  );

  /// <summary>Reads the grade of the held piece and whether the anvil already holds a work item.</summary>
  [HarmonyPrefix]
  [HarmonyPatch("TryPut")]
  public static void PutPrefix(
    BlockEntityAnvil __instance,
    IPlayer byPlayer,
    out (int Laid, bool HadWork) __state
  ) =>
    __state = (
      Grades.Of(byPlayer.InventoryManager.ActiveHotbarSlot.Itemstack),
      __instance.WorkItemStack != null
    );

  /// <summary>Sets the work item's grade when the put went through; a refused put changes nothing.</summary>
  [HarmonyPostfix]
  [HarmonyPatch("TryPut")]
  public static void PutPostfix(
    BlockEntityAnvil __instance,
    bool __result,
    (int Laid, bool HadWork) __state
  ) {
    if (__result)
      AnvilGrades.Put(__instance, __state.Laid, __state.HadWork);
  }

  /// <summary>Inserts <see cref="AnvilGrades.Finish"/> after the call that gives the recipe's output the
  /// work item's temperature. Leaves the method unchanged and logs one warning when that call or the
  /// output's local is not found.</summary>
  [HarmonyTranspiler]
  [HarmonyPatch(nameof(BlockEntityAnvil.CheckIfFinished))]
  public static IEnumerable<CodeInstruction> FinishTranspiler(
    IEnumerable<CodeInstruction> instructions
  ) {
    List<CodeInstruction> code = [.. instructions];
    if (!Anchor(code, out int after, out int output)) {
      RegistryLog.Logger?.Warning(
        "[exlib] BlockEntityAnvil.CheckIfFinished has no CollectibleObject.SetTemperature call after a Clone; smithed output takes no grade."
      );
      return code;
    }
    code.InsertRange(
      after + 1,
      [
        new CodeInstruction(OpCodes.Ldarg_0),
        CodeInstruction.LoadLocal(output),
        new CodeInstruction(OpCodes.Call, Finish),
      ]
    );
    return code;
  }

  /// <summary>Finds the first <see cref="CollectibleObject.SetTemperature"/> call and the local that
  /// <see cref="ItemStack.Clone"/>'s result is stored in before it.</summary>
  /// <param name="code">The instructions of <c>BlockEntityAnvil.CheckIfFinished</c>.</param>
  /// <param name="after">Index of the call.</param>
  /// <param name="output">Index of the local holding the cloned output stack.</param>
  /// <returns>False when either is missing.</returns>
  internal static bool Anchor(
    IReadOnlyList<CodeInstruction> code,
    out int after,
    out int output
  ) {
    after = -1;
    output = -1;
    for (int i = 0; i + 1 < code.Count && after < 0; i++) {
      if (code[i].Calls(Clone) && code[i + 1].IsStloc())
        output = code[i + 1].LocalIndex();
      else if (output >= 0 && code[i].Calls(SetTemperature))
        after = i;
    }
    return after >= 0;
  }
}
