using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>Carries the util's running clips across an animator rebuild: <see cref="Hold"/> before the
/// build, <see cref="Resume"/> after the repose has started the clips again.</summary>
internal static class ClipCarry {
  /// <summary>The frame, weight and iteration of every listed clip the util's current animator is
  /// playing, by code, case-insensitive; empty when the util has no animator.</summary>
  public static Dictionary<string, Held> Hold(BlockEntityAnimationUtil util) {
    var held = new Dictionary<string, Held>(StringComparer.OrdinalIgnoreCase);
    if (util.animator is not { } animator)
      return held;
    foreach (string code in util.activeAnimationsByAnimCode.Keys)
      if (animator.GetAnimationState(code) is { Active: true } state)
        held[code] = new Held(
          state.CurrentFrame,
          state.EasingFactor,
          state.Iterations
        );
    return held;
  }

  /// <summary>Starts every listed clip found in <paramref name="held"/> at its held place and poses
  /// <paramref name="animator"/> at once with a zero step. Mutates the listed clips' StartFrameOnce
  /// and the animator's clip states. Clips not in <paramref name="held"/> start from their own frames.</summary>
  /// <remarks>The new renderer draws before the util's next frame steps the animator; without the
  /// zero step that frame shows the rest pose.</remarks>
  public static void Resume(
    BlockEntityAnimationUtil util,
    AnimatorBase animator,
    Dictionary<string, Held> held
  ) {
    var started = new List<(RunningAnimation State, int Iterations)>();
    foreach (
      (string code, AnimationMetaData meta) in util.activeAnimationsByAnimCode
    ) {
      if (animator.GetAnimationState(code) is not { Animation: not null } state)
        continue;
      if (!state.Active && held.TryGetValue(code, out Held was)) {
        meta.StartFrameOnce = was.Frame;
        state.EasingFactor = was.Easing;
        state.Iterations = was.Iterations;
      }
      started.Add((state, state.Iterations));
    }
    animator.OnFrame(util.activeAnimationsByAnimCode, 0f);
    // A zero step at frame 0 counts a wrap the clip never made.
    foreach ((RunningAnimation state, int iterations) in started)
      if (state.Running)
        state.Iterations = iterations;
  }

  /// <summary>A clip's place on the animator a rebuild replaces.</summary>
  internal readonly record struct Held(
    float Frame,
    float Easing,
    int Iterations
  );
}
