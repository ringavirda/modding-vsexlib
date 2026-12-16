using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ExpandedLib.Helpers;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Blocks;

/// <summary>Owns the animator and <see cref="ExRightClickConstructable"/> lifecycle shared by
/// constructed, animator-rendered mega-blocks.</summary>
public sealed class ConstructedAnimator {
  private static readonly ConditionalWeakTable<
    BlockEntityAnimationUtil,
    string[]
  > Drawn = [];

  private const string MeshCacheName = "exlib-constructed-meshes";
  private const int WarmIntervalMs = 40;

  private readonly BlockEntity _be;
  private readonly Func<string>? _cacheKey;
  private readonly Action<BlockEntityAnimationUtil, MeshData>? _onAnimatorBuilt;
  private readonly Func<ITexPositionSource?>? _texSource;

  // System.Func spelled out: Vintagestory.API.Common declares its own Func<,>, ambiguous otherwise.
  private readonly System.Func<string[]?, string[]?>? _composeElements;
  private readonly System.Func<string[]?>? _hideElements;

  private BEBehaviorAnimatable? _animatable;
  private ExRightClickConstructable? _rcc;
  private bool _ready;
  private Action? _repose;
  private long _warmListener;

  /// <param name="be">The owning block entity.</param>
  /// <param name="cacheKey">Per-block animator/shape cache key, evaluated lazily; null is
  /// <see cref="AnimatorKeys.Of"/> of the entity's current block.</param>
  /// <param name="onAnimatorBuilt">Optional hook run after each successful (re)build, before the
  /// running clips are dropped and before the pose.</param>
  /// <param name="texSource">Optional texture source for the build, evaluated per build.</param>
  /// <param name="composeElements">Optional refinement of the element set, applied to every
  /// build.</param>
  /// <param name="hideElements">Optional names of elements cut out of the shape, with their children, at
  /// any depth, evaluated per build; null, or a function that returns null, hides nothing.</param>
  public ConstructedAnimator(
    BlockEntity be,
    Func<string>? cacheKey = null,
    Action<BlockEntityAnimationUtil, MeshData>? onAnimatorBuilt = null,
    Func<ITexPositionSource?>? texSource = null,
    System.Func<string[]?, string[]?>? composeElements = null,
    System.Func<string[]?>? hideElements = null
  ) {
    _be = be;
    _cacheKey = cacheKey;
    _onAnimatorBuilt = onAnimatorBuilt;
    _texSource = texSource;
    _composeElements = composeElements;
    _hideElements = hideElements;
  }

  /// <summary>Names of shape elements that get an animator joint although no clip keys them, so a pose
  /// written to them (<c>ElementPose.degOffX</c> and its siblings) is drawn. Each named element and its
  /// children get one. Empty, the default, resolves joints from the shape's clips alone. Read at every
  /// build, so set it before <see cref="Initialize"/>.</summary>
  public IReadOnlyList<string> JointElements { get; init; } = [];

  /// <summary>True once the player has finished the construction stages. Valid on the server
  /// too.</summary>
  public bool IsConstructed => _rcc?.IsComplete ?? false;

  /// <summary>Whether a real animator currently exists. The single gate on <see cref="Pose"/>.</summary>
  public bool Ready => _ready;

  /// <summary>The wrapped animation utility, or null off-client / before <see cref="Initialize"/>.</summary>
  public BlockEntityAnimationUtil? AnimUtil => _animatable?.animUtil;

  /// <summary>The construction behavior, or null when the block has none (a purely-animated machine).</summary>
  public ExRightClickConstructable? Rcc => _rcc;

  /// <summary>Resolves the animatable and construction behaviors, wires construction-stage
  /// re-tessellation, builds the initial mesh and applies the first pose. Safe to call on any
  /// side.</summary>
  /// <remarks>When the entity has a <see cref="BEBehaviorClipActions"/>, this animator
  /// <see cref="BEBehaviorClipActions.Claim"/>s the build: the behaviour poses the animator built here and
  /// never builds its own.</remarks>
  /// <param name="repose">Applies the pose after each build, which starts with no clip running; a clip
  /// it starts that ran before the build goes on where it was. Null when the entity's clip actions pose
  /// it.</param>
  public void Initialize(Action? repose = null) {
    _repose = repose;
    _animatable = _be.GetBehavior<BEBehaviorAnimatable>();
    _rcc = _be.GetBehavior<ExRightClickConstructable>();
    _be.GetBehavior<BEBehaviorClipActions>()?.Claim();

    if (_be.Api is not ICoreClientAPI || _animatable == null || _be.IsOverAir())
      return;

    // Re-render whenever a construction stage adds/removes elements.
    if (_rcc != null)
      _rcc.OnShapeChanged += OnShapeChanged;

    Renew(_rcc?.shape?.SelectiveElements, _repose);
  }

