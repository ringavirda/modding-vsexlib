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
    var store = Run(w).Store;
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
}
