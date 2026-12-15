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
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;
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
    world.RegisterClass("test-axle", typeof(AxleAtAngle));
    world.RegisterClass("test-axle-offset", typeof(AxleOffset));
    world.RegisterClass("test-axle-unreversed", typeof(AxleUnreversed));
    world.RegisterClass("test-axle-reversed", typeof(AxleReversed));
    world.RegisterClass("test-axle-across", typeof(AxleAcross));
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

  #region Vanilla network

  private static BlockLaws.Law RunAxle(string entityClass)
  {
    ExBlockDef def = ExBlockDef
      .Create("jointed", entityClass)
      .Shape("jointed:axle")
      .EntityClass(entityClass)
      .EntityBehavior("Animatable");
    using TestWorld world = BlockLaws.Stand([def], Exlib, Prepare);
    return DriveLaw.Run(world, "jointed");
  }

  // Fails when the law skips a block drawn from a vanilla network, or judges its shaft against a turn other than
  // the device's AngleRad about its AxisSign.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_shaft_drawn_at_its_devices_angle_is_a_case_and_passes()
  {
    BlockLaws.Law law = RunAxle("test-axle");

    Assert.Empty(law.Findings);
    Assert.Equal(1, law.Blocks);
    Assert.Equal(1, law.Cases);
  }

  // Fails when the law drops a shaft that turns off the axle vanilla draws by a constant.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_shaft_drawn_at_a_constant_offset_is_a_finding()
  {
    BlockLaws.Law law = RunAxle("test-axle-offset");

    Assert.Contains(
      law.Findings,
      f =>
        f.StartsWith(
          "jointed:test-axle-offset draws its shaft at the east end of (0,0,0) 0.3 rad off the axle vanilla "
            + "draws there, propagating along its axis"
        )
    );
  }

  // Fails when the law does not walk the direction vanilla reverses the turn in.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_shaft_that_ignores_the_devices_reversal_is_a_finding_along_its_axis()
  {
    BlockLaws.Law law = RunAxle("test-axle-unreversed");

    Assert.Contains(
      law.Findings,
      f => f.Contains("propagating along its axis")
    );
    Assert.DoesNotContain(law.Findings, f => f.Contains("propagating against"));
  }

  // Fails when the law walks one propagation direction only.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_shaft_that_always_turns_reversed_is_a_finding_against_its_axis()
  {
    BlockLaws.Law law = RunAxle("test-axle-reversed");

    Assert.Contains(
      law.Findings,
      f => f.Contains("propagating against its axis")
    );
    Assert.DoesNotContain(law.Findings, f => f.Contains("propagating along"));
  }

  // Fails when the law passes over a device cell where no shaft turns about the device's axis.
  [Fact]
  [PlantedDefect(typeof(DriveLaw), nameof(DriveLaw.Run))]
  public void A_device_whose_axis_no_shaft_turns_about_is_a_finding()
  {
    BlockLaws.Law law = RunAxle("test-axle-across");

    Assert.Equal(
      [
        "jointed:test-axle-across draws no shaft turning about the axis at either end of (0,0,0), where "
          + "vanilla couples an axle",
      ],
      law.Findings
    );
    Assert.Equal(0, law.Cases);
  }

  /// <summary>A vanilla device on the x axis whose turn the network sets; never joins a power manager or leaves one.</summary>
  private sealed class Device : BEBehaviorMPBase
  {
    public Device(BlockEntity be, int[] axis)
      : base(be) => AxisSign = axis;

    public override void Initialize(ICoreAPI api, JsonObject properties) { }

    public override void OnBlockRemoved() { }

    public override void OnBlockUnloaded() { }

    public override float GetResistance() => 0f;

    public MechanicalNetwork? Turning => Network;
  }

  /// <summary>Draws its axle turned about x by <see cref="Turn"/> each frame.</summary>
  private abstract class Axle : BlockEntity, IRenderer
  {
    private ConstructedAnimator? _animator;

    protected Axle(int[] axis) => Behaviors.Add(new Device(this, axis));

    protected Axle()
      : this([1, 0, 0]) { }

    public double RenderOrder => 0.0;

    public int RenderRange => 24;

    protected Device Shaft => GetBehavior<Device>();

    public override void Initialize(ICoreAPI api)
    {
      base.Initialize(api);
      if (api is not ICoreClientAPI capi)
        return;
      _animator = new ConstructedAnimator(this) { JointElements = ["axle"] };
      _animator.Initialize(Hold);
      capi.Event.RegisterRenderer(this, EnumRenderStage.Before, "test-axle");
    }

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
      if (_animator?.AnimUtil?.animator?.GetPosebyName("axle") is { } axle)
        axle.degOffX = (float)(Turn() * GameMath.RAD2DEG);
    }

    /// <summary>The axle's turn about x this frame, in rad.</summary>
    protected abstract double Turn();

    public void Dispose() { }
  }

  private sealed class AxleAtAngle : Axle
  {
    protected override double Turn() => Shaft.AngleRad;
  }

  private sealed class AxleOffset : Axle
  {
    protected override double Turn() => Shaft.AngleRad + 0.3;
  }

  private sealed class AxleUnreversed : Axle
  {
    protected override double Turn() => Shaft.Turning?.AngleRad ?? 0;
  }

  private sealed class AxleReversed : Axle
  {
    protected override double Turn() => -(Shaft.Turning?.AngleRad ?? 0);
  }

  private sealed class AxleAcross : Axle
  {
    public AxleAcross()
      : base([0, 0, 1]) { }

    protected override double Turn() => Shaft.AngleRad;
  }

  #endregion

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
