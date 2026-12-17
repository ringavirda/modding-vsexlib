#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <c>motion</c> bursts of the play recorder: what a right click and a mark sample of the looked-at
/// block over two seconds, the pictures taken in the burst, and the one observation each click makes.</summary>
public sealed class RecorderMotionTests : IDisposable
{
  private static readonly BlockPos At = new(102, 63, 201);
  private static readonly BlockPos Cell = new(103, 63, 201);

  private static readonly string Fixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Laws",
    "Fixtures",
    "cliptrace"
  );

  internal sealed class SlowDoor : BlockEntity
  {
    public float Speed = 0.2f;
    public bool Still;

    public SlowDoor() => Behaviors.Add(new BEBehaviorAnimatable(this));

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
      base.ToTreeAttributes(tree);
      tree.SetFloat("speed", Speed);
      tree.SetBool("still", Still);
    }

    public override void FromTreeAttributes(
      ITreeAttribute tree,
      IWorldAccessor worldAccessForResolve
    )
    {
      base.FromTreeAttributes(tree, worldAccessForResolve);
      Speed = tree.GetFloat("speed", 0.2f);
      Still = tree.GetBool("still");
    }

    public override void Initialize(ICoreAPI api)
    {
      base.Initialize(api);
      if (api.Side != EnumAppSide.Client)
        return;
      var util = GetBehavior<BEBehaviorAnimatable>()!.animUtil;
      util.InitializeAnimator("cliptrace-door");
      if (Still)
        return;
      util.StartAnimation(
        new AnimationMetaData
        {
          Code = "open",
          Animation = "open",
          AnimationSpeed = Speed,
          EaseInSpeed = 6000f,
          EaseOutSpeed = 6000f,
        }
      );
    }
  }

  private sealed class PlainDoor : BlockEntity;

  private sealed class StubSession(
    System.Func<BlockPos, BlockPos?> at,
    string pose
  ) : IRecordingSession
  {
    public BlockPos? AnimatedAt(BlockPos looked) => at(looked);

    public void PoseAt(BlockPos pos, JObject into) => into["stub"] = pose;

    public void Dispose() { }
  }

  private sealed class StubProvider(IRecordingSession session)
    : IRecordingEntryProvider
  {
    public IRecordingSession? Begin(ICoreAPI api, IRecordingSink sink) =>
      api.Side == EnumAppSide.Client ? session : null;
  }

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private ClientTwin Door(BlockPos at, bool still = false) =>
    StandDoor(_rig, at, 0.2f, still);

  /// <summary>A door whose open clip plays at <paramref name="speed"/> from the first frame, stood on the rig's
  /// client at <paramref name="at"/>.</summary>
  internal static ClientTwin StandDoor(
    RecorderRig rig,
    BlockPos at,
    float speed = 0.2f,
    bool still = false
  )
  {
    TestWorld world = rig.World.ClientAssets("cliptrace", Fixtures);
    var block = TestBlocks.Configure(new Block(), "cliptrace:door", 9001);
    block.Shape = new CompositeShape
    {
      Base = new AssetLocation("cliptrace:door"),
    };
    var door = new SlowDoor { Speed = speed, Still = still };
    world.Place(at, block, door);
    world.Initialize(door);
    ClientTwin twin = ClientTwin.Stand(world, door)[0];
    twin.Frames(1f / 30f, 1);
    return twin;
  }

  private void Start()
  {
    _rig.StartClient();
    _rig.System.Start("all", false);
  }

  internal static void Run(RecorderRig rig, ClientTwin twin, int passes)
  {
    for (int i = 0; i < passes; i++)
    {
      rig.Pass();
      twin.Frames(1f / 30f, 3);
    }
  }

  private void Run(ClientTwin? twin, int passes)
  {
    for (int i = 0; i < passes; i++)
    {
      _rig.Pass();
      twin?.Frames(1f / 30f, 3);
    }
  }

  private JObject[] Entries(string kind)
  {
    _rig.System.Stop();
    return RecordingReader
      .Read(Assert.Single(_rig.Zips()))
      .Doc.Entries.Where(e => (string?)e["kind"] == kind)
      .ToArray();
  }

  [Fact]
  public void A_right_click_on_a_moving_clip_writes_samples_across_two_seconds()
  {
    ClientTwin twin = Door(At);
    Start();

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    JObject[] motion = Entries("motion");
    Assert.Equal(0, (long)motion[0]["at"]!);
    Assert.True((long)motion[^1]["at"]! >= 2000);
    float[] frames = motion
      .Select(m => (float)m["clips"]![0]!["frame"]!)
      .ToArray();
    Assert.Equal(frames.OrderBy(f => f), frames);
    Assert.True(frames[^1] > frames[0] + 5f);
    Assert.Equal("open", (string?)motion[0]["clips"]![0]!["code"]);
    Assert.Equal(new[] { 102, 63, 201 }, motion[0]["abs"]!.Select(v => (int)v));
    Assert.Equal("cliptrace:door", (string?)motion[0]["block"]);
  }

  [Fact]
  public void A_sample_that_does_not_change_writes_once()
  {
    ClientTwin twin = Door(At, still: true);
    Start();

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    JObject only = Assert.Single(Entries("motion"));
    Assert.Empty((JArray)only["clips"]!);
  }

  [Fact]
  public void A_block_with_no_animator_starts_no_burst()
  {
    _rig.Put(At, "game:soil-medium", 70);
    ClientTwin elsewhere = Door(Cell);
    Start();

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(elsewhere, 25);

    _rig.System.Stop();
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    Assert.DoesNotContain(doc.Entries, e => (string?)e["kind"] == "motion");
    Assert.Single(doc.Entries, e => (string?)e["kind"] == "shot");
  }

  [Fact]
  public void A_left_click_starts_no_burst()
  {
    ClientTwin twin = Door(At);
    Start();

    _rig.ClientClick(At);
    _rig.RunCallbacks();
    Run(twin, 25);

    Assert.Empty(Entries("motion"));
  }

  [Fact]
  public void A_new_click_ends_the_running_burst_and_starts_its_own()
  {
    ClientTwin twin = Door(At);
    Start();
    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 5);
    long second = _rig.World.ClientApi.World.ElapsedMilliseconds;

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    JObject[] motion = Entries("motion");
    Assert.DoesNotContain(
      motion,
      m => (int)m["burst"]! == 1 && (long)m["t"]! > second
    );
    Assert.Contains(motion, m => (int)m["burst"]! == 2 && (long)m["at"]! == 0);
  }

  [Fact]
  public void A_burst_takes_four_pictures()
  {
    ClientTwin twin = Door(At);
    Start();

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    JObject[] shots = Entries("shot");
    Assert.Equal(4, shots.Length);
    Assert.Equal(3, shots.Count(s => (int?)s["burst"] == 1));
  }

  [Fact]
  public void The_burst_shot_cap_holds()
  {
    ClientTwin twin = Door(At);
    Start();
    _rig.System.ClientHalf!.BurstShotCap = 1;

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    JObject[] shots = Entries("shot");
    Assert.Equal(1, shots.Count(s => s["burst"] != null));
  }

  [Fact]
  public void The_burst_shot_cap_is_noted_once()
  {
    ClientTwin twin = Door(At);
    Start();
    _rig.System.ClientHalf!.BurstShotCap = 1;

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    Assert.Single(Entries("motion"), m => (bool?)m["shotsCapped"] == true);
  }

  [Fact]
  public void A_mark_starts_a_burst()
  {
    ClientTwin twin = Door(At);
    Start();
    _rig.World.ClientApi.World.Player.CurrentBlockSelection.Returns(
      RecorderRig.Sel(At)
    );

    _rig.System.Mark("look");
    Run(twin, 25);

    JObject[] motion = Entries("motion");
    Assert.Equal(0, (long)motion[0]["at"]!);
    Assert.True((long)motion[^1]["at"]! >= 2000);
  }

  [Fact]
  public void A_cell_samples_the_block_a_session_names()
  {
    ClientTwin twin = Door(At);
    RecordingProviders.Add(
      _rig.World.ClientApi,
      new StubProvider(new StubSession(l => l.Equals(Cell) ? At : null, "x"))
    );
    Start();

    _rig.ClientClick(Cell, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 5);

    JObject first = Entries("motion")[0];
    Assert.Equal(new[] { 102, 63, 201 }, first["abs"]!.Select(v => (int)v));
  }

  [Fact]
  public void The_session_pose_reaches_the_entry()
  {
    ClientTwin twin = Door(At);
    RecordingProviders.Add(
      _rig.World.ClientApi,
      new StubProvider(new StubSession(_ => null, "held"))
    );
    Start();

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 3);

    Assert.Equal("held", (string?)Entries("motion")[0]["pose"]!["stub"]);
  }

  [Fact]
  public void A_doubled_mouse_release_makes_one_observation_and_one_burst()
  {
    ClientTwin twin = Door(At);
    Start();

    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.ClientClick(At, EnumMouseButton.Right);
    _rig.RunCallbacks();
    Run(twin, 25);

    _rig.System.Stop();
    var (doc, _) = RecordingReader.Read(Assert.Single(_rig.Zips()));
    Assert.Single(doc.Entries, e => (string?)e["kind"] == "shown");
    Assert.Equal(4, doc.Entries.Count(e => (string?)e["kind"] == "shot"));
    Assert.All(
      doc.Entries.Where(e => (string?)e["kind"] == "motion"),
      m => Assert.Equal(1, (int)m["burst"]!)
    );
  }

  [Fact]
  public void The_exlib_session_names_the_principal_of_a_filler_cell()
  {
    var filler = new ExpandedLib.Structures.BlockEntityStructureFiller
    {
      Principal = At,
    };
    _rig.World.ClientApi.World.BlockAccessor.GetBlockEntity(Cell)
      .Returns(filler);
    using var session = new ExlibRecordingSession(
      _rig.World.ClientApi,
      Substitute.For<IRecordingSink>()
    );

    Assert.Equal(At, session.AnimatedAt(Cell));
    Assert.Null(session.AnimatedAt(At));
  }

  [Fact]
  public void The_exlib_session_reports_clip_actions_and_control_states()
  {
    using var world = new TestWorld()
      .ClientAssets("cliptrace", Fixtures)
      .RegisterClass("plain-door", typeof(PlainDoor))
      .RegisterClass("ClipActions", typeof(BEBehaviorClipActions));
    var def = ExpandedLib
      .Definitions.ExBlockDef.Create("cliptrace", "controlled")
      .Shape("cliptrace:door")
      .EntityClass("plain-door")
      .EntityBehavior("ClipActions");
    Block block = world.DefineBlock(def, DefinitionCodes.Expand(def).First());
    block.Attributes = new JsonObject(
      new JObject
      {
        ["controls"] = JArray.Parse("[{\"id\":\"handle\",\"kind\":\"knob\"}]"),
      }
    );
    world.Accessor.SetBlock(block.Id, At);
    var door = world.GetBlockEntity(At)!;
    var twin = ClientTwin.Stand(world, door)[0];
    var actions = twin.Twin.GetBehavior<BEBehaviorClipActions>()!;
    twin.Frames(1f / 30f, 1);
    actions.Play("open");
    actions.SetTarget("lever", 0.5f);
    world.ClientApi.World.BlockAccessor.GetBlock(At).Returns(block);
    using var session = new ExlibRecordingSession(
      world.ClientApi,
      Substitute.For<IRecordingSink>()
    );
    var into = new JObject();

    session.PoseAt(At, into);

    JArray rows = (JArray)into["clipActions"]!;
    Assert.Equal(2, rows.Count);
    Assert.Equal("open", (string?)rows[0]["clip"]);
    Assert.Equal("Play", (string?)rows[0]["pose"]);
    Assert.Equal("Frame", (string?)rows[1]["pose"]);
    Assert.Equal(0.5f, (float)rows[1]["target"]!);
    Assert.Equal("Shown", (string?)into["controls"]!["handle"]);
  }
}
#endif