  private void OnShapeChanged(CompositeShape cs) =>
    Renew(cs?.SelectiveElements, _repose);

  /// <summary>Rebuilds the mesh at the current construction stage and re-applies the pose, with no
  /// frame drawn at rest: a clip the pose starts again goes on from the frame, weight and iteration
  /// it had, and the new animator is posed before this returns. A clip the pose does not start again
  /// stops at once. Off-client only the pose runs.</summary>
  public void Refresh() => Renew(_rcc?.shape?.SelectiveElements, _repose);

  private static ConcurrentDictionary<
    string,
    (MeshData Mesh, Shape Shape)
  > MeshCache(ICoreAPI api) {
    if (
      api.ObjectCache.TryGetValue(MeshCacheName, out object? cache)
      && cache is ConcurrentDictionary<string, (MeshData, Shape)> typed
    )
      return typed;
    var fresh = new ConcurrentDictionary<string, (MeshData, Shape)>();
    api.ObjectCache[MeshCacheName] = fresh;
    return fresh;
  }

  /// <summary>How many meshes the constructed animators of <paramref name="api"/> hold for reuse.</summary>
  internal static int CachedMeshes(ICoreAPI api) => MeshCache(api).Count;

  private string MeshKey(string[]? selectiveElements, string[]? hidden) =>
    string.Join(
      '|',
      Key(),
      _be.Block.Id,
      selectiveElements == null ? "*" : string.Join(',', selectiveElements),
      hidden == null ? "" : string.Join(',', hidden),
      string.Join(',', JointElements)
    );

  private AssetLocation ShapePath() =>
    _be
      .Block.Shape.Base.Clone()
      .WithPathPrefixOnce("shapes/")
      .WithPathAppendixOnce(".json");

  // With parsed set, a copy of it with hidden cut out; else a fresh parse, null when nothing is hidden.
  private Shape? HiddenShape(string[]? hidden, Shape? parsed = null) {
    if (parsed == null && (hidden == null || hidden.Length == 0))
      return null;

    Shape? shape = parsed?.Clone() ?? Shape.TryGet(_be.Api, ShapePath());
    if (hidden != null)
      foreach (string name in hidden)
        shape?.RemoveElementByName(name);
    return shape;
  }

  /// <summary>(Re)builds the animator to render exactly the given elements, narrowed by the
  /// constructor's element composer where one was supplied, without the repose. The entity's
  /// <see cref="BEBehaviorClipActions"/>, when it has one, poses the new animator; a clip it starts
  /// again goes on from the frame, weight and iteration it had, and the animator is posed before this
  /// returns.</summary>
  /// <remarks>Without clip actions the caller starts the clips the entity's state wants, from their
  /// own start frames, after this returns; <see cref="Refresh"/> does both with no frame at rest. Every
  /// clip nothing starts again stops at once, with no ease out. A no-op off-client or without a
  /// <see cref="BEBehaviorAnimatable"/>.</remarks>
  /// <param name="selectiveElements">Element names to draw; null draws the whole shape.</param>
  public void Rebuild(string[]? selectiveElements) =>
    Renew(selectiveElements, null);

  private void Renew(string[]? selectiveElements, Action? repose) {
    if (
      _be.Api is not ICoreClientAPI capi
      || _animatable == null
      || _be.IsOverAir()
    ) {
      repose?.Invoke();
      return;
    }
    BlockEntityAnimationUtil util = _animatable.animUtil;
    Dictionary<string, ClipCarry.Held> held = ClipCarry.Hold(util);
    Build(capi, util, selectiveElements);
    repose?.Invoke();
    if (_ready && util.animator is { } animator)
      ClipCarry.Resume(util, animator, held);
  }

