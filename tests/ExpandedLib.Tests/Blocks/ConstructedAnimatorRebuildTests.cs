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
/// except the ones the entity's pose starts after it.</summary>
public class ConstructedAnimatorRebuildTests {
  private static readonly string Fixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Laws",
    "Fixtures",
    "cliptrace"
  );

  private static readonly BlockPos Here = new(0, 64, 0);

  private static TestWorld NewWorld() =>
    new TestWorld()
      .ClientAssets("cliptrace", Fixtures)
      .RegisterClass("test-reposed", typeof(ReposedEntity))
      .RegisterClass("test-toggled", typeof(ToggledEntity))
      .RegisterClass("Animatable", typeof(BEBehaviorAnimatable));

  private static (ClipEntity Server, ClientTwin Twin) Stand(
    TestWorld world,
    string entityClass
  ) {
    ExBlockDef def = ExBlockDef
      .Create("cliptrace", entityClass)
      .Shape("cliptrace:gatedoor")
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

  private abstract class ClipEntity : BlockEntity {
    public string Clip { get; set; } = "";

    protected abstract void Changed();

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
        Changed();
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

    protected override void Changed() => _animator?.Refresh();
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

    protected override void Changed() {
      _toggle?.Rebuild();
      Repose();
    }
  }
}
