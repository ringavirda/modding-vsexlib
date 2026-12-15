using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Indexes a reaching structure in <see cref="FreeCellReach"/> when its principal's block entity
/// initialises, and a block of a mod's domain that gives selection boxes past its cell when it is placed,
/// exchanged or removed. A block entity class that overrides <c>Initialize</c> without calling the base
/// escapes it.</summary>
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

  [HarmonyPatch]
  internal static class Exchanged {
    private const string LibName = "VintagestoryLib";

    /// <summary>The <c>ExchangeBlock(int, BlockPos)</c> each block accessor of the game's library declares
    /// itself.</summary>
    internal static IEnumerable<MethodBase> Accessors() =>
      AppDomain
        .CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name == LibName)
        .SelectMany(a => AccessTools.GetTypesFromAssembly(a))
        .Where(t => typeof(IBlockAccessor).IsAssignableFrom(t))
        .Select(t =>
          t.GetMethod(
            nameof(IBlockAccessor.ExchangeBlock),
            BindingFlags.Public
              | BindingFlags.Instance
              | BindingFlags.DeclaredOnly,
            null,
            [typeof(int), typeof(BlockPos)],
            null
          )
        )
        .OfType<MethodBase>()
        .Where(m => !m.IsAbstract);

    private static bool Prepare() => Accessors().Any();

    private static IEnumerable<MethodBase> TargetMethods() => Accessors();

    internal static void Postfix(IBlockAccessor __instance, object[] __args) =>
      CellSplitBlocks.Track(__instance, (BlockPos)__args[1]);
  }

  [HarmonyPatch]
  internal static class Overrides {
    private static readonly string[] Names =
    [
      nameof(Block.OnBlockPlaced),
      nameof(Block.OnBlockRemoved),
    ];

    /// <summary>The <c>OnBlockPlaced</c> and <c>OnBlockRemoved</c> each block class of the loaded assemblies
    /// declares itself, the base <see cref="Block"/>'s excluded.</summary>
    internal static IEnumerable<MethodBase> Declared() =>
      AppDomain
        .CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic)
        .SelectMany(a => AccessTools.GetTypesFromAssembly(a))
        .Where(t =>
          t != typeof(Block)
          && !t.IsGenericTypeDefinition
          && typeof(Block).IsAssignableFrom(t)
        )
        .SelectMany(t =>
          t.GetMethods(
            BindingFlags.Public
              | BindingFlags.Instance
              | BindingFlags.DeclaredOnly
          )
        )
        .Where(m =>
          !m.IsAbstract
          && Names.Contains(m.Name)
          && m.GetParameters().Length >= 2
        )
        .Where(m =>
          m.GetParameters()[0].ParameterType == typeof(IWorldAccessor)
        )
        .Where(m => m.GetParameters()[1].ParameterType == typeof(BlockPos))
        .Cast<MethodBase>();

    private static bool Prepare() => Declared().Any();

    private static IEnumerable<MethodBase> TargetMethods() => Declared();

    internal static void Postfix(
      Block __instance,
      MethodBase __originalMethod,
      object[] __args
    ) {
      var world = (IWorldAccessor)__args[0];
      var pos = (BlockPos)__args[1];
      if (!CellSplitBlocks.Gives(__instance))
        return;
      if (__originalMethod.Name == nameof(Block.OnBlockRemoved))
        FreeCellReach.Forget(pos);
      else
        FreeCellReach.Track(world.BlockAccessor, pos);
    }
  }
}