  private void Build(
    ICoreClientAPI capi,
    BlockEntityAnimationUtil util,
    string[]? selectiveElements
  ) {
    if (_composeElements != null)
      selectiveElements = _composeElements(selectiveElements);
    string[]? drawn =
      JointElements.Count == 0
        ? selectiveElements
        : selectiveElements ?? _be.Block.Shape.SelectiveElements;
    if (drawn == null)
      Drawn.Remove(util);
    else
      Drawn.AddOrUpdate(util, drawn);

    // Rotation is applied by the renderer, not the mesh.
    string[]? hidden = _hideElements?.Invoke();
    bool reusable =
      _texSource == null
      && _onAnimatorBuilt == null
      && util.OnAfterTesselate == null;
    var cache = MeshCache(capi);
    string meshKey = MeshKey(selectiveElements, hidden);

    MeshData meshData;
    Shape? resolvedShape;
    if (reusable && cache.TryGetValue(meshKey, out var hit)) {
      meshData = hit.Mesh;
      resolvedShape = hit.Shape;
    } else {
      meshData = Tesselate(
        util,
        selectiveElements,
        hidden,
        null,
        out resolvedShape
      );
      if (reusable && resolvedShape != null)
        cache[meshKey] = (meshData, resolvedShape);
    }

    util.InitializeAnimator(
      Key(),
      meshData,
      resolvedShape,
      new Vec3f(0, _be.Block.Shape.rotateY, 0)
    );

    // A failed shape resolve leaves animUtil.animator null.
    _ready = util.animator != null;
    if (_ready)
      _onAnimatorBuilt?.Invoke(util, meshData);

    // The renderer has read the util's drawing state; clearing earlier would hide the block until the repose.
    util.activeAnimationsByAnimCode.Clear();
    if (_ready)
      _be.GetBehavior<BEBehaviorClipActions>()?.PoseNow(capi);
  }

  private MeshData Tesselate(
    BlockEntityAnimationUtil util,
    string[]? selectiveElements,
    string[]? hidden,
    Shape? parsed,
    out Shape? resolvedShape
  ) =>
    JointElements.Count == 0
      ? util.CreateMesh(
        Key(),
        HiddenShape(hidden, parsed),
        out resolvedShape,
        _texSource?.Invoke(),
        new TesselationMetaData { SelectiveElements = selectiveElements }
      )
      : CreateMeshWithJoints(
        util,
        selectiveElements,
        hidden,
        parsed,
        out resolvedShape
      );

  // CreateMesh resolves joints from the clips alone, so the same steps run here with the joint names.
  private MeshData CreateMeshWithJoints(
    BlockEntityAnimationUtil util,
    string[]? selectiveElements,
    string[]? hidden,
    Shape? parsed,
    out Shape? resolvedShape
  ) {
    var capi = (ICoreClientAPI)_be.Api;
    Block block = _be.Block;
    ITexPositionSource texSource =
      _texSource?.Invoke() ?? capi.Tesselator.GetTextureSource(block);

    AssetLocation shapePath = ShapePath();
    Shape? shape = HiddenShape(hidden, parsed) ?? Shape.TryGet(capi, shapePath);
    if (shape == null) {
      capi.World.Logger.Error(
        "Shape for block {0} not found or errored, was supposed to be at {1}. Block animations not loaded!",
        block.Code,
        shapePath
      );
      resolvedShape = null;
      return new MeshData();
    }

    string key = Key();
    var elementsByName = shape.CollectAndResolveReferences(
      capi.World.Logger,
      key
    );
    shape.CacheInvTransforms();
    shape.ResolveAndFindJoints(
      capi.World.Logger,
      key,
      elementsByName,
      [.. JointElements]
    );

    var meta = new TesselationMetaData {
      QuantityElements = block.Shape.QuantityElements,
      SelectiveElements = selectiveElements ?? block.Shape.SelectiveElements,
      IgnoreElements = block.Shape.IgnoreElements,
      TexSource = texSource,
      WithJointIds = true,
      WithDamageEffect = true,
      TypeForLogging = key,
    };
    capi.Tesselator.TesselateShape(meta, shape, out MeshData meshData);
    util.OnAfterTesselate?.Invoke(meshData);

    resolvedShape = shape;
    return meshData;
  }

