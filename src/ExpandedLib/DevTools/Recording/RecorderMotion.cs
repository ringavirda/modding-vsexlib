#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.DevTools;

/// <summary>What a motion burst reads of a block: its animator and the clips running on it.</summary>
internal static class RecorderMotion
{
  /// <summary>The pass time a burst samples at, in milliseconds after its start.</summary>
  public const int SampleEveryMs = 250;

  /// <summary>How long a burst lasts, in milliseconds.</summary>
  public const int BurstMs = 2000;

  /// <summary>The offsets, in milliseconds after the burst's start, at which a burst takes a picture.</summary>
  public static readonly int[] ShotAtMs = [750, 1250, 2000];

  /// <summary>The burst pictures one recording takes.</summary>
  public const int BurstShotCap = 120;

  private const float ClipFloor = 0.005f;

  private static readonly ConcurrentDictionary<
    Type,
    System.Func<BlockEntity, object?>?
  > Readers = new();

  /// <summary>The animator of the block entity at a position.</summary>
  /// <param name="blocks">The client's block accessor.</param>
  /// <param name="pos">The block position.</param>
  /// <returns>The animator of its <c>BEBehaviorAnimatable</c>, else of the first
  /// <c>BlockEntityAnimationUtil</c> field or property of the block entity's type; null when the block has no block
  /// entity or no animator yet.</returns>
  public static AnimatorBase? AnimatorAt(IBlockAccessor blocks, BlockPos pos)
  {
    BlockEntity? entity = blocks.GetBlockEntity(pos);
    if (entity == null)
      return null;
    if (entity.GetBehavior<BEBehaviorAnimatable>() is { } behavior)
      return behavior.animUtil?.animator;
    System.Func<BlockEntity, object?>? read = Readers.GetOrAdd(
      entity.GetType(),
      FindUtil
    );
    return (read?.Invoke(entity) as BlockEntityAnimationUtil)?.animator;
  }

  /// <summary>The clip rows of an animator, rounded as a <c>motion</c> entry writes them.</summary>
  /// <param name="animator">The animator to read.</param>
  /// <returns>One row per clip that is active, running or weighs above 0.005, in animator order, each with code,
  /// frame (to 0.1), of (frame count), weight (to 0.01), active and running; empty when no clip moves or
  /// weighs.</returns>
  public static JArray Clips(AnimatorBase animator)
  {
    var rows = new JArray();
    foreach (RunningAnimation clip in animator.Animations)
      if (clip.Active || clip.Running || clip.BlendedWeight > ClipFloor)
        rows.Add(
          new JObject
          {
            ["code"] = clip.Animation?.Code ?? clip.meta?.Code,
            ["frame"] = Math.Round(clip.CurrentFrame, 1),
            ["of"] = clip.Animation?.QuantityFrames,
            ["weight"] = Math.Round(clip.BlendedWeight, 2),
            ["active"] = clip.Active,
            ["running"] = clip.Running,
          }
        );
    return rows;
  }

  private static System.Func<BlockEntity, object?>? FindUtil(Type type)
  {
    const BindingFlags all =
      BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    foreach (FieldInfo field in type.GetFields(all))
      if (typeof(BlockEntityAnimationUtil).IsAssignableFrom(field.FieldType))
        return entity => field.GetValue(entity);
    foreach (PropertyInfo property in type.GetProperties(all))
      if (
        property.GetIndexParameters().Length == 0
        && property.CanRead
        && typeof(BlockEntityAnimationUtil).IsAssignableFrom(
          property.PropertyType
        )
      )
        return entity => property.GetValue(entity);
    return null;
  }
}
#endif
