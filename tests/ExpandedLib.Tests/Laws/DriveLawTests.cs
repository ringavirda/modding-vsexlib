#if GAME_GE_1_22
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The drive law against a beam whose arm is posed from its run's angle: at the angle itself, at the
/// turns summed since the first frame, and at the angle read before the run advances in the frame.</summary>
public class DriveLawTests
{
  private static readonly string Fixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Laws",
    "Fixtures",
    "jointed"
  );

  private static readonly BlockPos Here = new(0, 64, 0);

  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly FacingLaw.State RunNamed = new(
    "with its run named",
    (_, entity) =>
      entity
        .GetBehavior<BEBehaviorTurningParts>()
        .SetRun(0, new NodeKey(entity.Pos, 0), 1f)
  );

  private static void Prepare(TestWorld world)
  {
    world.ClientAssets("jointed", Fixtures);
    world.RegisterClass("test-absolute", typeof(Absolute));
    world.RegisterClass("test-summed", typeof(Summed));
    world.RegisterClass("test-some", typeof(Some));
    world.RegisterClass("test-throws", typeof(Throws));
  }

  private static ExBlockDef Beam(string code, string entityClass) =>
    ExBlockDef
      .Create("jointed", code)
      .Shape("jointed:beam")
      .EntityClass(entityClass)
      .EntityBehavior("ClipActions");

  private static BlockLaws.Law Run(
    ExBlockDef def,
    params FacingLaw.State[] states
  )
  {
    using TestWorld world = BlockLaws.Stand([def], Exlib, Prepare);
    return DriveLaw.Run(world, "jointed", _ => states);
  }

  private static DriveLaw.Walked Walk(string entityClass)
  {
    using var world = new TestWorld()
      .ClientAssets("jointed", Fixtures)
      .RegisterClass("test-absolute", typeof(Absolute))
      .RegisterClass("test-summed", typeof(Summed))
      .RegisterClass("test-early", typeof(Early))
      .RegisterClass("ClipActions", typeof(BEBehaviorClipActions));
    MpRunAngles.For(world.ClientApi);
    ExBlockDef def = ExBlockDef
      .Create("jointed", entityClass)
      .Shape("jointed:beam")
      .EntityClass(entityClass)
      .EntityBehavior("ClipActions");
    Block block = world.DefineBlock(def, DefinitionCodes.Expand(def).First());
    world.Accessor.SetBlock(block.Id, Here);
    BlockEntity server = world.GetBlockEntity(Here)!;
    server
      .GetBehavior<BEBehaviorTurningParts>()
      .SetRun(0, new NodeKey(Here, 0), 1f);
    return DriveLaw.Judge(world, server, block.Code.ToString(), []);
  }

  // Fails when the law counts an element that moves while the run turns as idle.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void An_arm_posed_at_its_runs_angle_is_driven_and_passes()
  {
    DriveLaw.Walked walked = Walk("test-absolute");

    Assert.Contains("arm", walked.Elements);
    Assert.Empty(walked.Findings);
  }

  // Fails when the law compares the walked twin with itself.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void An_arm_posed_at_the_turns_it_has_summed_is_a_finding()
  {
    DriveLaw.Walked walked = Walk("test-summed");

    Assert.Contains("arm", walked.Elements);
    Assert.Contains(
      walked.Findings,
      f => f.StartsWith("jointed:test-summed draws arm off its run's angle")
    );
  }

  // Fails when the law compares the walked twin with itself, or StepTwinFrame fires a stage's renderers by
  // registration and not by RenderOrder.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void An_arm_posed_before_its_run_advances_is_a_finding()
  {
    DriveLaw.Walked walked = Walk("test-early");

    Assert.Contains(
      walked.Findings,
      f => f.StartsWith("jointed:test-early draws arm off its run's angle")
    );
  }

  // Fails when the law stops walking the states its caller names, or walks them with the built walk's key.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void An_arm_driven_only_in_a_state_the_caller_names_is_walked_in_it()
  {
    BlockLaws.Law law = Run(Beam("named", "test-summed"), RunNamed);

    Assert.Equal(1, law.Blocks);
    Assert.Equal(1, law.Cases);
    Assert.Contains(
      law.Findings,
      f =>
        f.StartsWith(
          "jointed:named with its run named draws arm off its run's angle"
        )
    );
  }

  // Fails when a variant whose entity carries no turning parts ends the walk of its blocktype's later variants.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_turning_variant_after_a_plain_one_is_walked()
  {
    BlockLaws.Law law = Run(
      Beam("pair", "test-some").VariantGroup("kind", "plain", "turning"),
      RunNamed
    );

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law drops the faults of a placement that throws.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_block_whose_placement_throws_is_a_finding()
  {
    BlockLaws.Law law = Run(Beam("broken", "test-throws"), RunNamed);

    Assert.Contains(law.Findings, f => f.StartsWith("jointed:broken "));
    Assert.Equal(0, law.Cases);
  }

  private abstract class Driven : BlockEntity, IRenderer
  {
    private ConstructedAnimator? _animator;

    protected Driven()
    {
      var turning = new BEBehaviorTurningParts(this);
      turning.UseParts([]);
      Behaviors.Add(turning);
    }

    public virtual double RenderOrder => 0.0;

    public int RenderRange => 24;

    protected double Angle =>
      GetBehavior<BEBehaviorTurningParts>().NodeAngleRad(0);

    public override void Initialize(ICoreAPI api)
    {
      base.Initialize(api);
      if (api is not ICoreClientAPI capi)
        return;
      _animator = new ConstructedAnimator(this) { JointElements = ["arm"] };
      _animator.Initialize(Hold);
      capi.Event.RegisterRenderer(this, EnumRenderStage.Before, "test-drive");
    }

    // The animator draws only while a clip runs; the clip stands still.
    private void Hold() =>
      _animator?.Pose(util =>
        util.StartAnimation(
          new AnimationMetaData
          {
            Animation = "open",
            Code = "open",
            AnimationSpeed = 0f,
          }.Init()
        )
      );

    public void OnRenderFrame(float dt, EnumRenderStage stage)
    {
      if (_animator?.AnimUtil?.animator?.GetPosebyName("arm") is { } arm)
        arm.degOffX = (float)(Pose() * GameMath.RAD2DEG);
    }

    /// <summary>The arm's turn this frame, in rad.</summary>
    protected abstract double Pose();

    public void Dispose() { }
  }

  private sealed class Absolute : Driven
  {
    protected override double Pose() => Angle;
  }

  private sealed class Summed : Driven
  {
    private double? _last;
    private double _turned;

    protected override double Pose()
    {
      double angle = Angle;
      if (_last is { } last)
        _turned += angle - last;
      _last = angle;
      return _turned;
    }
  }

  /// <summary>Carries no turning parts on a "plain" variant.</summary>
  private sealed class Some : Driven
  {
    public override void Initialize(ICoreAPI api)
    {
      if (api.World.BlockAccessor.GetBlock(Pos).Variant["kind"] == "plain")
        Behaviors.Remove(GetBehavior<BEBehaviorTurningParts>());
      base.Initialize(api);
    }

    protected override double Pose() => Angle;
  }

  private sealed class Throws : BlockEntity
  {
    public override void Initialize(ICoreAPI api) =>
      throw new System.InvalidOperationException("no stand");
  }

  private sealed class Early : Driven
  {
    public override double RenderOrder => MpRunAngles.AdvanceOrder - 1;

    protected override double Pose() => Angle;
  }
}
#endif
