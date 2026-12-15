using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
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

    public int Dirtied { get; private set; }

    public override void MarkDirty(
      bool redrawOnClient = false,
      IPlayer? skipPlayer = null
    ) {
      Dirtied++;
      base.MarkDirty(redrawOnClient, skipPlayer);
    }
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
  ) {
    public MpMesh HeldMesh => Held.Meshes[0];

    public MpMesh BackMesh => Back.Meshes[0];
  }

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
    Assert.Equal(-1, p.HeldMesh.Sign);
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

    Assert.Equal(2f, p.HeldMesh.Ratio);
    Assert.Equal(2f, p.BackMesh.Ratio);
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

    Assert.Equal(efficiency, p.HeldMesh.Efficiency);
    Assert.Equal(carried, Run(p.World).CarriedNm(A), 1f);
  }

  // Fails when a mesh under its rating strains (mutant: the "- 1" dropped from the strain rate).
  [Fact]
  public void Under_the_rating_no_strain_accrues() {
    var p = Carrying(90f, failure: true);

    p.World.AdvanceHours(0.5);
    Tick(p.World);

    Assert.Equal(0f, p.HeldMesh.Strain);
    Assert.False(p.HeldMesh.WornOut);
  }

  // Fails when the strain rate is not (torque / rating - 1) per MpStrainTauHours (mutant: tau doubled).
  [Fact]
  public void At_twice_the_rating_strain_reaches_one_after_tau() {
    var p = Carrying(200f);

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours / 2f);
    Tick(p.World);
    Assert.Equal(0.5f, p.HeldMesh.Strain, 0.05f);
    Assert.False(p.HeldMesh.WornOut);

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours / 2f);
    Tick(p.World);
    Assert.True(p.HeldMesh.WornOut);
  }

  // Fails when the cap is the rating, so a mesh between its rating and ultimate slips and wears out at once (mutant: CapNm = rating).
  [Fact]
  public void Between_rating_and_ultimate_the_mesh_holds() {
    var p = Carrying(200f);

    for (int i = 0; i < 5; i++)
      Tick(p.World);

    Assert.Equal(Ultimate, p.HeldMesh.CapNm);
    Assert.False(p.HeldMesh.WornOut);
  }

  // Fails when a mesh past its ultimate carries on instead of slipping into wear in a step or two.
  [Fact]
  public void Past_the_ultimate_the_mesh_is_worn_out_at_once() {
    var p = Carrying(5000f);

    for (int i = 0; i < 3; i++)
      Tick(p.World);

    Assert.True(p.HeldMesh.WornOut);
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
    p.Held.Stripped += (_, driven) => lost.Add(driven);
    Tick(p.World);
    Tick(p.World);

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours * 1.5);
    Tick(p.World);

    Assert.Equal([NodeKey.Centre(nearDrives ? B : A)], lost);
    Assert.Empty(p.Held.Meshes);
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
    var gear = TestBlocks.Configure(
      new GearBlock(mesh.Links.Single()),
      "test:gear",
      4999
    );

    bool accepted = Run(w).AcceptsMember(w.Accessor, C, gear, out string code);

    Assert.False(accepted);
    Assert.Equal("exlib-mpshaft-jam", code);
  }

  private static readonly BlockPos E = new(0, 0, 8);

  private sealed record Train(
    TestWorld World,
    BEBehaviorMpMesh Middle,
    BEBehaviorMpMesh Last
  );

  // A at 0, B at 4 and C at 8 along z, equal wheels; B meshes A and C.
  private static Train IdlerTrain(float drive = 1000f) {
    var w = NewWorld();
    var a = new Cell(100f) { Drive = drive };
    var b = new Cell(100f);
    var c = new Cell(100f);
    var meshA = new BEBehaviorMpMesh(a);
    var meshB = new BEBehaviorMpMesh(b);
    var meshC = new BEBehaviorMpMesh(c);
    Put(w, A, a, new CellMember(a, ""), meshA);
    Put(w, B, b, new CellMember(b, ""), meshB);
    Put(w, E, c, new CellMember(c, ""), meshC);
    meshB.Connect(
      NodeKey.Centre(B),
      NodeKey.Centre(A),
      16,
      16,
      Rating,
      Ultimate,
      1f
    );
    meshB.Connect(
      NodeKey.Centre(B),
      NodeKey.Centre(E),
      16,
      16,
      Rating,
      Ultimate,
      1f
    );
    return new Train(w, meshB, meshC);
  }

  // Fails when a second Connect clears the cell's other meshes (mutant: Connect clears the other meshes of the cell).
  [Fact]
  public void An_idler_train_turns_the_last_wheel_with_the_first() {
    var t = IdlerTrain();
    for (int i = 0; i < 20; i++)
      Tick(t.World);

    Assert.Equal(2, t.Middle.Meshes.Count);
    Assert.True(DrawnAt(t.World, A) > 10f);
    Assert.Equal(DrawnAt(t.World, A), DrawnAt(t.World, E), 0.01f);
    Assert.Equal(-DrawnAt(t.World, A), DrawnAt(t.World, B), 0.01f);
  }

  // Fails when the graph walk lists only the first far cell (mutant: FarNeighbours lists only the first far cell).
  [Fact]
  public void The_graph_walk_joins_all_three_runs() {
    var t = IdlerTrain();

    Assert.Same(t.World.NetworkAt(A), t.World.NetworkAt(B));
    Assert.Same(t.World.NetworkAt(A), t.World.NetworkAt(E));
    Assert.Equal([A, E], t.Middle.FarNeighbours.OrderBy(p => p.Z));
  }

  // Fails when Disconnect(far) takes all the meshes off (mutant: Disconnect(far) takes all off).
  [Fact]
  public void Disconnect_far_takes_off_only_that_mesh() {
    var t = IdlerTrain();

    t.Middle.Disconnect(E);
    for (int i = 0; i < 20; i++)
      Tick(t.World);

    Assert.Same(t.World.NetworkAt(A), t.World.NetworkAt(B));
    Assert.NotSame(t.World.NetworkAt(A), t.World.NetworkAt(E));
    Assert.Equal(A, Assert.Single(t.Middle.Meshes).FarCell);
    Assert.Empty(t.Last.Meshes);
    Assert.Equal(0f, DrawnAt(t.World, E));
    Assert.True(DrawnAt(t.World, B) < -10f);
  }

  // Fails when strain is kept per behaviour, so one mesh's strain shows on the other (mutant: strain kept per behaviour).
  [Fact]
  public void Strain_on_one_mesh_leaves_the_other_at_zero() {
    var t = IdlerTrain();
    var toA = t.Middle.Meshes.Single(m => m.FarCell.Equals(A));
    var toE = t.Middle.Meshes.Single(m => m.FarCell.Equals(E));

    toA.Strain = 0.4f;

    Assert.Equal(0.4f, toA.Strain);
    Assert.Equal(0f, toE.Strain);
    Assert.Equal(0f, t.Last.Meshes[0].Strain);
  }

  // Fails when only the first mesh is written to the tree (mutant: only the first mesh written).
  [Fact]
  public void Meshes_survive_a_tree_round_trip() {
    var t = IdlerTrain();
    t.Middle.Meshes.Single(m => m.FarCell.Equals(E)).Strain = 0.25f;
    var tree = new TreeAttribute();
    t.Middle.ToTreeAttributes(tree);

    var copy = new BEBehaviorMpMesh(new Host { Pos = B.Copy() });
    copy.FromTreeAttributes(tree, null!);

    Assert.Equal(2, copy.Meshes.Count);
    Assert.All(copy.Meshes, m => Assert.True(m.Engaged));
    Assert.Equal([A, E], copy.Meshes.Select(m => m.FarCell).OrderBy(p => p.Z));
    Assert.Equal(0.25f, copy.Meshes.Single(m => m.FarCell.Equals(E)).Strain);
    Assert.Equal(0f, copy.Meshes.Single(m => m.FarCell.Equals(A)).Strain);
    Assert.Equal(16f / 16f, copy.Meshes[0].Ratio);
  }

  // Fails when carrying torque over the rating adds strain without marking the holder's entity dirty (mutant: SetStrain never calls MarkDirty).
  [Fact]
  public void Strain_gained_while_carrying_marks_the_holder_dirty() {
    var near = new Cell(100f) { Drive = 2f * Rating * 3f };
    var p = Meshed(near, new Cell(100f));
    Run(p.World).FailureOverride = false;
    Tick(p.World);
    Tick(p.World);
    int before = near.Dirtied;

    p.World.AdvanceHours(ExlibValues.MpStrainTauHours * 0.2);
    Tick(p.World);

    Assert.True(p.HeldMesh.Strain > MpReadingGate.StrainStep);
    Assert.True(near.Dirtied > before);
  }

  // Fails when a strain write moves the value without marking the holder's entity dirty (mutant: Strain setter skips MarkDirty).
  [Fact]
  public void A_strain_set_marks_the_holder_dirty_once_per_step() {
    var near = new Cell(100f);
    var p = Meshed(near, new Cell(100f));
    int before = near.Dirtied;

    p.HeldMesh.Strain = 0.004f;
    int small = near.Dirtied;
    p.HeldMesh.Strain = 0.3f;
    int moved = near.Dirtied;
    p.BackMesh.Strain = 0.9f;

    Assert.Equal(before, small);
    Assert.Equal(before + 1, moved);
    Assert.Equal(before + 2, near.Dirtied);
  }

  // Fails when a reloaded mesh swaps its tooth counts or ignores the back flag (mutants: teeth /1000 and %1000 swapped; BackKey ignored).
  [Fact]
  public void A_two_to_one_mesh_and_its_back_record_survive_a_tree_round_trip() {
    var p = Meshed(new Cell(100f), new Cell(100f), zFrom: 21, zTo: 11);
    p.HeldMesh.Strain = 0.35f;
    var heldTree = new TreeAttribute();
    var backTree = new TreeAttribute();
    p.Held.ToTreeAttributes(heldTree);
    p.Back.ToTreeAttributes(backTree);

    var heldCopy = new BEBehaviorMpMesh(new Host { Pos = A.Copy() });
    var backCopy = new BEBehaviorMpMesh(new Host { Pos = B.Copy() });
    heldCopy.FromTreeAttributes(heldTree, null!);
    backCopy.FromTreeAttributes(backTree, null!);

    var held = Assert.Single(heldCopy.Meshes);
    Assert.True(held.Engaged);
    Assert.Equal(11f / 21f, held.Ratio, 0.0001f);
    Assert.Equal(0.35f, held.Strain, 0.0001f);
    var back = Assert.Single(backCopy.Meshes);
    Assert.False(back.Engaged);
    Assert.Equal(A, back.FarCell);
    Assert.Equal(11f / 21f, back.Ratio, 0.0001f);
  }

  // Fails when a mesh fitted to a turning run catches the standing one at more than its rating at the input shaft (mutant: MpMesh.CatchTorque answers the ultimate, or the rating untaken to the input).
  [Theory]
  [InlineData(16, 16, 100f)]
  [InlineData(16, 32, 50f)]
  public void A_fresh_fit_to_a_turning_run_brings_both_to_one_speed_at_its_rating(
    int zFrom,
    int zTo,
    float catchNm
  ) {
    var w = NewWorld();
    var near = new Cell(100f);
    var far = new Cell(100f);
    var held = new BEBehaviorMpMesh(near);
    Put(w, A, near, new CellMember(near, ""), held);
    Put(w, B, far, new CellMember(far, ""), new BEBehaviorMpMesh(far));
    Run(w).RestoreState(NodeKey.Centre(A), new MpShaftRunState(10f, 100f));
    Tick(w);
    held.Connect(
      NodeKey.Centre(A),
      NodeKey.Centre(B),
      zFrom,
      zTo,
      Rating,
      Ultimate,
      1f
    );
    Run(w).FailureOverride = true;

    Tick(w);
    float lost = 10f - MathF.Abs(DrawnAt(w, A));
    for (int i = 0; i < 100; i++)
      Tick(w);

    float ratio = (float)zTo / zFrom;
    Assert.Equal(catchNm * 0.2f / 100f, lost, 0.01f);
    MpMesh mesh = Assert.Single(held.Meshes);
    Assert.Equal(0f, mesh.Strain);
    Assert.False(mesh.WornOut);
    Assert.Equal(
      10f / (1f + 1f / (ratio * ratio)),
      MathF.Abs(DrawnAt(w, A)),
      0.02f
    );
    Assert.Equal(-DrawnAt(w, A), DrawnAt(w, B) * ratio, 0.02f);
  }

  // Fails when a catch asks a mesh already carrying on its path for more than that mesh's rating (mutant: MpShaftNetwork.CatchBound leaves out the meshes).
  [Fact]
  public void A_fit_of_a_stronger_mesh_spares_the_weaker_one_on_its_path() {
    var w = NewWorld();
    var a = new Cell(1000f);
    var b = new Cell(1f);
    var c = new Cell(1000f);
    var weak = new BEBehaviorMpMesh(a);
    var strong = new BEBehaviorMpMesh(b);
    Put(w, A, a, new CellMember(a, ""), weak);
    Put(w, B, b, new CellMember(b, ""), strong);
    Put(w, E, c, new CellMember(c, ""), new BEBehaviorMpMesh(c));
    weak.Connect(
      NodeKey.Centre(A),
      NodeKey.Centre(B),
      16,
      16,
      Rating,
      Ultimate,
      1f
    );
    Run(w).RestoreState(NodeKey.Centre(A), new MpShaftRunState(10f, 1000f));
    for (int i = 0; i < 5; i++)
      Tick(w);
    float before = MathF.Abs(DrawnAt(w, A));
    Assert.True(before > 9f);

    strong.Connect(
      NodeKey.Centre(B),
      NodeKey.Centre(E),
      16,
      16,
      50f * Rating,
      50f * Ultimate,
      1f
    );
    Run(w).FailureOverride = true;
    float most = 0f;
    float last = before;
    for (int i = 0; i < 600; i++) {
      w.AdvanceHours(0.2 / 60);
      Tick(w);
      float now = MathF.Abs(DrawnAt(w, A));
      most = MathF.Max(most, (last - now) * 1000f / 0.2f);
      last = now;
    }

    Assert.Equal(Rating, most, 1f);
    Assert.Equal(0f, weak.Meshes.Single().Strain);
    Assert.Equal(2, strong.Meshes.Count);
    Assert.Equal(DrawnAt(w, A), DrawnAt(w, E), 0.02f);
    Assert.Equal(before / 2f, last, 0.05f);
  }

  // Fails when a mesh that caught a run at its fit is spared for good (mutant: MpMesh.Carried no longer marks the mesh as having carried).
  [Fact]
  public void A_mesh_overloaded_after_its_catch_still_strips() {
    var w = NewWorld();
    var a = new Cell(100f);
    var b = new Cell(100f);
    var held = new BEBehaviorMpMesh(a);
    Put(w, A, a, new CellMember(a, ""), held);
    Put(w, B, b, new CellMember(b, ""), new BEBehaviorMpMesh(b));
    Run(w).RestoreState(NodeKey.Centre(A), new MpShaftRunState(1f, 100f));
    Tick(w);
    held.Connect(
      NodeKey.Centre(A),
      NodeKey.Centre(B),
      16,
      16,
      Rating,
      Ultimate,
      1f
    );
    for (int i = 0; i < 20; i++)
      Tick(w);
    Assert.False(held.Meshes.Single().WornOut);

    Run(w).FailureOverride = true;
    a.Drive = 2.2f * Ultimate;
    Tick(w);

    Assert.Empty(held.Meshes);
  }

  // Fails when a coupling thrown in catches through a mesh at more than the mesh's rating (mutant: MpShaftNetwork.CatchBound leaves out the meshes).
  [Fact]
  public void A_coupling_thrown_in_spares_a_mesh_on_its_path() {
    var w = NewWorld();
    var a = new Cell(1e5f);
    var d = new Cell(1f);
    var b = new Cell(1e5f);
    var host = new Host();
    var coupling = new BEBehaviorMpOverrun(host);
    coupling.Connect(NodeKey.Port(F, 0), NodeKey.Port(F, 1));
    coupling.Thrown = true;
    var held = new BEBehaviorMpMesh(d);
    Put(w, A, a, new CellMember(a, "es"));
    Put(w, F, host, new FrameMember(host), coupling);
    Put(w, D, d, new CellMember(d, "wn"), held);
    Put(w, B, b, new CellMember(b, ""), new BEBehaviorMpMesh(b));
    held.Connect(
      NodeKey.Centre(D),
      NodeKey.Centre(B),
      16,
      16,
      10f * Rating,
      10f * Ultimate,
      1f
    );
    Run(w).RestoreState(NodeKey.Centre(A), new MpShaftRunState(2f, 1e5f));
    for (int i = 0; i < 5; i++)
      Tick(w);
    Assert.Equal(0f, DrawnAt(w, B));

    Run(w).FailureOverride = true;
    coupling.Thrown = false;
    for (int i = 0; i < 1000; i++) {
      w.AdvanceHours(0.2 / 60);
      Tick(w);
    }

    Assert.Equal(0f, Assert.Single(held.Meshes).Strain, 1e-4f);
    Assert.Equal(1f, MathF.Abs(DrawnAt(w, A)), 0.02f);
    Assert.Equal(1f, MathF.Abs(DrawnAt(w, B)), 0.02f);
  }
}
