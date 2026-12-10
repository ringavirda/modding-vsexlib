using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The constructed and toggle animators on a client twin: a rebuild leaves no clip running
/// except the ones the entity's pose starts after it, and those go on from where they were.</summary>
public class ConstructedAnimatorRebuildTests {
  private static readonly string Fixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Laws",
    "Fixtures",
    "cliptrace"
  );

  private const float Dt = 1f / 60f;

  private static readonly BlockPos Here = new(0, 64, 0);

  private static TestWorld NewWorld() =>
    new TestWorld()
      .ClientAssets("cliptrace", Fixtures)
      .RegisterClass("test-reposed", typeof(ReposedEntity))
      .RegisterClass("test-toggled", typeof(ToggledEntity))
      .RegisterClass("Animatable", typeof(BEBehaviorAnimatable));

  private static (ClipEntity Server, ClientTwin Twin) Stand(
    TestWorld world,
    string entityClass,
    string shape = "gatedoor"
  ) {
    ExBlockDef def = ExBlockDef
      .Create("cliptrace", entityClass)
      .Shape("cliptrace:" + shape)
      .EntityClass(entityClass)
      .EntityBehavior("Animatable");
    Block block = world.DefineBlock(def, DefinitionCodes.Expand(def).First());
    world.Accessor.SetBlock(block.Id, Here);
    var server = (ClipEntity)world.GetBlockEntity(Here)!;
    return (server, ClientTwin.Stand(world, server)[0]);
  }

  private static string[] Running(ClientTwin twin) =>
    twin
      .Twin.GetBehavior<BEBehaviorAnimatable>()!
      .animUtil.activeAnimationsByAnimCode.Keys.Order()
      .ToArray();

  private static void Play(ClipEntity server, ClientTwin twin, string clip) {
    server.Clip = clip;
    server.MarkDirty();
    Assert.True(twin.Sync());
  }

  // Fails when Rebuild keeps the util's running clips: the clip the earlier pose started stays beside the new one.
  [Fact]
  public void A_rebuild_leaves_only_the_clips_the_pose_starts() {
    using var world = NewWorld();
    var (server, twin) = Stand(world, "test-reposed");

    Play(server, twin, "open");
    Assert.Equal(["open"], Running(twin));

    Play(server, twin, "closed");
    Assert.Equal(["closed"], Running(twin));
  }

  // Fails when ToggleAnimator.Rebuild keeps the util's running clips: the clip the earlier pose started stays beside the new one.
  [Fact]
  public void A_toggle_rebuild_leaves_only_the_clips_the_pose_starts() {
    using var world = NewWorld();
    var (server, twin) = Stand(world, "test-toggled");

    Play(server, twin, "open");
    Assert.Equal(["open"], Running(twin));

    Play(server, twin, "closed");
    Assert.Equal(["closed"], Running(twin));
  }

  // Fails when a rebuild starts a running clip again from frame 0 at no weight, or leaves the new animator
  // unposed until its first frame: either way the next frame draws the rest pose.
  [Theory]
  [InlineData("test-reposed")]
  [InlineData("test-toggled")]
  public void A_rebuild_mid_clip_draws_the_same_pose_and_goes_on_from_its_frame(
    string entityClass
  ) {
    using var world = NewWorld();
    var (server, twin) = Stand(world, entityClass, "fan");
    Play(server, twin, "spin");
    twin.Frames(Dt, 40);
    AnimatorBase before = twin.Animator!;
    RunningAnimation was = before.GetAnimationState("spin")!;
    float frame = was.CurrentFrame;
    float easing = was.EasingFactor;
    float[] drawn = (float[])before.Matrices.Clone();
    Assert.InRange(frame, 10f, 30f);

    ((ClipEntity)twin.Twin).Redraw();

    Assert.NotSame(before, twin.Animator);
    RunningAnimation now = twin.Animator!.GetAnimationState("spin")!;
    Assert.True(now.Active);
    Assert.Equal(frame, now.CurrentFrame, 0.001f);
    Assert.Equal(easing, now.EasingFactor, 0.001f);
    float[] next = twin.Animator.Matrices;
    Assert.Equal(drawn.Length, next.Length);
    for (int i = 0; i < drawn.Length; i++)
      Assert.Equal(drawn[i], next[i], 0.001f);
    twin.Frames(Dt, 1);
    Assert.InRange(now.CurrentFrame, frame + 0.1f, frame + 1f);
  }

  // Fails when a rebuild tesselates the shape again for a drawn set it has already built: the count grows per Refresh.
  [Fact]
  public void A_rebuild_of_a_drawn_set_already_built_reuses_its_mesh() {
    using var world = NewWorld();
    var (_, twin) = Stand(world, "test-reposed", "fan");
    var entity = (ReposedEntity)twin.Twin;
    Assert.Equal(1, ConstructedAnimator.CachedMeshes(twin.Twin.Api));

    entity.Redraw();
    entity.Redraw();
    Assert.Equal(1, ConstructedAnimator.CachedMeshes(twin.Twin.Api));
    Assert.NotNull(twin.Animator);
  }

  // Fails when the cache ignores the drawn elements: the narrowed set would draw the whole shape's mesh.
  [Fact]
  public void A_different_drawn_set_builds_its_own_mesh() {
    using var world = NewWorld();
    var (_, twin) = Stand(world, "test-reposed", "fan");
    var entity = (ReposedEntity)twin.Twin;

    entity.Narrow(["rotor"]);
    Assert.Equal(2, ConstructedAnimator.CachedMeshes(twin.Twin.Api));
    entity.Narrow(["rotor"]);
    entity.Redraw();
    Assert.Equal(2, ConstructedAnimator.CachedMeshes(twin.Twin.Api));
  }

  private abstract class ClipEntity : BlockEntity {
    public string Clip { get; set; } = "";

    public abstract void Redraw();

    protected void Start(BlockEntityAnimationUtil util) {
      if (Clip != "")
        util.StartAnimation(
          new AnimationMetaData { Code = Clip, Animation = Clip }
        );
    }

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      tree.SetString("clip", Clip);
    }

    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    ) {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      string clip = tree.GetString("clip", "");
      if (clip == Clip)
        return;
      Clip = clip;
      if (Api is ICoreClientAPI)
        Redraw();
    }
  }

  private sealed class ReposedEntity : ClipEntity {
    private ConstructedAnimator? _animator;

    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      if (api is not ICoreClientAPI)
        return;
      _animator = new ConstructedAnimator(this);
      _animator.Initialize(Repose);
    }

    private void Repose() => _animator?.Pose(Start);

    public override void Redraw() => _animator?.Refresh();

    public void Narrow(string[] elements) => _animator?.Rebuild(elements);
  }

  private sealed class ToggledEntity : ClipEntity {
    private ToggleAnimator? _toggle;

    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      if (api is not ICoreClientAPI)
        return;
      _toggle = new ToggleAnimator(this, Build);
      _toggle.Initialize(Repose);
    }

    private void Build(BEBehaviorAnimatable animatable) {
      MeshData mesh = animatable.animUtil.CreateMesh(
        Block.Code.Path,
        null,
        out Shape resolvedShape,
        null,
        new TesselationMetaData()
      );
      animatable.animUtil.InitializeAnimator(
        Block.Code.Path,
        mesh,
        resolvedShape,
        new Vec3f(0, 0, 0)
      );
    }

    private void Repose() => _toggle?.Pose(Start);

    public override void Redraw() => _toggle?.Rebuild();
  }
}
