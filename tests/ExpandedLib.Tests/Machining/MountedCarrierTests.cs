#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>A mounted piece that rides its anchor's parent element as the job clip poses it, and the mount's own rotation.</summary>
public sealed class MountedCarrierTests : IDisposable
{
  private static readonly string DrawFixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Harness",
    "Fixtures",
    "draw"
  );

  private static readonly string ClipFixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Laws",
    "Fixtures",
    "cliptrace"
  );

  private static readonly BlockPos Here = new(0, 64, 0);

  private static readonly float[][] Frames =
  [
    Delta(0f, 0f, 0f),
    Delta(0.25f, 0f, 0f),
    Delta(0.5f, 0.125f, -0.375f),
  ];

  private static float[]? Pose;
  private static MachineKind Kind = null!;
  private static MachiningJobRegistry Registry = null!;

  private sealed class RideHost : BlockEntityMachineTool
  {
    protected override MachineKind? Kind => MountedCarrierTests.Kind;

    protected override MachiningJobRegistry Jobs => Registry;

    protected internal override float[]? ParentPose(string element) =>
      element == "MovableBed" ? Pose : null;
  }

  private sealed class AnimatedHost : BlockEntityMachineTool
  {
    public AnimatedHost() => Behaviors.Add(new BEBehaviorAnimatable(this));

    protected override MachineKind? Kind => MountedCarrierTests.Kind;

    protected override MachiningJobRegistry Jobs => Registry;

    public override void Initialize(ICoreAPI api)
    {
      base.Initialize(api);
      if (api.Side != EnumAppSide.Client)
        return;
      BlockEntityAnimationUtil util =
        GetBehavior<BEBehaviorAnimatable>()!.animUtil;
      util.InitializeAnimator("machinetool-ride");
      util.StartAnimation(
        new AnimationMetaData
        {
          Code = "open",
          Animation = "open",
          AnimationSpeed = 1f,
          EaseInSpeed = 6000f,
          EaseOutSpeed = 6000f,
        }
      );
    }
  }

  private readonly TestWorld _w;
  private readonly Item _blank;

  public MountedCarrierTests()
  {
    TestLang.Init();
    _w = new TestWorld()
      .ClientAssets("drawfix", DrawFixtures)
      .ClientAssets("cliptrace", ClipFixtures);
    _w.ClientTesselates = true;
    _w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    _blank = _w.RegisterItem("drawfix:blank");
    _blank.Shape = new CompositeShape
    {
      Base = new AssetLocation("drawfix:oneface"),
    };
    Pose = null;
    Kind = KindWith(Bed(), new MachineMount("drawfix:blank", "bed"));
    Registry = new MachiningJobRegistry();
    Registry.Contribute(
      MachiningTestData.Set(
        MachiningTestData.Job(
          "turn",
          "drawfix:blank",
          "drawfix:turned",
          material: "castiron"
        )
      )
    );
  }

  public void Dispose() => _w.Dispose();

  private static float[] Delta(float x, float y, float z)
  {
    float[] m = Mat4f.Create();
    Mat4f.Translate(m, m, x, y, z);
    return m;
  }

  private static MachineAnchor Bed() =>
    new("bed", new Vector3(6f, 10f, 12f), Vector3.Zero, 1f)
    {
      Parent = "MovableBed",
    };

  private static MachineKind KindWith(
    MachineAnchor anchor,
    params MachineMount[] mounts
  ) =>
    new(
      "drawfix:shaper",
      10f,
      0f,
      [anchor],
      [
        new MachineKindStep(
          "turn",
          CutMotion.Rotary,
          822f,
          "cutter",
          "bed",
          null
        ),
      ],
      MachineFeed.Held,
      mounts,
      null
    );

  private RideHost Stand()
  {
    var block = TestBlocks.Configure(new Block(), "drawfix:shaper", 9301);
    block.DrawType = EnumDrawType.JSON;
    block.Shape = new CompositeShape
    {
      Base = new AssetLocation("drawfix:oneface"),
    };
    var host = new RideHost();
    _w.Place(Here, block, host);
    _w.Initialize(host);
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _blank
    );
    return host;
  }

  private static float[] Placed(RideHost host)
  {
    var draw = host.MountedDraw()!.Value;
    return MountedPieceRenderer.Placement(
      host,
      draw.Anchor,
      new Vec3f(),
      draw.Spindle,
      0f,
      draw.Turn
    );
  }

  // Fails when Placement drops the parent's pose, so the piece stays at the anchor's rest place at every clip frame.
  [Fact]
  public void The_piece_follows_its_carrier_at_three_clip_frames()
  {
    RideHost host = Stand();
    Pose = Frames[0];
    float[] rest = Placed(host);

    foreach (float[] frame in Frames.Skip(1))
    {
      Pose = frame;
      float[] placed = Placed(host);

      Assert.Equal(rest[12] + frame[12], placed[12], 4);
      Assert.Equal(rest[13] + frame[13], placed[13], 4);
      Assert.Equal(rest[14] + frame[14], placed[14], 4);
    }
  }

  private static float[] Apply(float[] m, Vector3 p) =>
    [
      m[0] * p.X + m[4] * p.Y + m[8] * p.Z + m[12],
      m[1] * p.X + m[5] * p.Y + m[9] * p.Z + m[13],
      m[2] * p.X + m[6] * p.Y + m[10] * p.Z + m[14],
    ];

  private static Vector3 Turn(Vector3 p, Vector3 axis, float degrees) =>
    Vector3.Transform(
      p,
      Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f)
    );

  private static Vector3 TurnAll(Vector3 p, Vector3 degrees)
  {
    p = Turn(p, Vector3.UnitZ, degrees.Z);
    p = Turn(p, Vector3.UnitY, degrees.Y);
    return Turn(p, Vector3.UnitX, degrees.X);
  }

  // Fails when Compose multiplies the parent pose before the block rotation, after the anchor's placement, or on the
  // wrong side of the spindle turn: the pose moves a point of the element at rest, the block turns the result.
  [Fact]
  public void The_parent_pose_sits_between_the_block_rotation_and_the_spindle_turn()
  {
    MachineAnchor anchor = Bed() with
    {
      Rotation = new Vector3(0f, 30f, 0f),
      Scale = 0.5f,
    };
    var blockTurn = new Vec3f(0f, 90f, 0f);
    var mountTurn = new Vector3(0f, 90f, 0f);
    var spindle = new MachineSpindle(EnumAxis.Z, new Vector3(8f, 8f, 0f), 0f);
    const float angle = 0.6f;
    float[] pose = Mat4f.Create();
    Mat4f.Translate(pose, pose, 0.25f, 0f, 0f);
    Mat4f.RotateY(pose, pose, 90f * MathF.PI / 180f);

    float[] m = MachineAnchors.Compose(
      anchor,
      blockTurn,
      spindle,
      angle,
      pose,
      mountTurn
    );

    foreach (
      Vector3 mesh in new[]
      {
        new Vector3(0.5f, 0.5f, 0.5f),
        new Vector3(1f, 0.5f, 0f),
        new Vector3(0.25f, 0.75f, 0.5f),
      }
    )
    {
      Vector3 p = (mesh - new Vector3(0.5f)) * anchor.Scale;
      p = TurnAll(p, mountTurn);
      p = TurnAll(p, anchor.Rotation);
      p += anchor.Origin / 16f;
      Vector3 through = spindle.Through / 16f;
      p = Turn(p - through, Vector3.UnitZ, angle * 180f / MathF.PI) + through;
      float[] posed = Apply(pose, p);
      Vector3 inCell =
        TurnAll(
          new Vector3(posed[0], posed[1], posed[2]) - new Vector3(0.5f),
          new Vector3(blockTurn.X, blockTurn.Y, blockTurn.Z)
        ) + new Vector3(0.5f);

      Assert.Equal(inCell.X, Apply(m, mesh)[0], 4);
      Assert.Equal(inCell.Y, Apply(m, mesh)[1], 4);
      Assert.Equal(inCell.Z, Apply(m, mesh)[2], 4);
    }
  }

  // Fails when the base ParentPose returns null, so a piece sits at rest while the element its anchor names is posed.
  [Fact]
  public void The_base_parent_pose_carries_the_piece_with_a_clip_posed_element()
  {
    Kind = KindWith(
      Bed() with
      {
        Parent = "leaf",
      },
      new MachineMount("drawfix:blank", "bed")
    );
    var block = TestBlocks.Configure(new Block(), "drawfix:shaper", 9302);
    block.Shape = new CompositeShape
    {
      Base = new AssetLocation("cliptrace:door"),
    };
    var server = new AnimatedHost();
    _w.Place(Here, block, server);
    _w.Initialize(server);
    ClientTwin twin = ClientTwin.Stand(_w, server)[0];
    var host = (AnimatedHost)twin.Twin;
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _blank
    );
    var centre = new Vector3(0.5f, 0.5f, 0.5f);
    var draw = host.MountedDraw()!.Value;
    float[] at = Apply(
      MountedPieceRenderer.Placement(
        host,
        draw.Anchor,
        new Vec3f(),
        null,
        0f,
        Vector3.Zero
      ),
      centre
    );
    twin.Frames(1f / 30f, 15);

    float[] moved = Apply(
      MountedPieceRenderer.Placement(
        host,
        draw.Anchor,
        new Vec3f(),
        null,
        0f,
        Vector3.Zero
      ),
      centre
    );

    Vector3 rest = draw.Anchor.Origin / 16f;
    Assert.Equal(rest.X, at[0], 3);
    Assert.Equal(rest.Z, at[2], 3);
    Vector3 turned = Turn(rest, Vector3.UnitY, 45f);
    Assert.Equal(turned.X, moved[0], 2);
    Assert.Equal(rest.Y, moved[1], 3);
    Assert.Equal(turned.Z, moved[2], 2);
  }

  // Fails when a kind with a parented anchor and no spindle adds the piece to the chunk mesh, or does not take the renderer.
  [Fact]
  public void A_parented_anchor_adds_no_piece_to_the_chunk_mesh()
  {
    Stand();

    Assert.True(MachineToolRenderer.TakesRenderer(Kind));
    Assert.Empty(DrawnCell.Of(_w, Here).Meshes.Where(m => !m.FromBlock));
  }

  // Fails when MountedDraw takes the anchor's parent from nowhere, so a parented mount reads as rest.
  [Fact]
  public void The_mounted_draw_names_the_anchor_that_carries_the_parent()
  {
    var draw = Stand().MountedDraw()!.Value;

    Assert.Equal("MovableBed", draw.Anchor.Parent);
  }

  // Fails when the mount's rotation is dropped, or applied before the anchor's rotation instead of after.
  [Fact]
  public void A_mount_rotation_turns_the_piece_after_the_anchor_rotation()
  {
    MachineAnchor anchor = Bed() with { Rotation = new Vector3(90f, 0f, 0f) };
    float[] plain = MachineAnchors.Compose(
      anchor,
      new Vec3f(),
      null,
      0f,
      null,
      Vector3.Zero
    );
    float[] turned = MachineAnchors.Compose(
      anchor,
      new Vec3f(),
      null,
      0f,
      null,
      new Vector3(0f, 90f, 0f)
    );

    // The mesh point half a block along X from its centre lands at the anchor's origin plus Rx(90) * Ry(90) * (0.5, 0, 0).
    Assert.Equal(anchor.Origin.X / 16f, Through(turned)[0], 4);
    Assert.Equal(anchor.Origin.Y / 16f + 0.5f, Through(turned)[1], 4);
    Assert.Equal(anchor.Origin.Z / 16f, Through(turned)[2], 4);
    Assert.Equal(anchor.Origin.X / 16f + 0.5f, Through(plain)[0], 4);
  }

  private static float[] Through(float[] m) =>
    [
      m[0] + m[4] * 0.5f + m[8] * 0.5f + m[12],
      m[1] + m[5] * 0.5f + m[9] * 0.5f + m[13],
      m[2] + m[6] * 0.5f + m[10] * 0.5f + m[14],
    ];

  private static IAnimator Animator(string element, int joint, float[] matrices)
  {
    var animator = Substitute.For<IAnimator>();
    animator.Matrices.Returns(matrices);
    animator
      .GetPosebyName(element)
      .Returns(
        new ElementPose
        {
          ForElement = new ShapeElement { Name = element, JointId = joint },
        }
      );
    return animator;
  }

  // Fails when the slice is taken from the wrong joint, or an element with no joint is not identity, or an unknown element is not null.
  [Fact]
  public void An_elements_delta_is_its_joints_slice_of_the_animators_matrices()
  {
    float[] all = [.. Enumerable.Range(0, 48).Select(i => (float)i)];

    float[]? joint = MachineToolRenderer.ElementDelta(
      Animator("MovableBed", 2, all),
      "MovableBed"
    );
    float[]? none = MachineToolRenderer.ElementDelta(
      Animator("MovableBed", 0, all),
      "MovableBed"
    );

    Assert.Equal(all[32..48], joint);
    Assert.Equal(Mat4f.Create(), none);
    Assert.Null(
      MachineToolRenderer.ElementDelta(Animator("MovableBed", 2, all), "Other")
    );
    Assert.Null(
      MachineToolRenderer.ElementDelta(
        Animator("MovableBed", 3, all),
        "MovableBed"
      )
    );
  }

  private const string Loaded = """
    { "schema": 1, "kinds": [ { "code": "test:m", "ratedSpeed": 4,
      "anchors": { "bed": { "origin": [1, 2, 3], "parent": "MovableBed" },
                   "fixed": { "origin": [1, 2, 3] } },
      "mounts": { "test:rod": { "anchor": "bed", "rotation": [0, 90, 0] },
                  "test:bar": "fixed" },
      "steps": { "turn": { "motion": "rotary", "power": 1, "tooling": "cutter" } } } ] }
    """;

  // Fails when the loader drops an anchor's parent or a mount's rotation, or reads them off the wrong entry.
  [Fact]
  public void The_loader_reads_the_anchor_parent_and_the_mount_rotation()
  {
    var registry = new MachineKindRegistry();

    var errors = MachineKindLoader.Load(
      [("test:config/machinekinds/f.json", Loaded)],
      registry
    );

    Assert.Empty(errors);
    Assert.True(registry.TryGet("test:m", out MachineKind? kind));
    Assert.Equal(
      "MovableBed",
      kind!.Anchors.Single(a => a.Name == "bed").Parent
    );
    Assert.Null(kind.Anchors.Single(a => a.Name == "fixed").Parent);
    Assert.Equal(
      new Vector3(0f, 90f, 0f),
      kind.Mounts.Single(m => m.Item == "test:rod").Rotation
    );
    Assert.Equal(
      Vector3.Zero,
      kind.Mounts.Single(m => m.Item == "test:bar").Rotation
    );
  }

  // Fails when a mount rotation that is not three numbers is read as zero without a message.
  [Fact]
  public void A_mount_rotation_that_is_not_a_vector_is_logged()
  {
    var registry = new MachineKindRegistry();

    var errors = MachineKindLoader.Load(
      [
        (
          "test:config/machinekinds/f.json",
          Loaded.Replace("[0, 90, 0]", "\"left\"")
        ),
      ],
      registry
    );

    Assert.Contains("rotation", Assert.Single(errors));
  }

  // Fails when two mounts that differ only in rotation compare the same.
  [Fact]
  public void Mounts_that_differ_only_in_rotation_are_not_equal()
  {
    var a = new MachineMount("test:rod", "bed");

    Assert.NotEqual(a, a with { Rotation = new Vector3(0f, 90f, 0f) });
  }
}
#endif
