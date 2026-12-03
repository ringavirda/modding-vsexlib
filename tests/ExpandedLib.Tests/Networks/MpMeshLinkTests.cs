using System;
using System.Collections.Generic;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Meshed gears of parallel shafts: <see cref="BEBehaviorMpMesh"/> through <see cref="MpShaftNetwork"/>, its ratio, sign,
/// efficiency, strain in time, slip and the end that strips.
/// </summary>
public class MpMeshLinkTests {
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

    public float Ratio => 1f;

    public int Sign => 1;

    public float CapNm => 1e9f;

    public float Efficiency => 1f;

    public bool Engaged => true;
  }

  private sealed class CellMember : BEBehaviorNetworkMember {
    public CellMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
    }
  }

  private sealed class FrameMember : BEBehaviorNetworkMember, INetworkMember {
    public FrameMember(BlockEntity be)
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

  private sealed class GearBlock(IMpEnergyLink link)
    : Block,
      INetworkConnector,
      IMpEnergyLinkSource {
    public string NetworkType => "mpshaft";

    public bool HasConnectorAt(BlockFacing face) => face == BlockFacing.NORTH;

    public IEnumerable<IMpEnergyLink> LinksAt(
      IBlockAccessor world,
      BlockPos pos
    ) => [link];
  }

  private static readonly BlockPos A = new(0, 0, 0);
  private static readonly BlockPos B = new(0, 0, 4);
  private static readonly BlockPos F = new(1, 0, 0);
  private static readonly BlockPos D = new(1, 0, 1);
  private static readonly BlockPos C = new(0, 0, 1);

  private const float Rating = 100f;
  private const float Ultimate = 1000f;

  private static int _ids = 5000;

  private static TestWorld NewWorld() {
    var w = new TestWorld();
    w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    return w;
  }

  private static void Put(
    TestWorld w,
    BlockPos pos,
    BlockEntity be,
    params BlockEntityBehavior[] behaviours
  ) {
    foreach (var behaviour in behaviours)
      be.Behaviors.Add(behaviour);
    int id = _ids++;
    w.Place(pos, TestBlocks.Configure(new Block(), $"test:mesh{id}", id), be);
    w.Initialize(be);
  }

  private sealed record Pair(
    TestWorld World,
    BlockEntity Near,
    BlockEntity Far,
    BEBehaviorMpMesh Held,
    BEBehaviorMpMesh Back
  );

  private static Pair Meshed(
    BlockEntity near,
    BlockEntity far,
    int zFrom = 16,
    int zTo = 16,
    float efficiency = 1f
  ) {
    var w = NewWorld();
    var held = new BEBehaviorMpMesh(near);
    var back = new BEBehaviorMpMesh(far);
    Put(w, A, near, new CellMember(near, ""), held);
    Put(w, B, far, new CellMember(far, ""), back);
    held.Connect(
      NodeKey.Centre(A),
      NodeKey.Centre(B),
      zFrom,
      zTo,
      Rating,
      Ultimate,
      efficiency
    );
    return new Pair(w, near, far, held, back);
  }

  private static MpShaftNetwork Run(TestWorld w) =>
    (MpShaftNetwork)w.NetworkAt(A)!;

  private static void Tick(TestWorld w) =>
    Run(w).OnTick(w.Accessor, 0.2f, w.Networks);

  private static float DrawnAt(TestWorld w, BlockPos pos) =>
    Run(w).Read(NodeKey.Centre(pos)).DrawnSpeedRadS;

  // Two equal cells driven from rest with eff 1 share the drive, so the mesh carries half of it at the output's speed.
  private static Pair Carrying(float carriedNm, bool failure = false) {
    var p = Meshed(new Cell(100f) { Drive = 2f * carriedNm }, new Cell(100f));
    Run(p.World).FailureOverride = failure;
    Tick(p.World);
    Tick(p.World);
    return p;
  }

  // Fails when the mesh turns the driven wheel the way the driving one turns (mutant: Sign 1).
  [Fact]
  public void Mesh_turns_the_far_run_against_the_near() {
    var p = Meshed(new Cell(100f) { Drive = 1000f }, new Cell(100f));
    for (int i = 0; i < 20; i++)
      Tick(p.World);

    Assert.Same(p.World.NetworkAt(A), p.World.NetworkAt(B));
    Assert.True(DrawnAt(p.World, A) > 10f);
    Assert.Equal(-DrawnAt(p.World, A), DrawnAt(p.World, B), 0.01f);
    Assert.Equal(-1, p.Held.Sign);
  }

  // Fails when the ratio is the tooth counts the wrong way round, so the driven wheel with twice the teeth turns twice as fast (mutant: Ratio = zFrom / zTo).
  [Fact]
  public void Mesh_32_to_16_turns_the_input_twice_as_fast() {
    var p = Meshed(
      new Cell(100f) { Drive = 1000f },
      new Cell(100f),
      zFrom: 16,
      zTo: 32
    );
    for (int i = 0; i < 20; i++)
      Tick(p.World);

    Assert.Equal(2f, p.Held.Ratio);
    Assert.Equal(2f, p.Back.Ratio);
    Assert.Equal(
      2f,
      MathF.Abs(DrawnAt(p.World, A) / DrawnAt(p.World, B)),
      0.01f
    );
  }

  // Fails when the mesh delivers all it carries (mutant: Efficiency 1): driving two equal cells from rest, the carried torque is drive / (1 + efficiency).
  [Theory]
  [InlineData(1f, 500f)]
  [InlineData(0.98f, 1000f / 1.98f)]
  public void Efficiency_shows_in_the_delivered_torque(
    float efficiency,
    float carried
  ) {
    var p = Meshed(
      new Cell(100f) { Drive = 1000f },
      new Cell(100f),
      efficiency: efficiency
    );
    Tick(p.World);
    Tick(p.World);

    Assert.Equal(efficiency, p.Held.Efficiency);
    Assert.Equal(carried, Run(p.World).CarriedNm(A), 1f);
  }

  // Fails when a mesh under its rating strains (mutant: the "- 1" dropped from the strain rate).
  [Fact]
  public void Under_the_rating_no_strain_accrues() {
    var p = Carrying(90f, failure: true);

    p.World.AdvanceHours(0.5);
    Tick(p.World);

    Assert.Equal(0f, p.Held.Strain);
    Assert.False(p.Held.WornOut);
  }

  // Fails when the strain rate is not (torque / rating - 1) per MpStrainTauHours (mutant: tau doubled).
  [Fact]
  public void At_twice_the_rating_strain_reaches_one_after_tau() {
    var p = Carrying(200f);

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours / 2f);
    Tick(p.World);
    Assert.Equal(0.5f, p.Held.Strain, 0.05f);
    Assert.False(p.Held.WornOut);

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours / 2f);
    Tick(p.World);
    Assert.True(p.Held.WornOut);
  }

  // Fails when the cap is the rating, so a mesh between its rating and ultimate slips and wears out at once (mutant: CapNm = rating).
  [Fact]
  public void Between_rating_and_ultimate_the_mesh_holds() {
    var p = Carrying(200f);

    for (int i = 0; i < 5; i++)
      Tick(p.World);

    Assert.Equal(Ultimate, p.Held.CapNm);
    Assert.False(p.Held.WornOut);
  }

  // Fails when a mesh past its ultimate carries on instead of slipping into wear in a step or two.
  [Fact]
  public void Past_the_ultimate_the_mesh_is_worn_out_at_once() {
    var p = Carrying(5000f);

    for (int i = 0; i < 3; i++)
      Tick(p.World);

    Assert.True(p.Held.WornOut);
  }

  // Fails when the stripped end is the driving one (mutant: fromDrives inverted).
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void Stripped_names_the_driven_end(bool nearDrives) {
    var p = Meshed(
      new Cell(100f) { Drive = nearDrives ? 400f : 0f },
      new Cell(100f) { Drive = nearDrives ? 0f : 400f }
    );
    Run(p.World).FailureOverride = true;
    var lost = new List<NodeKey>();
    p.Held.Stripped += lost.Add;
    Tick(p.World);
    Tick(p.World);

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours * 1.5);
    Tick(p.World);

    Assert.Equal([NodeKey.Centre(nearDrives ? B : A)], lost);
    Assert.Null(p.Held.FarCell);
    Assert.NotSame(p.World.NetworkAt(A), p.World.NetworkAt(B));
  }

  // Fails when a mesh closing a ring of sign product -1 is accepted (mutant: AcceptsMember skips links).
  [Fact]
  public void A_mesh_closing_a_ring_of_product_minus_one_jams() {
    var w = NewWorld();
    var a = new Cell(100f);
    var d = new Cell(100f);
    var frame = new FrameEntity();
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, frame, new FrameMember(frame));
    Put(w, D, d, new CellMember(d, "wn"));
    var host = new Host { Pos = C.Copy() };
    var mesh = new BEBehaviorMpMesh(host);
    mesh.Connect(
      NodeKey.Centre(C),
      NodeKey.Centre(D),
      16,
      16,
      Rating,
      Ultimate,
      1f
    );
    var gear = TestBlocks.Configure(new GearBlock(mesh), "test:gear", 4999);

    bool accepted = Run(w).AcceptsMember(w.Accessor, C, gear, out string code);

    Assert.False(accepted);
    Assert.Equal("exlib-mpshaft-jam", code);
  }
}
