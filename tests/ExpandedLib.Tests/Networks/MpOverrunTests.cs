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

/// <summary>The overrunning coupling of an "mpshaft" run, locking, overrunning, thrown out and slipping: <see cref="BEBehaviorMpOverrun"/> and <see cref="MpShaftNetwork"/>.</summary>
public class MpOverrunTests {
  private sealed class Cell(float inertia)
    : BlockEntity,
      IMpEnergyStorage,
      IMpEnergyProducer {
    public float Drive { get; set; }

    public float Inertia => inertia;

    public float DriveTorque(float speed) => Drive;
  }

  private sealed class Host : BlockEntity;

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

  private static readonly BlockPos Engine = new(0, 0, 4);

  private static int _ids = 4000;

  private static void Put(
    TestWorld w,
    BlockPos pos,
    BlockEntity be,
    BEBehaviorNetworkMember member
  ) {
    be.Behaviors.Add(member);
    be.Behaviors.Add(new BEBehaviorTurningParts(be));
    int id = _ids++;
    w.Place(
      pos,
      TestBlocks.Configure(new Block(), $"test:overrun{id}", id),
      be
    );
    w.Initialize(be);
  }

  /// <summary>A driver cell at A and a driven cell at D, joined through the host at F, which holds a coupling of <paramref name="sense"/> when <paramref name="coupled"/>.</summary>
  private static (
    TestWorld World,
    Cell Driver,
    Cell Driven,
    BEBehaviorMpOverrun? Coupling
  ) Line(int sense = 1, bool coupled = true) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var a = new Cell(100f);
    var d = new Cell(100f);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    BEBehaviorMpOverrun? coupling = null;
    if (coupled) {
      coupling = new BEBehaviorMpOverrun(host);
      coupling.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), sense);
      host.Behaviors.Add(coupling);
    }
    return (w, a, d, coupling);
  }

  private static MpShaftNetwork Run(TestWorld w) =>
    (MpShaftNetwork)(w.NetworkAt(A) ?? w.NetworkAt(Engine))!;

  private static void Tick(TestWorld w, int steps = 1) {
    for (int i = 0; i < steps; i++)
      Run(w).OnTick(w.Accessor, 0.2f, w.Networks);
  }

  private static float SpeedAt(TestWorld w, BlockPos pos) {
    var store = ((MpShaftNetwork)w.NetworkAt(pos)!).Store;
    return store.NodeSpeed(store.IndexOf(NodeKey.Centre(pos)));
  }

  // The speed in the sense the cell's turning parts are drawn with, its run being 1:1.
  private static float OwnSpeedAt(TestWorld w, BlockPos pos) {
    var tree = new TreeAttribute();
    w.GetBlockEntity(pos)!.ToTreeAttributes(tree);
    float drawn = ((ITreeAttribute)tree["turnRun"])
      .GetTreeAttribute("s0")
      .GetFloat("r");
    return SpeedAt(w, pos) * MathF.Sign(drawn);
  }

  // Fails when a coupling that has overrun never catches again: the driver outruns the driven run instead of turning with it.
  [Fact]
  public void Overrun_locks_when_driver_catches_up() {
    var (w, driver, driven, _) = Line();
    driven.Drive = 300f;
    Tick(w, 50);
    float drivenAlone = SpeedAt(w, D);
    float driverAlone = SpeedAt(w, A);

    driver.Drive = 2000f;
    Tick(w, 40);

    Assert.True(drivenAlone > 5f);
    Assert.True(driverAlone < drivenAlone / 2f);
    Assert.True(SpeedAt(w, A) > drivenAlone);
    Assert.Equal(SpeedAt(w, D), SpeedAt(w, A), 0.5f);
  }

  // Fails when the coupling locks while the driven run is ahead: the wheel run then turns with the engine run instead of by its own drive.
  [Fact]
  public void Overrun_carries_nothing_when_driven_ahead() {
    var (w, wheel, engine, _) = Line();
    wheel.Drive = 100f;
    engine.Drive = 600f;
    var (alone, aloneWheel, _, _) = Line(coupled: false);
    aloneWheel.Drive = 100f;

    Tick(w, 50);
    Tick(alone, 50);

    Assert.True(SpeedAt(w, D) > SpeedAt(w, A));
    Assert.Equal(SpeedAt(alone, A), SpeedAt(w, A), 0.01f);
  }

  // Fails when the thrown flag is ignored in either sense: the driven run then follows the driver.
  [Fact]
  public void Thrown_out_carries_nothing() {
    var (w, driver, _, coupling) = Line();
    coupling!.Thrown = true;
    driver.Drive = 1000f;
    var (mirrored, mirroredCoupling, mirroredDriver, mirroredDriven) = Reversed(
      -1
    );
    mirroredCoupling.Thrown = true;

    Tick(w, 30);
    Tick(mirrored, 30);

    Assert.True(SpeedAt(w, A) > 5f);
    Assert.Equal(0f, SpeedAt(w, D), 1e-3f);
    Assert.True(SpeedAt(mirrored, mirroredDriver) < -5f);
    Assert.Equal(0f, SpeedAt(mirrored, mirroredDriven), 1e-3f);
  }

  // Fails when the slip carries other than 0.8 of the 17.0 kN*m cap: the free 100 kg*m^2 side turns by torque * 0.2 s / 100 in the step.
  [Fact]
  public void Slips_at_point_eight_of_cap() {
    var (w, driver, _, _) = Line();
    driver.Drive = 40000f;

    Tick(w);

    float carriedKNm = SpeedAt(w, D) * 100f / 0.2f / 1000f;
    Assert.Equal(13.6f, carriedKNm, 0.1f);
  }

  private sealed class Strong(
    float inertia,
    float ratingNm,
    float? acrossNm = null
  ) : BlockEntity, IMpEnergyStorage, IMpEnergyProducer, IMpEnergySegment {
    public float Drive { get; set; }

    public float Inertia => inertia;

    public float DriveTorque(float speed) => Drive;

    public MpShaftSize Size => MpShaftSize.Line;

    public float RatingNm => ratingNm;

    public float RatingAcross(BlockFacing face) => acrossNm ?? ratingNm;

    public float StandingNm => 0f;

    public float StiffnessNmPerRad => 1f;

    public float Strain { get; set; }
  }

  private sealed class Geared(float ratio) : BlockEntity, IMpEnergyLink {
    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio => ratio;

    public int Sign => 1;

    public float CapNm => 1e9f;

    public float Efficiency => 1f;

    public bool Engaged => true;
  }

  private static readonly BlockPos C = new(0, 0, 1);
  private static readonly BlockPos E = new(0, 0, 2);
  private static readonly BlockPos H = new(1, 0, 2);
  private static readonly BlockPos G = new(1, 0, 3);
  private static readonly BlockPos I = new(1, 0, 4);

  // The driver at A spun up for 2 s with the coupling thrown out, then engaged for one step onto the driven body at D.
  private static (
    TestWorld World,
    Cell Driver,
    BEBehaviorMpOverrun Coupling,
    float Before
  ) Engaged(BlockEntity driven) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var a = new Cell(100f) { Drive = 100f };
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, driven, new CellMember(driven, "wn"));
    var coupling = new BEBehaviorMpOverrun(host);
    coupling.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1));
    host.Behaviors.Add(coupling);
    coupling.Thrown = true;
    Tick(w, 10);
    float before = SpeedAt(w, A);
    coupling.Thrown = false;
    Tick(w);
    return (w, a, coupling, before);
  }

  // Fails when the catch is sized to the driven run's load rather than held only under the cap and the path's
  // ratings: twice the bare run's 50 N*m standing brings its 100 kg*m^2 up by 0.1 rad/s a step, far behind the driver.
  [Fact]
  public void A_caught_coupling_brings_a_bare_driven_run_to_the_drivers_speed_within_two_steps() {
    var (w, _, coupling, before) = Engaged(new Body(100f));

    Tick(w);

    Assert.True(before > 1f);
    Assert.Equal(SpeedAt(w, A), SpeedAt(w, D), 0.01f * SpeedAt(w, A));
    Assert.False(coupling.Overrunning);
  }

  // A driver at A behind a frame of the given ratio, a coupling at H, a segment at G and a body rated 1000 with standing 50 at I.
  private static (
    TestWorld World,
    Strong Driver,
    BEBehaviorMpOverrun Coupling
  ) Bounded(float ratio, float driverRatingNm, float drivenRatingNm) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var a = new Strong(100f, driverRatingNm) { Drive = 100f };
    var frame = new Geared(ratio);
    var d = new Strong(1f, 0f);
    var c = new Strong(1f, 0f);
    var e = new Strong(1f, 0f);
    var host = new Host();
    var g = new Strong(1f, drivenRatingNm);
    var body = new Body(100f, 50f);
    Put(w, A, a, new CellMember(a, "e"));
    Put(w, F, frame, new LinkMember(frame));
    Put(w, D, d, new CellMember(d, "nw"));
    Put(w, C, c, new CellMember(c, "es"));
    Put(w, E, e, new CellMember(e, "ne"));
    Put(w, H, host, new LinkMember(host));
    Put(w, G, g, new CellMember(g, "ns"));
    Put(w, I, body, new CellMember(body, "n"));
    var coupling = new BEBehaviorMpOverrun(host);
    coupling.Connect(NodeKey.Port(H, 0), NodeKey.Port(H, 1));
    host.Behaviors.Add(coupling);
    coupling.Thrown = true;
    Tick(w, 10);
    coupling.Thrown = false;
    Tick(w);
    return (w, a, coupling);
  }

  // Fails when the bound is left out of the catch (13.6 kN*m is carried), or a rating is not taken to the coupling's shaft by its speed ratio (a 150 N*m segment turning twice as fast bounds at 150, not 300).
  [Theory]
  [InlineData(1f, 0f, 150f, 150f)]
  [InlineData(1f, 150f, 0f, 150f)]
  [InlineData(2f, 150f, 0f, 300f)]
  public void A_catch_is_bounded_by_the_least_rating_on_its_path(
    float ratio,
    float driverRatingNm,
    float drivenRatingNm,
    float carriedNm
  ) {
    var (w, _, _) = Bounded(ratio, driverRatingNm, drivenRatingNm);

    Assert.Equal(carriedNm, Run(w).CarriedNm(H), carriedNm * 0.01f);
  }

  private static readonly BlockPos B = new(3, 0, 3);
  private static readonly BlockPos Q = new(4, 0, 3);
  private static readonly BlockPos R = new(2, 0, 3);

  // A driver chain at A, C and E, the coupling at H, a segment at G rated 1000 (and acrossNm over its north face), a geared link at R taking the coupling's side as its input, a segment at B rated bRatingNm, and a body rated 150 with standing 50 at Q.
  private static (TestWorld World, Strong Driver) BoundedDriven(
    float ratio,
    float bRatingNm,
    float acrossNm
  ) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var a = new Strong(100f, 0f) { Drive = 100f };
    var c = new Strong(1f, 0f);
    var e = new Strong(1f, 0f);
    var host = new Host();
    var g = new Strong(1f, 1000f, acrossNm);
    var gear = new Geared(ratio);
    var b = new Strong(1f, bRatingNm);
    var body = new Body(100f, 50f);
    Put(w, A, a, new CellMember(a, "s"));
    Put(w, C, c, new CellMember(c, "ns"));
    Put(w, E, e, new CellMember(e, "ne"));
    Put(w, H, host, new LinkMember(host));
    Put(w, G, g, new CellMember(g, "ne"));
    Put(w, R, gear, new EastWestLink(gear));
    Put(w, B, b, new CellMember(b, "we"));
    Put(w, Q, body, new CellMember(body, "w"));
    var coupling = new BEBehaviorMpOverrun(host);
    coupling.Connect(NodeKey.Port(H, 0), NodeKey.Port(H, 1));
    host.Behaviors.Add(coupling);
    coupling.Thrown = true;
    Tick(w, 10);
    coupling.Thrown = false;
    Tick(w);
    return (w, a);
  }

  // Fails when a rating beyond a geared link on the driven side is not taken by the walk's n / ratio (ratio 2 bounds a 100 N*m segment at 50, not 200; ratio 0.5 a 300 N*m one at 600, not 150), or when a joint face rating under its segment's is left out of the bound (120, not 1000).
  [Theory]
  [InlineData(2f, 100f, 1000f, 50f)]
  [InlineData(0.5f, 300f, 1000f, 600f)]
  [InlineData(1f, 0f, 120f, 120f)]
  public void A_catch_is_bounded_through_a_geared_link_on_the_driven_side(
    float ratio,
    float bRatingNm,
    float acrossNm,
    float carriedNm
  ) {
    var (w, _) = BoundedDriven(ratio, bRatingNm, acrossNm);

    Assert.Equal(carriedNm, Run(w).CarriedNm(H), carriedNm * 0.01f);
  }

  // Fails when the catch is not held to what brings the sides together within the step: 13.6 kN*m for 0.2 s throws the
  // 100 kg*m^2 driver back to -25 rad/s and the free side on to 27.
  [Fact]
  public void A_coupling_engaged_onto_a_free_side_meets_it_at_the_momentum_mean_in_one_step() {
    var (w, _, coupling, before) = Engaged(new Cell(100f));

    Assert.Equal(SpeedAt(w, A), SpeedAt(w, D), 1e-3f);
    Assert.Equal(before / 2f + 0.1f, SpeedAt(w, D), 0.03f);
    Assert.False(coupling.Overrunning);
  }

  private sealed class Bypass : BlockEntity, IMpEnergyLink {
    public bool Closed { get; set; }

    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio => 2f;

    public int Sign => 1;

    public float CapNm => 1e9f;

    public float Efficiency => 1f;

    public bool Engaged => Closed;
  }

  private sealed class NorthEastLink : BEBehaviorNetworkMember, INetworkMember {
    public NorthEastLink(BlockEntity be)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors("ne");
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
        key.Slot == NodeKey.PortBase ? BlockFacing.NORTH : BlockFacing.EAST
      );
    }
  }

  // Fails when the refused bypass marks nothing (mutant: BuildJoints leaves out SetJam) or enters slipping (mutant: BuildJoints leaves out KeepRingClosers): a ratio-2 bypass engaged around a coupling that caught and locked then leaves the ring turning, slipping at the coupling.
  [Fact]
  public void A_ratio_2_bypass_engaged_around_a_caught_coupling_jams_the_ring() {
    var (w, driver, _, _) = Engaged(new Strong(100f, 5000f));
    for (
      int i = 0;
      i < 20 && MathF.Abs(SpeedAt(w, A) - SpeedAt(w, D)) > 0.01f;
      i++
    )
      Tick(w);
    Tick(w, 2);
    var bypass = new Bypass();
    Put(w, new BlockPos(0, 0, 1), bypass, new NorthEastLink(bypass));
    Tick(w);

    bypass.Closed = true;
    driver.Drive = 40000f;
    Tick(w);

    var store = Run(w).Store;
    Assert.True(store.Jammed(store.GroupOf(store.IndexOf(NodeKey.Centre(A)))));
    Assert.Equal(0f, SpeedAt(w, A));
    Assert.Equal(0f, SpeedAt(w, D));
  }

  // Fails when a coupling overloaded after it caught slips at its catch, bound at 5000 by the driven segment's rating, instead of 0.8 of the cap. Mutation: the catch left in place at the relock.
  [Fact]
  public void A_caught_coupling_overloaded_after_it_locks_slips_at_point_eight_of_cap() {
    var (w, driver, _, _) = Engaged(new Strong(100f, 5000f));
    for (
      int i = 0;
      i < 20 && MathF.Abs(SpeedAt(w, A) - SpeedAt(w, D)) > 0.01f;
      i++
    )
      Tick(w);
    Tick(w, 2);

    driver.Drive = 40000f;
    Tick(w);

    Assert.Equal(13600f, Run(w).CarriedNm(F), 136f);
  }

  private sealed class Frame : BlockEntity, IMpEnergyLink {
    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio => 1f;

    public int Sign => -1;

    public float CapNm => 1e9f;

    public float Efficiency => 1f;

    public bool Engaged => true;
  }

  private sealed class EastWestLink : BEBehaviorNetworkMember, INetworkMember {
    public EastWestLink(BlockEntity be)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors("we");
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
        key.Slot == NodeKey.PortBase ? BlockFacing.WEST : BlockFacing.EAST
      );
    }
  }

  // A cell drawn turning backward past its east face.
  private sealed class Junction : BlockEntity, IMpEnergyStorage, IMpEnergySense {
    public float Inertia => 100f;

    public int SenseAt(byte slot, BlockFacing face) =>
      face == BlockFacing.EAST ? -1 : 1;
  }

  // An engine cell, a reversing frame (a plain cell without one), the driver cell turning against the engine (a
  // junction drawing its east face backward when asked), a coupling of the given sense, and the driven cell.
  private static (
    TestWorld World,
    BEBehaviorMpOverrun Coupling,
    BlockPos Driver,
    BlockPos Driven
  ) Reversed(int sense, bool frame = true, bool junction = false) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var engine = new Cell(100f) { Drive = 1000f };
    var host = new Host();
    var driven = new Cell(100f);
    Put(w, Engine, engine, new CellMember(engine, "e"));
    if (frame) {
      var reverser = new Frame();
      Put(w, new BlockPos(1, 0, 4), reverser, new EastWestLink(reverser));
    } else {
      var plain = new Cell(100f);
      Put(w, new BlockPos(1, 0, 4), plain, new CellMember(plain, "we"));
    }
    BlockEntity driver = junction ? new Junction() : new Cell(100f);
    Put(w, new BlockPos(2, 0, 4), driver, new CellMember(driver, "we"));
    Put(w, new BlockPos(3, 0, 4), host, new EastWestLink(host));
    Put(w, new BlockPos(4, 0, 4), driven, new CellMember(driven, "w"));
    var coupling = new BEBehaviorMpOverrun(host);
    coupling.Connect(
      NodeKey.Port(new BlockPos(3, 0, 4), 0),
      NodeKey.Port(new BlockPos(3, 0, 4), 1),
      sense
    );
    host.Behaviors.Add(coupling);
    return (w, coupling, new BlockPos(2, 0, 4), new BlockPos(4, 0, 4));
  }

  // Fails when the mirrored coupling's sign is dropped: it then overruns under the driver turning in its sense.
  [Fact]
  public void Reverse_sense_mirrored() {
    var (mirrored, _, _, mirroredDriven) = Reversed(-1);
    var (plain, _, _, plainDriven) = Reversed(1);

    Tick(mirrored, 30);
    Tick(plain, 30);

    Assert.True(SpeedAt(mirrored, mirroredDriven) < -5f);
    Assert.Equal(0f, SpeedAt(plain, plainDriven), 1e-3f);
  }

  // Fails when the network reads the driver's heading in its run anchor's sense rather than its own drawn one: the
  // coupling past a reversing junction then locks or overruns the wrong way round.
  [Fact]
  public void A_reversing_junction_before_the_coupling_turns_its_sense() {
    var (mirrored, mirroredCoupling, _, mirroredDriven) = Reversed(
      -1,
      frame: false,
      junction: true
    );
    var (plain, plainCoupling, _, plainDriven) = Reversed(
      1,
      frame: false,
      junction: true
    );

    Tick(mirrored, 30);
    Tick(plain, 30);

    Assert.True(MathF.Abs(SpeedAt(mirrored, mirroredDriven)) > 5f);
    Assert.False(mirroredCoupling.Overrunning);
    Assert.Equal(0f, SpeedAt(plain, plainDriven), 1e-3f);
    Assert.True(plainCoupling.Overrunning);
  }

  // Fails when the frame's Sign or the junction's drawn sense is dropped from the heading: a reversing frame and a
  // reversing junction together leave the plain coupling carrying.
  [Fact]
  public void A_crossed_link_and_a_reversing_junction_cancel() {
    var (plain, plainCoupling, _, plainDriven) = Reversed(1, junction: true);
    var (mirrored, mirroredCoupling, _, mirroredDriven) = Reversed(
      -1,
      junction: true
    );

    Tick(plain, 30);
    Tick(mirrored, 30);

    Assert.True(MathF.Abs(SpeedAt(plain, plainDriven)) > 5f);
    Assert.False(plainCoupling.Overrunning);
    Assert.Equal(0f, SpeedAt(mirrored, mirroredDriven), 1e-3f);
    Assert.True(mirroredCoupling.AgainstSense);
  }

  // Fails when AgainstSense is set without comparing the driver's turn to the sense: it then reads the same for
  // the wrong hand and for a driven side that is only ahead.
  [Fact]
  public void Against_sense_names_the_wrong_hand_only() {
    var (wrong, wrongCoupling, _, _) = Reversed(1);
    var (right, rightCoupling, _, _) = Reversed(-1);
    var (ahead, wheel, engine, aheadCoupling) = Line();
    wheel.Drive = 100f;
    engine.Drive = 600f;

    Tick(wrong, 30);
    Tick(right, 30);
    Tick(ahead, 50);

    Assert.True(wrongCoupling.Overrunning);
    Assert.True(wrongCoupling.AgainstSense);
    Assert.False(rightCoupling.Overrunning);
    Assert.False(rightCoupling.AgainstSense);
    Assert.True(aheadCoupling!.Overrunning);
    Assert.False(aheadCoupling.AgainstSense);
  }

  // Fails when the slip torque is applied in the run anchors' senses: past a reversing junction it then speeds the
  // driver side instead of braking it.
  [Fact]
  public void Slip_past_a_reversing_junction_brakes_the_driver_side() {
    var (plain, _, plainDriver, plainDriven) = Reversed(1, frame: false);
    var (reversed, _, driver, driven) = Reversed(
      -1,
      frame: false,
      junction: true
    );
    ((Cell)plain.GetBlockEntity(Engine)!).Drive = 100000f;
    ((Cell)reversed.GetBlockEntity(Engine)!).Drive = 100000f;

    Tick(plain);
    Tick(reversed);

    Assert.True(MathF.Abs(SpeedAt(plain, plainDriven)) > 1f);
    Assert.Equal(
      MathF.Abs(SpeedAt(plain, plainDriver)),
      MathF.Abs(SpeedAt(reversed, driver)),
      1e-3f
    );
    Assert.Equal(
      MathF.Abs(SpeedAt(plain, plainDriven)),
      MathF.Abs(SpeedAt(reversed, driven)),
      1e-3f
    );
  }

  // Fails when the slip torque on the driven side is applied in its run anchor's sense: past a reversing junction
  // that side is then carried backward against the driver.
  [Fact]
  public void Slip_carries_a_driven_side_past_a_reversing_junction_forward() {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var driver = new Cell(100f) { Drive = 40000f };
    var host = new Host();
    var driven = new Cell(100f);
    var junction = new Junction();
    Put(w, A, driver, new CellMember(driver, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, driven, new CellMember(driven, "wn"));
    Put(w, new BlockPos(0, 0, 1), junction, new CellMember(junction, "e"));
    var coupling = new BEBehaviorMpOverrun(host);
    coupling.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1);
    host.Behaviors.Add(coupling);

    Tick(w, 3);

    Assert.True(OwnSpeedAt(w, A) > 1f);
    Assert.True(OwnSpeedAt(w, D) > 1f);
    Assert.True(OwnSpeedAt(w, D) < OwnSpeedAt(w, A));
  }

  // Fails when the thrown flag is not saved: a coupling thrown out reloads engaged.
  [Fact]
  public void Overrun_saves_thrown() {
    var coupling = new BEBehaviorMpOverrun(new Host()) { Thrown = true };
    var tree = new TreeAttribute();
    coupling.ToTreeAttributes(tree);

    var loaded = new BEBehaviorMpOverrun(new Host());
    loaded.FromTreeAttributes(tree, null!);

    Assert.True(loaded.Thrown);
  }

  // Fails when a declared coupling ignores its sense property: the mirrored coupling is fitted driving the plain way.
  [Fact]
  public void Declared_sense_is_read_from_properties() {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var host = new Host();
    Put(w, F, host, new LinkMember(host));
    var coupling = new BEBehaviorMpOverrun(host);

    coupling.Initialize(
      Substitute.For<ICoreAPI>(),
      new JsonObject(JToken.Parse("{\"sense\":-1}"))
    );

    Assert.Equal(-1, coupling.Sense);
    Assert.False(coupling.TakesLine);
    Assert.Equal(NodeKey.Port(F, 0), coupling.From);
    Assert.Equal(NodeKey.Port(F, 1), coupling.To);
  }

  // Fails when Overrunning is not set from the slip state: it stays false while the driven run is ahead, or true once the coupling has caught.
  [Fact]
  public void Overrunning_reads_true_when_driven_ahead_and_false_once_caught() {
    var (w, driver, driven, coupling) = Line();
    driven.Drive = 300f;
    Tick(w, 50);
    driver.Drive = 100f;
    Tick(w, 5);
    Assert.True(coupling!.Overrunning);

    driver.Drive = 2000f;
    Tick(w, 40);

    Assert.Equal(SpeedAt(w, D), SpeedAt(w, A), 0.5f);
    Assert.False(coupling.Overrunning);
  }

  // A shaft body with a standing torque, so a side left to coast comes to rest.
  private sealed class Body(float inertia, float standingNm = 50f)
    : BlockEntity,
      IMpEnergyStorage,
      IMpEnergyConsumer {
    public float Inertia => inertia;

    public float LoadTorque(float speed) => 0f;

    public float StandingNm => standingNm;
  }

  private sealed class Motor(BlockEntity be)
    : BlockEntityBehavior(be),
      IMpEnergyProducer {
    // Signed: a negative torque drives the body backward.
    public float Torque { get; set; }

    public float DriveTorque(float speed) => MathF.Abs(Torque);

    public int DriveSense => Torque < 0f ? -1 : 1;
  }

  /// <summary>A body at A and one at D joined through a line-taking coupling at F, fitted from A's side when
  /// <paramref name="fromA"/> with <paramref name="sense"/>; a motor of the given torque (N*m) on each body that is
  /// given one.</summary>
  private static (
    TestWorld World,
    BEBehaviorMpOverrun Coupling,
    Motor? AtA,
    Motor? AtD
  ) Taking(
    float? atA,
    float? atD,
    bool fromA = true,
    int sense = 1,
    float drivenStandingNm = 50f
  ) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var a = new Body(100f);
    var d = new Body(100f, drivenStandingNm);
    var host = new Host();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new LinkMember(host));
    Put(w, D, d, new CellMember(d, "wn"));
    var coupling = new BEBehaviorMpOverrun(host) { TakesLine = true };
    var (west, south) = (NodeKey.Port(F, 0), NodeKey.Port(F, 1));
    coupling.Connect(fromA ? west : south, fromA ? south : west, sense);
    host.Behaviors.Add(coupling);
    return (w, coupling, MotorOn(a, atA), MotorOn(d, atD));
  }

  private static Motor? MotorOn(BlockEntity be, float? torque) {
    if (torque is not float nm)
      return null;
    var motor = new Motor(be) { Torque = nm };
    be.Behaviors.Add(motor);
    return motor;
  }

  // The way the claws carry the A side's turn onto D: a link from D in one sense carries as one from A in the other.
  private static int Claws(BEBehaviorMpOverrun coupling) =>
    coupling.From == NodeKey.Port(F, 0) ? coupling.Sense : -coupling.Sense;

  public static TheoryData<bool, float, bool, int> EveryFitting() {
    var rows = new TheoryData<bool, float, bool, int>();
    foreach (bool motorAtA in new[] { true, false })
      foreach (float nm in new[] { 1000f, -1000f })
        foreach (bool fromA in new[] { true, false })
          foreach (int sense in new[] { 1, -1 })
            rows.Add(motorAtA, nm, fromA, sense);
    return rows;
  }

  // Fails when the driver is taken as the side that reaches no motor, or the way it drives as always forward: the
  // coupling then overruns under its motor in some fitting.
  [Theory]
  [MemberData(nameof(EveryFitting))]
  public void A_line_taking_coupling_drives_from_its_motor_either_way(
    bool motorAtA,
    float nm,
    bool fromA,
    int sense
  ) {
    var (w, coupling, _, _) = motorAtA
      ? Taking(nm, null, fromA, sense)
      : Taking(null, nm, fromA, sense);

    Tick(w, 40);

    Assert.Equal(MathF.Sign(nm), Claws(coupling) * (motorAtA ? 1 : -1));
    Assert.True(MathF.Abs(OwnSpeedAt(w, D)) > 1f);
    Assert.Equal(OwnSpeedAt(w, A), OwnSpeedAt(w, D), 0.5f);
  }

  // Fails when the take does not wait for the driven side to stand: a motor reversed under a coasting run then turns
  // the claws round while the run still turns forward.
  [Fact]
  public void A_reversed_motor_takes_its_new_way_once_the_driven_side_stands() {
    var (w, coupling, motor, _) = Taking(2000f, null, drivenStandingNm: 400f);
    Tick(w, 20);
    motor!.Torque = -2000f;

    Tick(w, 10);
    float coasting = OwnSpeedAt(w, D);
    int senseWhileCoasting = coupling.Sense;
    Tick(w, 100);

    Assert.True(coasting > 1f);
    Assert.Equal(1, senseWhileCoasting);
    Assert.Equal(-1, coupling.Sense);
    Assert.True(OwnSpeedAt(w, D) < -1f);
  }

  // Fails when a line that reaches no motor is taken from: its coasting side then drags the standing one round.
  [Fact]
  public void A_line_reaching_no_motor_is_never_taken() {
    var (w, coupling, motor, _) = Taking(-1000f, null);
    coupling.Thrown = true;
    Tick(w, 10);
    w.GetBlockEntity(A)!.Behaviors.Remove(motor!);
    coupling.Thrown = false;

    Tick(w, 10);

    Assert.True(OwnSpeedAt(w, A) < -1f);
    Assert.Equal(0f, OwnSpeedAt(w, D), 1e-3f);
    Assert.Equal(1, coupling.Sense);
    Assert.Equal(NodeKey.Port(F, 0), coupling.From);
  }

  // Fails when a standing line already driven from its motor side is taken again: its joints are rebuilt each tick.
  [Fact]
  public void A_standing_line_keeps_its_joints() {
    var (w, _, _, _) = Taking(0f, null);
    Tick(w, 2);
    var store = Run(w).Store;

    Tick(w, 5);

    Assert.Same(store, Run(w).Store);
  }

  // Fails when, with a motor on each side, the turning side does not drive: the standing motor's side is never carried.
  [Fact]
  public void With_a_motor_each_side_the_turning_one_drives() {
    var (w, coupling, _, _) = Taking(0f, 1000f);

    Tick(w, 40);

    Assert.Equal(NodeKey.Port(F, 1), coupling.From);
    Assert.True(OwnSpeedAt(w, A) > 1f);
    Assert.Equal(OwnSpeedAt(w, D), OwnSpeedAt(w, A), 0.5f);
  }

  // Fails when a reloaded line-taking coupling drops the driver it took: it then reloads driving from its fitted side.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void A_taken_driver_survives_a_reload(bool connectedBeforeLoad) {
    var (west, south) = (NodeKey.Port(F, 0), NodeKey.Port(F, 1));
    var coupling = new BEBehaviorMpOverrun(new Host()) { TakesLine = true };
    coupling.Connect(west, south, 1);
    coupling.Take(south, west, -1);
    var tree = new TreeAttribute();
    coupling.ToTreeAttributes(tree);

    var loaded = new BEBehaviorMpOverrun(new Host());
    if (connectedBeforeLoad) {
      loaded.TakesLine = true;
      loaded.Connect(west, south, 1);
      loaded.FromTreeAttributes(tree, null!);
    } else {
      loaded.FromTreeAttributes(tree, null!);
      loaded.TakesLine = true;
      loaded.Connect(west, south, 1);
    }

    Assert.Equal(south, loaded.From);
    Assert.Equal(west, loaded.To);
    Assert.Equal(-1, loaded.Sense);
  }

  // Fails when "sense": "line" is not read: the declared coupling then keeps its fitted driver however it is powered.
  [Fact]
  public void Line_sense_is_read_from_properties() {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var host = new Host();
    Put(w, F, host, new LinkMember(host));
    var coupling = new BEBehaviorMpOverrun(host);

    coupling.Initialize(
      Substitute.For<ICoreAPI>(),
      new JsonObject(JToken.Parse("{\"sense\":\"line\"}"))
    );

    Assert.True(coupling.TakesLine);
    Assert.Equal(1, coupling.Sense);
    Assert.Equal(NodeKey.Port(F, 0), coupling.From);
  }

  // Fails when a line is taken from while it borders an unloaded chunk: the motor beside the unloaded chunk then takes
  // the coupling from its saved driver. One of the two ways the motor turns overruns.
  [Theory]
  [InlineData(1000f)]
  [InlineData(-1000f)]
  public void A_line_beside_an_unloaded_chunk_keeps_its_saved_driver(float nm) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var driven = new BlockPos(29, 0, 0);
    var at = new BlockPos(30, 0, 0);
    var near = new BlockPos(31, 0, 0);
    var far = new BlockPos(32, 0, 0);
    var load = new Body(100f);
    var body = new Body(100f);
    var host = new Host();
    Put(w, driven, load, new CellMember(load, "e"));
    Put(w, at, host, new EastWestLink(host));
    Put(w, near, body, new CellMember(body, "w"));
    MotorOn(body, nm);
    var coupling = new BEBehaviorMpOverrun(host) { TakesLine = true };
    coupling.Connect(NodeKey.Port(at, 0), NodeKey.Port(at, 1), 1);
    host.Behaviors.Add(coupling);
    w.UnloadChunkAt(far);
    void TickLine(int steps) {
      for (int i = 0; i < steps; i++)
        w.NetworkAt(near)!.OnTick(w.Accessor, 0.2f, w.Networks);
    }

    TickLine(20);
    NodeKey heldFrom = coupling.From;
    w.LoadChunkAt(far);
    TickLine(40);

    Assert.Equal(NodeKey.Port(at, 0), heldFrom);
    Assert.True(MathF.Abs(OwnSpeedAt(w, near)) > 1f);
    Assert.Equal(OwnSpeedAt(w, near), OwnSpeedAt(w, driven), 0.5f);
  }

  // Fails when a declared overrun passes power from its driven side: the line beyond it then reaches the motor behind
  // it and takes the coupling. One of the two ways the motor turns overruns the declared coupling.
  [Theory]
  [InlineData(1000f)]
  [InlineData(-1000f)]
  public void A_motor_behind_a_declared_overrun_takes_no_line(float nm) {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    var (stub, taking, mid, declared, end) = (
      new BlockPos(40, 0, 0),
      new BlockPos(41, 0, 0),
      new BlockPos(42, 0, 0),
      new BlockPos(43, 0, 0),
      new BlockPos(44, 0, 0)
    );
    var stubBody = new Body(100f);
    var midBody = new Body(100f);
    var endBody = new Body(100f);
    var (takingHost, declaredHost) = (new Host(), new Host());
    Put(w, stub, stubBody, new CellMember(stubBody, "e"));
    Put(w, taking, takingHost, new EastWestLink(takingHost));
    Put(w, mid, midBody, new CellMember(midBody, "we"));
    Put(w, declared, declaredHost, new EastWestLink(declaredHost));
    Put(w, end, endBody, new CellMember(endBody, "w"));
    var line = new BEBehaviorMpOverrun(takingHost) { TakesLine = true };
    line.Connect(NodeKey.Port(taking, 0), NodeKey.Port(taking, 1), 1);
    takingHost.Behaviors.Add(line);
    var fixedSense = new BEBehaviorMpOverrun(declaredHost);
    fixedSense.Connect(NodeKey.Port(declared, 0), NodeKey.Port(declared, 1), 1);
    declaredHost.Behaviors.Add(fixedSense);
    MotorOn(endBody, nm);

    for (int i = 0; i < 40; i++)
      w.NetworkAt(end)!.OnTick(w.Accessor, 0.2f, w.Networks);

    Assert.Equal(NodeKey.Port(taking, 0), line.From);
    Assert.Equal(1, line.Sense);
  }

  // Fails when a coupling that has not carried since standstill waits for its driven side to stand: engaged into a
  // running line with its claws the wrong way, the driven side joins the turning run and never stands again.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void A_coupling_engaged_into_a_running_line_takes_its_powered_side_at_once(
    bool motorAtA
  ) {
    var (w, coupling, _, _) = motorAtA
      ? Taking(1000f, null, sense: -1)
      : Taking(null, 1000f, sense: -1);
    coupling.Thrown = true;
    Tick(w, 20);
    coupling.Thrown = false;

    Tick(w, 40);

    Assert.Equal(
      motorAtA ? NodeKey.Port(F, 0) : NodeKey.Port(F, 1),
      coupling.From
    );
    Assert.True(coupling.Carried);
    Assert.True(MathF.Abs(OwnSpeedAt(w, D)) > 1f);
    Assert.Equal(OwnSpeedAt(w, A), OwnSpeedAt(w, D), 0.5f);
  }

  // Fails when a carried coupling is not freed once its whole line stands: a line rebuilt at standstill then keeps
  // its old take until its new driven side stands.
  [Fact]
  public void A_carried_coupling_is_freed_when_its_line_stands() {
    var (w, coupling, motor, _) = Taking(1000f, null, drivenStandingNm: 400f);
    Tick(w, 20);
    bool carried = coupling.Carried;
    motor!.Torque = 0f;

    Tick(w, 400);

    Assert.True(carried);
    Assert.Equal(0f, OwnSpeedAt(w, A), 1e-2f);
    Assert.False(coupling.Carried);
  }

  // Fails when the carried flag is not saved: a reloaded running coupling would then take its line again while it turns.
  [Fact]
  public void A_carried_flag_survives_a_reload() {
    var coupling = new BEBehaviorMpOverrun(new Host()) { TakesLine = true };
    coupling.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1), 1);
    coupling.Carried = true;
    var tree = new TreeAttribute();
    coupling.ToTreeAttributes(tree);

    var loaded = new BEBehaviorMpOverrun(new Host());
    loaded.FromTreeAttributes(tree, null!);

    Assert.True(loaded.Carried);
  }
}
