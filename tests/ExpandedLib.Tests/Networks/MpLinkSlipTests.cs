using System;
using System.Collections.Generic;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Friction links under speed, in rings, across seams and from saved or declared state:
/// <see cref="BEBehaviorMpBelt"/>, <see cref="BEBehaviorMpClutch"/> and <see cref="MpShaftNetwork"/>.
/// </summary>
public class MpLinkSlipTests {
  private sealed class Cell(float inertia)
    : BlockEntity,
      IMpEnergyStorage,
      IMpEnergyProducer {
    public float Drive { get; set; }

    public float Inertia => inertia;

    public float DriveTorque(float speed) => Drive;
  }

  private sealed class Host : BlockEntity;

  private sealed class FrameEntity : BlockEntity, IMpEnergyLink {
    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio { get; set; } = 1f;

    public int Sign => 1;

    public float CapNm { get; set; } = 1e9f;

    public float Efficiency => 1f;

    public bool Engaged { get; set; } = true;
  }

  private sealed class CellMember : BEBehaviorNetworkMember {
    public CellMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
    }
  }

  private sealed class LinkMember : BEBehaviorNetworkMember, INetworkMember {
    public LinkMember(BlockEntity be)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors("ws");
    }

    IReadOnlyList<byte> INetworkMember.Slots(
      IBlockAccessor world,
      BlockPos pos
    ) => [NodeKey.PortBase, NodeKey.PortBase + 1];

    IEnumerable<NodeCrossing> INetworkMember.Crossings(
      IBlockAccessor world,
      NodeKey key
    ) {
      yield return new NodeCrossing(
        key.Slot == NodeKey.PortBase ? BlockFacing.WEST : BlockFacing.SOUTH
      );
    }
  }

  private static readonly BlockPos A = new(0, 0, 0);
  private static readonly BlockPos F = new(1, 0, 0);
  private static readonly BlockPos D = new(1, 0, 1);
  private static readonly BlockPos C = new(0, 0, 1);
  private static readonly BlockPos H = new(1, 0, 2);
  private static readonly BlockPos G = new(1, 0, 3);
  private static readonly BlockPos E = new(0, 0, 2);

  private static int _ids = 9000;

  private static TestWorld NewWorld() {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    return w;
  }

  private static void Put(
    TestWorld w,
    BlockPos pos,
    BlockEntity be,
    BEBehaviorNetworkMember member
  ) {
    be.Behaviors.Add(member);
    int id = _ids++;
    w.Place(pos, TestBlocks.Configure(new Block(), $"test:slip{id}", id), be);
    w.Initialize(be);
  }

  private static MpShaftNetwork Run(TestWorld w) =>
    (MpShaftNetwork)w.NetworkAt(A)!;

  private static void Tick(TestWorld w) =>
    Run(w).OnTick(w.Accessor, 0.2f, w.Networks);

  private static float SpeedAt(TestWorld w, BlockPos pos) {
    var store = Run(w).Store;
    return store.NodeSpeed(store.IndexOf(NodeKey.Centre(pos)));
  }

  // Fails when a link over its cap at speed counts its first slip step as met and relocks, so it carries the whole demand.
  [Fact]
  public void Belt_OverCapAtSpeedKeepsSlipping() {
    var w = NewWorld();
    var a = new Cell(100f) { Drive = 600f };
    var d = new Cell(100f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var belt = new BEBehaviorMpBelt(host);
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 1);
    host.Behaviors.Add(belt);
    for (int i = 0; i < 200; i++)
      Tick(w);
    float a0 = SpeedAt(w, A);
    float d0 = SpeedAt(w, D);

    a.Drive = 1000f;
    for (int i = 0; i < 50; i++)
      Tick(w);
    float a1 = SpeedAt(w, A);
    float d1 = SpeedAt(w, D);

    Assert.True(
      a1 - d1 > 10f,
      $"before A {a0} D {d0}; after 10 s at 1000 N*m A {a1} D {d1}; a slipping belt gives D about {d0 + 31.2f}"
    );
  }

  // A 1000 N*m drive at A through a size 1 belt into D, which resists 600 N*m running plus 600 N*m standing: locked,
  // the pair stays at rest and the belt would carry the whole 1000 N*m against its 390 N*m grip.
  private static (TestWorld World, Cell Driver) Overloaded() {
    var w = NewWorld();
    var a = new Cell(100f) { Drive = 1000f };
    var d = new Anchor(600f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var belt = new BEBehaviorMpBelt(host);
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 1);
    host.Behaviors.Add(belt);
    for (int i = 0; i < 10; i++)
      Tick(w);
    return (w, a);
  }

  // Fails when the demand read is the torque the slipping belt carries (mutant: MpShaftNetwork.DemandNm returns
  // CarriedNm), 312 N*m in place of the 1000 N*m the load asked of it.
  [Fact]
  public void A_belt_over_its_grip_reads_the_demand_not_its_slip() {
    var (w, _) = Overloaded();

    Assert.Equal(312f, Run(w).CarriedNm(F), 1f);
    Assert.Equal(1000f, MpRun.DemandNm(w.Networks, F), 10f);
    Assert.Equal(0f, MpRun.DemandNm(w.Networks, A));
  }

  // Fails when a belt that meets again keeps the demand it slipped at (mutant: no _demand.Remove where a link leaves
  // _slipping in StepSplit, AdvanceLinks, TakeLines and the BuildJoints prune).
  [Fact]
  public void A_belt_that_relocks_drops_its_demand() {
    var (w, a) = Overloaded();
    a.Drive = 0f;

    for (int i = 0; i < 60; i++)
      Tick(w);

    Assert.Equal(0f, SpeedAt(w, A), 0.01f);
    Assert.Equal(0f, MpRun.DemandNm(w.Networks, F));
  }

  // Fails when a belt engaged at rest into a mismatched ring is not kept slipping once the run turns.
  [Fact]
  public void Belt_InAMismatchedRingEngagedAtRestSlips() {
    var w = NewWorld();
    var a = new Cell(100f) { Drive = 1000f };
    var c = new Cell(100f);
    var d = new Cell(100f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    Put(w, C, c, new CellMember(c, "ne"));
    var belt = new BEBehaviorMpBelt(host);
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 2);
    host.Behaviors.Add(belt);

    for (int i = 0; i < 20; i++)
      Tick(w);

    float wa = SpeedAt(w, A);
    Assert.True(
      wa < 12f,
      $"A {wa}; with no drag {1000f * 0.2f * 20 / 300f}; slipping at 312 N*m {(1000f - 312f) * 0.2f * 20 / 300f}"
    );
  }

  // Fails when a merge across a geared seam mixes the other run in at its old ratios instead of its own.
  [Fact]
  public void Merge_AcrossAGearedSeamConservesMomentum() {
    var w = NewWorld();
    var a = new Cell(1f);
    var f = new FrameEntity { Ratio = 2f };
    var d = new Cell(1f);
    var g = new Cell(100f);
    var h = new Cell(1f);
    Put(w, A, a, new CellMember(a, "e"));
    Put(w, F, f, new LinkMember(f));
    Put(w, D, d, new CellMember(d, "ns"));
    Tick(w);
    Run(w).Store.Mix(0, 1e6f, 10f);
    float w0 = SpeedAt(w, A);
    Put(w, G, g, new CellMember(g, "n"));
    ((MpShaftNetwork)w.NetworkAt(G)!).OnTick(w.Accessor, 0.2f, w.Networks);

    Put(w, H, h, new CellMember(h, "ns"));
    Tick(w);

    Assert.Equal(w0 * 1.25f / 26.5f, SpeedAt(w, A), 2);
  }

  // Fails when a slipping geared or crossed belt takes the slip torque off the input and puts it on the output without the ratio or the crossed sign.
  [Theory]
  [InlineData(1, 2, false, 5.376f, 1.248f)]
  [InlineData(1, 2, true, 5.376f, -1.248f)]
  [InlineData(2, 1, false, 4.752f, 0.624f)]
  public void Belt_GearedAndCrossedSlipTorques(
    int from,
    int to,
    bool crossed,
    float expectA,
    float expectD
  ) {
    var w = NewWorld();
    var a = new Cell(100f) { Drive = 3000f };
    var d = new Cell(100f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var belt = new BEBehaviorMpBelt(host);
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), from, to, crossed);
    host.Behaviors.Add(belt);

    Tick(w);

    Assert.Equal(expectA, SpeedAt(w, A), 2);
    Assert.Equal(expectD, SpeedAt(w, D), 2);
  }

  private sealed class Anchor(float load)
    : BlockEntity,
      IMpEnergyStorage,
      IMpEnergyConsumer {
    public float Inertia => 100f;

    public float LoadTorque(float speed) => load;

    public float StandingNm => load;
  }

  private sealed class Idle(float standingNm)
    : BlockEntity,
      IMpEnergyStorage,
      IMpEnergyConsumer {
    public float Inertia => 100f;

    public float LoadTorque(float speed) => 0f;

    public float StandingNm => standingNm;
  }

  // A driver at A, a belt of the pulley size at F, three light cells, a disengaging coupling at H and a load at G, engaged after the driver side has run for two seconds.
  private static (
    TestWorld World,
    Cell Driver,
    BEBehaviorMpOverrun Coupling
  ) Belted(int size) {
    var w = NewWorld();
    var a = new Cell(100f) { Drive = 100f };
    var belt = new Host();
    var d = new Cell(10f);
    var c = new Cell(10f);
    var e = new Cell(10f);
    var coupled = new Host();
    var g = new Idle(30f);
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, belt, new LinkMember(belt));
    Put(w, D, d, new CellMember(d, "nw"));
    Put(w, C, c, new CellMember(c, "es"));
    Put(w, E, e, new CellMember(e, "ne"));
    Put(w, H, coupled, new LinkMember(coupled));
    Put(w, G, g, new CellMember(g, "n"));
    var strap = new BEBehaviorMpBelt(belt);
    strap.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), size, size);
    belt.Behaviors.Add(strap);
    var coupling = new BEBehaviorMpOverrun(coupled);
    coupling.Connect(NodeKey.Port(H, 0), NodeKey.Port(H, 1));
    coupled.Behaviors.Add(coupling);
    coupling.Thrown = true;
    for (int i = 0; i < 10; i++)
      Tick(w);
    coupling.Thrown = false;
    return (w, a, coupling);
  }

  // Fails when the catch bound counts the belt's cap (the belt never slips), when every slipping link carries the catch (the belt carries 13.6 kN*m instead of 312 N*m), or when the belt does not relock as its sides meet.
  [Fact]
  public void A_belt_slipped_by_an_engage_relocks_when_its_sides_meet() {
    var (w, _, coupling) = Belted(1);
    bool slipped = false;
    float lowest = float.MaxValue;

    for (int i = 0; i < 40; i++) {
      Tick(w);
      slipped |= MathF.Abs(Run(w).CarriedNm(F) - 312f) < 1f;
      lowest = MathF.Min(lowest, MathF.Min(SpeedAt(w, A), SpeedAt(w, G)));
    }

    Assert.True(slipped);
    Assert.True(lowest >= -1e-3f);
    Assert.Equal(SpeedAt(w, A), SpeedAt(w, D), 0.02f * SpeedAt(w, A) + 1e-3f);
    Assert.Equal(SpeedAt(w, D), SpeedAt(w, G), 0.02f * SpeedAt(w, D) + 1e-3f);
  }

  // Fails when the cap takes the large pulley's grip, or ignores the pulley the grip is on: the grip of the smaller pulley, taken to the driving shaft.
  [Theory]
  [InlineData(1, 2, 390f)]
  [InlineData(2, 1, 780f)]
  [InlineData(2, 2, 1300f)]
  public void Belt_CapByPulleySize(int from, int to, float cap) =>
    Assert.Equal(cap, MpBeltWear.CapNm(from, to), 2);

  // Fails when the life follows the driving shaft's cap, so a belt strung from the 2 m pulley lives twice as long as one strung from the 1 m: it is the smaller-grip end's slip torque at that end's shaft (mutant: LifeJ back to SlipTorque * MpBeltRatedRadS * a day).
  [Theory]
  [InlineData(1, 2, 0.8f * 390f * 2f * 86400f)]
  [InlineData(2, 1, 0.8f * 390f * 2f * 86400f)]
  [InlineData(1, 1, 0.8f * 390f * 2f * 86400f)]
  [InlineData(2, 2, 0.8f * 1300f * 2f * 86400f)]
  public void Belt_LifeIsTheSameInEitherStringingOrder(
    int from,
    int to,
    float life
  ) {
    var part = new MpBeltWear();
    part.Fit(from, to);

    Assert.Equal(life, part.LifeJ, 1e-4f * life);
  }

  // Fails when the belt's life is taken from another torque or speed than the slip torque at the rated speed, or from another span than one in-game day.
  [Fact]
  public void Belt_WornOutAfterOneDayAtRatedSlip() {
    var w = NewWorld();
    var a = new Cell(1e6f) { Drive = 312f };
    var d = new Anchor(400f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var belt = new BEBehaviorMpBelt(host);
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 1);
    host.Behaviors.Add(belt);
    Run(w).FailureOverride = true;
    Run(w)
      .RestoreState(
        NodeKey.Centre(A),
        new MpShaftRunState(ExlibValues.MpBeltRatedRadS, 1e6f)
      );
    Tick(w);
    Tick(w);

    w.AdvanceHours(12);
    Tick(w);

    Assert.Equal(0.5f, belt.Wear, 0.02f);
    Assert.False(belt.Broken);

    w.AdvanceHours(12.5);
    Tick(w);

    Assert.True(belt.Broken);
  }

  // Fails when a clutch reloads released or its clamp restarts from nothing.
  [Fact]
  public void Clutch_SavesEngagementAndClamp() {
    var host = new Host();
    var clutch = new BEBehaviorMpClutch(host);
    clutch.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), MpShaftSize.Main);
    clutch.Engaged = true;
    clutch.Advance(1.5f, 0f, 0f);
    var tree = new TreeAttribute();
    clutch.ToTreeAttributes(tree);

    var loaded = new BEBehaviorMpClutch(new Host());
    loaded.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), MpShaftSize.Main);
    loaded.FromTreeAttributes(tree, null!);

    Assert.True(loaded.Engaged);
    Assert.Equal(clutch.Clamp, loaded.Clamp, 4);
    Assert.True(loaded.Clamp > 0f);
  }

  // Fails when a snapped belt reloads whole and snaps a second time.
  [Fact]
  public void Belt_SavesBroken() {
    var belt = new BEBehaviorMpBelt(new Host());
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 1);
    belt.Wear = 1f;
    belt.Break();
    var tree = new TreeAttribute();
    belt.ToTreeAttributes(tree);

    var loaded = new BEBehaviorMpBelt(new Host());
    loaded.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 1);
    loaded.FromTreeAttributes(tree, null!);

    Assert.True(loaded.Broken);
    Assert.False(loaded.Engaged);
  }

  // Fails when a declared clutch or belt is not fitted from its properties and its cell's ports.
  [Fact]
  public void Declared_LinksFitThemselvesFromProperties() {
    var w = NewWorld();
    var host = new Host();
    Put(w, F, host, new LinkMember(host));
    var clutch = new BEBehaviorMpClutch(host);
    var belt = new BEBehaviorMpBelt(host);

    clutch.Initialize(
      Substitute.For<ICoreAPI>(),
      new JsonObject(JToken.Parse("{\"size\":\"line\"}"))
    );
    belt.Initialize(
      Substitute.For<ICoreAPI>(),
      new JsonObject(
        JToken.Parse("{\"fromPulley\":1,\"toPulley\":2,\"crossed\":true}")
      )
    );

    clutch.Engaged = true;
    clutch.Advance(100f, 0f, 0f);
    Assert.Equal(NodeKey.Port(F, 0), clutch.From);
    Assert.Equal(NodeKey.Port(F, 1), clutch.To);
    Assert.Equal(BEBehaviorMpClutch.FullCapNm(MpShaftSize.Line), clutch.CapNm);
    Assert.Equal(NodeKey.Port(F, 1), belt.To);
    Assert.Equal(-1, belt.Sign);
    Assert.Equal(2f, belt.Ratio);
    Assert.True(belt.Engaged);
  }

  private sealed class ForeignLink : BlockEntity, IMpEnergyLink {
    public MpBeltWear Part { get; } = new();

    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio => 1f;

    public int Sign => 1;

    public float CapNm => MpBeltWear.CapNm(Part.FromSize, Part.ToSize);

    public float Efficiency => 1f;

    public bool Engaged => !Part.Broken;

    public float SlipTorque(float relativeSpeed) => Part.SlipTorque;

    public void Advance(float dt, float hours, float slipPowerW) =>
      Part.Advance(slipPowerW, hours);

    public bool WornOut => Part.WornOut;

    public void Break() => Part.Break();
  }

  private static (TestWorld World, ForeignLink Link) SlippingForeignLink() {
    var w = NewWorld();
    var a = new Cell(1e6f) { Drive = 312f };
    var d = new Anchor(400f);
    var link = new ForeignLink();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, link, new LinkMember(link));
    Put(w, D, d, new CellMember(d, "wn"));
    Run(w)
      .RestoreState(
        NodeKey.Centre(A),
        new MpShaftRunState(ExlibValues.MpBeltRatedRadS, 1e6f)
      );
    Tick(w);
    Tick(w);
    return (w, link);
  }

  // Fails when the part's Advance does not scale the slip power by the hours: half a day at the rated slip wears it by half.
  [Fact]
  public void Part_in_a_foreign_link_wears_as_the_belt() {
    var (w, link) = SlippingForeignLink();
    Run(w).FailureOverride = true;

    w.AdvanceHours(12);
    Tick(w);

    Assert.Equal(0.5f, link.Part.Wear, 0.02f);
    Assert.False(link.Part.Broken);
  }

  // Fails when a worn-out belt snaps with shaft failure off: it wears to 1 and keeps carrying.
  [Fact]
  public void Failure_off_wears_to_one_without_snapping() {
    var (w, link) = SlippingForeignLink();
    Run(w).FailureOverride = false;
    int snaps = 0;
    link.Part.Snapped += () => snaps++;

    w.AdvanceHours(30);
    Tick(w);

    Assert.Equal(1f, link.Part.Wear);
    Assert.True(link.Part.WornOut);
    Assert.False(link.Part.Broken);
    Assert.True(link.Engaged);
    Assert.Equal(0, snaps);
  }

  // Fails when the broken flag or the wear is not written, so a snapped belt reloads whole.
  [Fact]
  public void Part_saves_wear_and_broken() {
    var part = new MpBeltWear { Wear = 0.4f };
    part.Break();
    var tree = new TreeAttribute();
    part.Save(tree);

    var loaded = new MpBeltWear();
    loaded.Load(tree);

    Assert.Equal(0.4f, loaded.Wear, 4);
    Assert.True(loaded.Broken);
  }

  // Fails when a size 2 pulley reads as size 1, or a size other than 1 and 2 is taken.
  [Fact]
  public void Sizes_read_one_and_two() {
    var host = new Host();
    var belt = new BEBehaviorMpBelt(host);

    belt.Initialize(
      Substitute.For<ICoreAPI>(),
      new JsonObject(JToken.Parse("{\"fromPulley\":2,\"toPulley\":2}"))
    );

    Assert.Equal(1300f, belt.CapNm, 2);
    Assert.Equal(390f, MpBeltWear.CapNm(1, 2), 2);
    Assert.Equal(2f, MpBeltWear.PulleyDiameter(2));
    Assert.Throws<ArgumentException>(() => MpBeltWear.CapNm(3, 1));
    Assert.Throws<ArgumentException>(() => MpBeltWear.CapNm(1, 0));
  }

  // Fails when each run's anchor is seeded with drawn 1 again: the belt's producer side is then driven backward past the junction and the belt's sides are read in mixed frames, so it never relocks when they meet.
  [Fact]
  public void A_belt_slipped_by_a_catch_relocks_when_its_sides_meet() {
    using var rig = new CouplingRig(200f, 2f, 100f, 2000f, 110f);
    rig.Coupling.Thrown = true;
    rig.Tick(5);
    Assert.True(rig.Joined(CouplingRig.BeltHost));
    rig.Coupling.Thrown = false;

    bool slipped = false;
    bool pendingRelock = false;
    for (int step = 0; step < 150; step++) {
      rig.Tick();
      bool joined = rig.Joined(CouplingRig.BeltHost);
      slipped |= !joined;
      Assert.True(
        joined || !pendingRelock,
        $"step {step}: the belt's sides met a step ago and it still slips"
      );
      Assert.True(
        rig.SpeedAt(CouplingRig.Producer) >= 0f,
        $"step {step}: the producer reversed to {rig.SpeedAt(CouplingRig.Producer)}"
      );
      float side = rig.OwnSpeedAt(CouplingRig.BeltIn);
      float other = rig.OwnSpeedAt(CouplingRig.BeltOut);
      pendingRelock =
        !joined
        && MathF.Abs(side - other)
          <= 0.01f * MathF.Max(MathF.Abs(side), MathF.Abs(other));
    }

    Assert.True(slipped);
    Assert.True(rig.Joined(CouplingRig.BeltHost));
  }

  // Drives A alone to speed with the link apart, then leaves both sides free.
  private static void SpinApart(TestWorld w, Cell a, float drive) {
    a.Drive = drive;
    for (int i = 0; i < 4; i++)
      Tick(w);
    a.Drive = 0f;
  }

  private static float Gap(TestWorld w) => SpeedAt(w, A) - SpeedAt(w, D);

  // Ticks until the sides have met; the gap keeps its sign through every tick and ends within 1 % of the speed.
  private static void AssertMeetsWithoutCrossing(TestWorld w, float start) {
    Assert.NotEqual(0f, start);
    for (int i = 0; i < 40; i++) {
      Tick(w);
      float gap = Gap(w);
      Assert.True(
        gap * start >= -1e-3f * start * start,
        $"tick {i}: gap {gap} after starting at {start}"
      );
    }
    float scale = MathF.Max(MathF.Abs(SpeedAt(w, A)), MathF.Abs(SpeedAt(w, D)));
    Assert.True(MathF.Abs(Gap(w)) <= 0.01f * scale, $"gap {Gap(w)} of {scale}");
  }

  // Fails (mutation: step the full dt, skipping the split) when a belt's slip torque drives the slow side past the matched speed within one step.
  [Fact]
  public void Belt_MeetsWithoutCrossingInAStep() {
    var w = NewWorld();
    var a = new Cell(1f) { Drive = 1000f };
    var d = new Cell(1f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var belt = new BEBehaviorMpBelt(host);
    belt.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1, 1);
    host.Behaviors.Add(belt);
    for (int i = 0; i < 3; i++)
      Tick(w);
    a.Drive = 0f;

    AssertMeetsWithoutCrossing(w, Gap(w));
  }

  // Fails (mutation: step the full dt, skipping the split) when an overrunning coupling's driver passes its driven side within one step as it catches up.
  [Fact]
  public void Overrun_CatchingItsDriverMeetsWithoutCrossingInAStep() {
    var w = NewWorld();
    var a = new Cell(1f);
    var d = new Cell(1f) { Drive = 50f };
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var coupling = new BEBehaviorMpOverrun(host) { Thrown = true };
    coupling.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1));
    host.Behaviors.Add(coupling);
    for (int i = 0; i < 4; i++)
      Tick(w);
    d.Drive = 0f;
    a.Drive = 1000f;
    coupling.Thrown = false;

    AssertMeetsWithoutCrossing(w, Gap(w));
  }

  // Fails (mutation: skip MeetCatches and step the full dt, skipping the split) when a clutch thrown in with its sides apart carries the slow side past the matched speed within one step.
  [Fact]
  public void Clutch_ReEngagedApartMeetsWithoutCrossingInAStep() {
    var w = NewWorld();
    var a = new Cell(1f);
    var d = new Cell(1f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var clutch = new BEBehaviorMpClutch(host);
    clutch.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), MpShaftSize.Line);
    host.Behaviors.Add(clutch);
    SpinApart(w, a, 50f);
    clutch.Engaged = true;

    AssertMeetsWithoutCrossing(w, Gap(w));
  }

  // Fails (mutation: skip MeetCatches and step the full dt, skipping the split) when a frame station's slipping link carries the slow side past the matched speed within one step.
  [Fact]
  public void Frame_SlippingLinkMeetsWithoutCrossingInAStep() {
    var w = NewWorld();
    var a = new Cell(1f);
    var d = new Cell(1f);
    var link = new FrameEntity { Engaged = false, CapNm = 300f };
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, link, new LinkMember(link));
    Put(w, D, d, new CellMember(d, "wn"));
    SpinApart(w, a, 50f);
    link.Engaged = true;

    AssertMeetsWithoutCrossing(w, Gap(w));
  }

  private sealed class RecordingLink : BlockEntity, IMpEnergyLink {
    public bool Apart { get; set; } = true;

    public double JoulesSlipped { get; private set; }

    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio => 1f;

    public int Sign => 1;

    public float CapNm => 1e9f;

    public float Efficiency => 1f;

    public bool Engaged => !Apart;

    public float SlipTorque(float relativeSpeed) => 400f;

    public void Advance(float dt, float hours, float slipPowerW) =>
      JoulesSlipped += slipPowerW * dt;
  }

  // Fails (mutation: count a met catch's slip power at its full catch torque, dropping the _met share in AdvanceLinks) when the slip power is counted over the whole step the sides met in: two free inertias lose 0.5*I1*I2/(I1+I2)*dw^2.
  [Fact]
  public void Slip_EnergyCountsOnlyUpToTheMeetingPoint() {
    var w = NewWorld();
    var a = new Cell(1f);
    var d = new Cell(2f);
    var link = new RecordingLink();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, link, new LinkMember(link));
    Put(w, D, d, new CellMember(d, "wn"));
    SpinApart(w, a, 50f);
    float dw = SpeedAt(w, A);
    link.Apart = false;

    for (int i = 0; i < 20; i++)
      Tick(w);

    double lost = 0.5 * (1.0 * 2.0 / 3.0) * dw * dw;
    Assert.Equal(lost, link.JoulesSlipped, lost * 0.05);
  }

  private static readonly NodeKey MainKey = NodeKey.Centre(A);
  private static readonly NodeKey LineKey = NodeKey.Centre(D);

  // A main at A spun to 20 rad/s and a standing line at D, then meshed 2:1 at 100 N*m by the wheel fitted last.
  private static (TestWorld World, Cell Main, Cell Line) Meshed(
    bool lineFirst
  ) {
    var w = NewWorld();
    var main = new Cell(100f) { Drive = 1000f };
    var line = new Cell(1000f);
    if (lineFirst)
      Put(w, D, line, new CellMember(line, "n"));
    Put(w, A, main, new CellMember(main, "w"));
    if (!lineFirst)
      Put(w, D, line, new CellMember(line, "n"));
    var onMain = new BEBehaviorMpMesh(main);
    var onLine = new BEBehaviorMpMesh(line);
    main.Behaviors.Add(onMain);
    line.Behaviors.Add(onLine);
    for (int i = 0; i < 10; i++) {
      Tick(w);
      ((MpShaftNetwork)w.NetworkAt(D)!).OnTick(w.Accessor, 0.2f, w.Networks);
    }
    main.Drive = 0f;
    if (lineFirst)
      onMain.Connect(MainKey, LineKey, 16, 32, 100f, 100f, 1f);
    else
      onLine.Connect(LineKey, MainKey, 32, 16, 100f, 100f, 1f);
    return (w, main, line);
  }

  // Fails when the run's speed is read off its first group (mutant: MpShaftNetwork.FastestGroup answers 0): in one
  // of the two orders the first group is the standing line, and the turning main reads as stopped.
  [Theory]
  [InlineData(false)]
  [InlineData(true)]
  public void A_run_with_a_slipping_mesh_reads_its_turning_side(
    bool lineFirst
  ) {
    var (w, _, _) = Meshed(lineFirst);

    for (int i = 0; i < 25; i++)
      Tick(w);

    float main = SpeedAt(w, A);
    float line = SpeedAt(w, D);
    string read =
      $"main {main}, line {line}, run {Run(w).Speed}, groups {Run(w).Store.GroupCount}, group 0 {Run(w).Store.Speed(0)}";
    Assert.True(Run(w).Store.GroupCount == 2, read);
    Assert.True(main > 5f && MathF.Abs(line) < 2f, read);
    Assert.True(MathF.Abs(Run(w).Speed - main) < 1e-3f, read);
    Assert.Equal(main, Assert.IsType<MpShaftRunState>(Run(w).State).Speed, 3);
  }

  // Flywheels at A on the shaft F and at G on the shaft H, with a 2:1 mesh from F to H that slips at 100 N*m.
  private static TestWorld TwoWheels(out Cell main, bool mesh = true) {
    var w = NewWorld();
    main = new Cell(100f);
    var mainShaft = new Cell(50f);
    var lineShaft = new Cell(10f);
    var line = new Cell(1000f);
    Put(w, A, main, new CellMember(main, "e"));
    Put(w, F, mainShaft, new CellMember(mainShaft, "w"));
    Put(w, H, lineShaft, new CellMember(lineShaft, "s"));
    Put(w, G, line, new CellMember(line, "n"));
    mainShaft.Behaviors.Add(new BEBehaviorMpMesh(mainShaft));
    lineShaft.Behaviors.Add(new BEBehaviorMpMesh(lineShaft));
    if (mesh)
      MeshShafts(w);
    return w;
  }

  private static void MeshShafts(TestWorld w) =>
    w
      .Accessor.GetBlockEntity(F)
      .GetBehavior<BEBehaviorMpMesh>()!
      .Connect(
        NodeKey.Centre(F),
        NodeKey.Centre(H),
        16,
        32,
        100f,
        100f,
        1f
      );

  private static TreeAttribute SavedAt(TestWorld w, BlockPos pos) {
    var tree = new TreeAttribute();
    Assert.True(MpRun.SaveRun(w.Networks, NodeKey.Centre(pos), tree, 1f));
    return tree;
  }

  // The same four cells from the trees their flywheels saved, after one step; a null tree is a wheel that saved none.
  private static TestWorld Reloaded(TreeAttribute main, TreeAttribute? line) {
    var w = TwoWheels(out _);
    Assert.True(MpRun.TryRestoreRun(w.Networks, NodeKey.Centre(A), main));
    if (line != null)
      Assert.True(MpRun.TryRestoreRun(w.Networks, NodeKey.Centre(G), line));
    Tick(w);
    return w;
  }

  // Fails when a flywheel saves the run's speed for its own (mutant: SaveRun writes Speed), or the mesh locks on load
  // (mutant: BuildJoints without JoinRestored).
  [Fact]
  public void Wheels_on_either_side_of_a_slipping_mesh_reload_at_their_own_speeds() {
    var w = TwoWheels(out Cell driver, mesh: false);
    driver.Drive = 2000f;
    for (int i = 0; i < 10; i++)
      Tick(w);
    driver.Drive = 0f;
    MeshShafts(w);
    for (int i = 0; i < 10; i++)
      Tick(w);
    float main = SpeedAt(w, A);
    float line = SpeedAt(w, G);
    Assert.True(main > 10f && line < 0f && line > -1f, $"{main}, {line}");

    var loaded = Reloaded(SavedAt(w, A), SavedAt(w, G));

    Assert.Equal(main, SpeedAt(loaded, A), 0.3f);
    Assert.Equal(line, SpeedAt(loaded, G), 0.1f);
    Assert.Equal(main, SpeedAt(loaded, F), 0.3f);
    Assert.Equal(2, Run(loaded).Store.GroupCount);
  }

  // Fails when the shafts that save nothing drag each side by their own share before the mesh is judged, so a run saved
  // locked slips on every load (mutant: JoinRestored leaves the unsaved nodes their inertia).
  [Fact]
  public void A_run_saved_with_its_mesh_locked_reloads_locked() {
    var w = TwoWheels(out Cell driver);
    driver.Drive = 100f;
    for (int i = 0; i < 25; i++)
      Tick(w);
    Assert.Equal(1, Run(w).Store.GroupCount);
    float main = SpeedAt(w, A);
    Assert.True(main > 0.5f, $"{main}");

    var loaded = Reloaded(SavedAt(w, A), SavedAt(w, G));

    Assert.Equal(1, Run(loaded).Store.GroupCount);
    Assert.Equal(main, SpeedAt(loaded, A), 0.02f * main);
    Assert.Equal(-main / 2f, SpeedAt(loaded, G), 0.02f * main);
  }

  // Fails when a side that saved no speed counts as standing, so its mesh slips on load (mutant: JoinRestored adds no
  // link to _catching).
  [Fact]
  public void A_side_that_saved_no_speed_joins_the_saved_one_on_load() {
    var tree = new TreeAttribute();
    MpShaftSave.WriteRun(tree, new MpShaftRunState(10f, 100f));

    var loaded = Reloaded(tree, null);

    Assert.Equal(1, Run(loaded).Store.GroupCount);
    Assert.Equal(-SpeedAt(loaded, A) / 2f, SpeedAt(loaded, G), 3);
    Assert.True(SpeedAt(loaded, A) > 1f);
  }

  // Fails when the restore waiting for a node is passed over for the run's mean (mutant: SaveRun drops the _pending
  // look), so a save before the first step after a load loses each side's own speed.
  [Fact]
  public void A_save_before_the_first_step_writes_the_speed_waiting_for_the_wheel() {
    var w = TwoWheels(out _);
    Run(w).RestoreState(NodeKey.Centre(A), new MpShaftRunState(8f, 100f));
    Run(w).RestoreState(NodeKey.Centre(G), new MpShaftRunState(-1f, 1000f));

    Assert.True(MpShaftSave.TryReadRun(SavedAt(w, A), out var main));
    Assert.True(MpShaftSave.TryReadRun(SavedAt(w, G), out var line));

    Assert.Equal(8f, main.Speed, 4);
    Assert.Equal(-1f, line.Speed, 4);
  }

  // Fails when a run saved at 0 by a build that wrote its first group's speed does not start at rest, or stays there
  // under drive.
  [Fact]
  public void A_run_saved_at_rest_by_an_older_build_starts_at_rest_and_spins_up() {
    var tree = new TreeAttribute();
    MpShaftSave.WriteRun(tree, new MpShaftRunState(0f, 100f));
    var w = Reloaded(tree, tree);
    Assert.Equal(0f, SpeedAt(w, A));

    ((Cell)w.Accessor.GetBlockEntity(A)).Drive = 100f;
    for (int i = 0; i < 25; i++)
      Tick(w);

    Assert.True(SpeedAt(w, A) > 0.5f, $"{SpeedAt(w, A)}");
  }
}
