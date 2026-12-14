using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>Rendering helper for a block entity that animates through <see cref="BEBehaviorAnimatable"/> and <see cref="BlockEntityAnimationUtil"/> but is not raised via RightClickConstructable.</summary>
public sealed class ToggleAnimator {
  private readonly BlockEntity _be;
  private readonly Action<BEBehaviorAnimatable> _build;

  private BEBehaviorAnimatable? _animatable;
  private bool _ready;
  private Action? _repose;

  /// <param name="be">The owning block entity.</param>
  /// <param name="build">(Re)builds the animator on the resolved animatable behavior. Runs client-side only.</param>
  public ToggleAnimator(BlockEntity be, Action<BEBehaviorAnimatable> build) {
    _be = be;
    _build = build;
  }

  /// <summary>Whether a real animator currently exists; the gate on <see cref="Pose"/>.</summary>
  public bool Ready => _ready;

  /// <summary>The wrapped animation utility, or null off-client or before <see cref="Initialize"/>.</summary>
  public BlockEntityAnimationUtil? AnimUtil => _animatable?.animUtil;

  /// <summary>Resolves the animatable behavior, runs the initial build and applies the first pose, which runs after the build with no clip running, on the client only.</summary>
  /// <param name="repose">Starts the clips the entity's state wants; every <see cref="Rebuild"/> runs it again.</param>
  public void Initialize(Action repose) {
    _repose = repose;
    _animatable = _be.GetBehavior<BEBehaviorAnimatable>();
    if (_be.Api is not ICoreClientAPI || _animatable == null)
      return;

    Rebuild();
  }

  /// <summary>(Re)builds the animator through the build delegate, re-evaluates the ready-guard and runs
  /// the repose given to <see cref="Initialize"/>, with no frame drawn at rest: a clip the repose starts
  /// again goes on from the frame, weight and iteration it had, and the new animator is posed before this
  /// returns. Every clip the repose does not start again stops at once, with no ease out. A no-op
  /// off-client, without a <see cref="BEBehaviorAnimatable"/> or before <see cref="Initialize"/>.</summary>
  public void Rebuild() {
    if (_be.Api is not ICoreClientAPI || _animatable == null)
      return;

    BlockEntityAnimationUtil util = _animatable.animUtil;
    Dictionary<string, ClipCarry.Held> held = ClipCarry.Hold(util);
    _build(_animatable);
    // A failed shape resolve leaves animUtil.animator null; posing against it NREs inside vanilla.
    _ready = util.animator != null;
    // The renderer has read the util's drawing state; clearing earlier would hide the block until the repose.
    util.activeAnimationsByAnimCode.Clear();
    if (!_ready)
      return;
    _repose?.Invoke();
    ClipCarry.Resume(util, util.animator!, held);
  }

  /// <summary>Runs <paramref name="pose"/> against the animation utility only on a client with a live animator.</summary>
  public void Pose(Action<BlockEntityAnimationUtil> pose) {
    if (_be.Api is not ICoreClientAPI || _animatable == null || !_ready)
      return;
    pose(_animatable.animUtil);
  }
}