  /// <summary>Tesselates, ahead of its first visit, the mesh of every construction stage so that a
  /// stage click finds it in the cache the animator reads and builds none on the main thread. Call
  /// once after <see cref="Initialize"/>, from a client block entity's <c>Initialize</c>.</summary>
  /// <remarks>The shape is parsed once and copied per stage; the live animator, its clips and its pose
  /// are not touched. Stages whose drawn elements, after the constructor's element composer, are
  /// already cached or equal to an earlier stage's cost nothing. The hidden elements are read once, at
  /// the call. Nothing is warmed on a server, without a <see cref="BEBehaviorAnimatable"/> or a
  /// construction behavior, when the animator takes a texture source, a build hook or an after-tesselate
  /// hook (its meshes are never cached), or when the block's shape is absent. A second call restarts
  /// the first; <see cref="Dispose"/> stops it, and stages not yet tesselated stay so.</remarks>
  /// <param name="stagesPerTick">Stages tesselated at each tick, 40 ms apart; 1 or more, less is
  /// read as 1.</param>
  public void WarmStages(int stagesPerTick = 1) {
    StopWarm();
    if (
      _be.Api is not ICoreClientAPI capi
      || _animatable == null
      || _rcc == null
      || _texSource != null
      || _onAnimatorBuilt != null
      || _animatable.animUtil.OnAfterTesselate != null
    )
      return;
    var cache = MeshCache(capi);
    string[]? hidden = _hideElements?.Invoke();
    var queue = new Queue<(string Key, string[]? Elements)>();
    var queued = new HashSet<string>();
    ExConstructionStage[] stages = _rcc.Construction.Stages;
    for (int stage = 0; stage < stages.Length; stage++) {
      string[]? elements = ExRightClickConstruction.ShapeElementsThrough(
        stages,
        stage
      );
      if (_composeElements != null)
        elements = _composeElements(elements);
      string key = MeshKey(elements, hidden);
      if (!cache.ContainsKey(key) && queued.Add(key))
        queue.Enqueue((key, elements));
    }
    if (queue.Count == 0)
      return;
    Shape? parsed = Shape.TryGet(capi, ShapePath());
    if (parsed == null)
      return;

    int perTick = Math.Max(1, stagesPerTick);
    _warmListener = capi.Event.RegisterGameTickListener(
      _ => {
        for (int i = 0; i < perTick && queue.Count > 0;) {
          var (key, elements) = queue.Dequeue();
          if (cache.ContainsKey(key))
            continue;
          i++;
          MeshData mesh = Tesselate(
            _animatable.animUtil,
            elements,
            hidden,
            parsed,
            out Shape? resolved
          );
          if (resolved != null)
            cache[key] = (mesh, resolved);
        }
        if (queue.Count == 0)
          StopWarm();
      },
      WarmIntervalMs
    );
  }

  private void StopWarm() {
    if (_warmListener == 0)
      return;
    (_be.Api as ICoreClientAPI)?.Event.UnregisterGameTickListener(
      _warmListener
    );
    _warmListener = 0;
  }

  /// <summary>The element paths the mesh of <paramref name="util"/>'s animator was last tesselated with, as
  /// <c>selectiveElements</c> reads them; null when it holds the whole shape or no constructed animator built
  /// it.</summary>
  internal static string[]? DrawnBy(BlockEntityAnimationUtil util) =>
    Drawn.TryGetValue(util, out string[]? drawn) ? drawn : null;

  private string Key() => _cacheKey?.Invoke() ?? AnimatorKeys.Of(_be.Block);

  /// <summary>Runs <paramref name="pose"/> against the animation utility only on a client with a
  /// live animator. A no-op otherwise.</summary>
  public void Pose(Action<BlockEntityAnimationUtil> pose) {
    if (_be.Api is not ICoreClientAPI || _animatable == null || !_ready)
      return;
    pose(_animatable.animUtil);
  }

  /// <summary>Unsubscribes from construction-stage events and stops a running <see cref="WarmStages"/>. Call from both <c>OnBlockRemoved</c> and
  /// <c>OnBlockUnloaded</c>.</summary>
  public void Dispose() {
    StopWarm();
    if (_rcc != null)
      _rcc.OnShapeChanged -= OnShapeChanged;
  }
}
