using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The constructed animator on a client twin: the elements it is told to joint take a pose
/// although no clip keys them.</summary>
public class ConstructedAnimatorJointTests {
  private const float Dt = 1f / 60f;

  private static readonly string Fixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Laws",
    "Fixtures",
    "jointed"
  );

  private static readonly BlockPos Here = new(0, 64, 0);

  private static TestWorld NewWorld() =>
    new TestWorld()
      .ClientAssets("jointed", Fixtures)
      .RegisterClass("test-jointed", typeof(JointedEntity))
      .RegisterClass("test-unjointed", typeof(UnjointedEntity))
      .RegisterClass("ClipActions", typeof(BEBehaviorClipActions));

  private static ClientTwin Stand(TestWorld world, string entityClass) {
    ExBlockDef def = ExBlockDef
      .Create("jointed", entityClass)
      .Shape("jointed:beam")
      .EntityClass(entityClass)
      .EntityBehavior("ClipActions")
      .ClipAction(new ClipAction("open") { State = "open", Seconds = 1f });
    Block block = world.DefineBlock(def, DefinitionCodes.Expand(def).First());
    world.Accessor.SetBlock(block.Id, Here);
    var server = (StateEntity)world.GetBlockEntity(Here)!;
    server.Open = true;
    server.MarkDirty();
    ClientTwin twin = ClientTwin.Stand(world, server)[0];
    twin.Sync();
    twin.Frames(Dt, 5);
    return twin;
  }

  private static (int Joint, float[] Matrix) Posed(
    ClientTwin twin,
    string element,
    float deg
  ) {
    ElementPose pose = twin.Animator!.GetPosebyName(element)!;
    pose.degOffX = deg;
    twin.Frames(Dt, 2);
    int joint = pose.ForElement.JointId;
    return (
      joint,
      twin.Animator!.TransformationMatrices.Skip(16 * joint).Take(16).ToArray()
    );
  }

  // Fails when Rebuild ignores JointElements and builds the mesh with util.CreateMesh.
  [Fact]
  public void A_named_element_and_its_children_take_a_pose_no_clip_keys() {
    using var world = NewWorld();
    ClientTwin twin = Stand(world, "test-jointed");

    var (joint, rest) = Posed(twin, "arm", 0f);
    var (_, lifted) = Posed(twin, "arm", 30f);

    Assert.True(joint > 0);
    Assert.True(twin.Animator!.GetPosebyName("tip")!.ForElement.JointId > 0);
    Assert.NotEqual(rest, lifted);
  }

  [Fact]
  public void Without_joint_elements_an_unkeyed_element_has_no_joint() {
    using var world = NewWorld();
    ClientTwin twin = Stand(world, "test-unjointed");

    var (joint, _) = Posed(twin, "arm", 30f);

    Assert.Equal(0, joint);
    Assert.True(twin.Animator!.GetPosebyName("post")!.ForElement.JointId > 0);
  }

  private class StateEntity : BlockEntity {
    public bool Open { get; set; }

    public override void ToTreeAttributes(ITreeAttribute tree) {
      base.ToTreeAttributes(tree);
      tree.SetBool("open", Open);
    }

    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    ) {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      Open = tree.GetBool("open");
    }
  }

  private sealed class JointedEntity : StateEntity {
    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      if (api is ICoreClientAPI)
        new ConstructedAnimator(this) { JointElements = ["arm"] }.Initialize();
    }
  }

  private sealed class UnjointedEntity : StateEntity {
    public override void Initialize(ICoreAPI api) {
      base.Initialize(api);
      if (api is ICoreClientAPI)
        new ConstructedAnimator(this).Initialize();
    }
  }
}
