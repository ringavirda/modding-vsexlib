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
/// The sense a run's turning parts are drawn with across junctions: <see cref="IMpEnergySense"/> read by
/// <see cref="MpShaftNetwork"/> when it names each cell's run.
/// </summary>
public class MpShaftSenseTests {
  private class Cell : BlockEntity, IMpEnergyStorage, IMpEnergyProducer {
    public float Drive { get; set; }

    public float Inertia { get; set; } = 1f;

    public int DriveSense { get; set; } = 1;

    public float LastSpeed { get; private set; } = float.NaN;

    public float MinSpeed { get; private set; } = float.PositiveInfinity;

    public float DriveTorque(float speed) {
      LastSpeed = speed;
      MinSpeed = MathF.Min(MinSpeed, speed);
      return Drive;
    }
  }

  private sealed class Junction : Cell, IMpEnergySense {
    public Dictionary<BlockFacing, int> Senses { get; } = [];

    public int SenseAt(byte slot, BlockFacing face) =>
      Senses.GetValueOrDefault(face, 1);
  }

  private sealed class Frame : BlockEntity, IMpEnergyLink, IMpEnergySense {
    public NodeKey From => NodeKey.Port(Pos, 0);

    public NodeKey To => NodeKey.Port(Pos, 1);

    public float Ratio => 1f;

    public int Sign => 1;

    public float CapNm { get; set; } = 1000f;

    public float Efficiency => 1f;

    public bool Engaged => true;

    public int SenseAt(byte slot, BlockFacing face) =>
      slot == NodeKey.PortBase + 1 && face == BlockFacing.NORTH ? -1 : 1;
  }

  private sealed class CellMember : BEBehaviorNetworkMember {
    public CellMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
    }
  }

  private sealed class FrameMember : BEBehaviorNetworkMember, INetworkMember {
    public FrameMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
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

  private static int _ids = 900;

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
    be.Behaviors.Add(new BEBehaviorTurningParts(be));
    int id = _ids++;
    w.Place(pos, TestBlocks.Configure(new Block(), $"test:sense{id}", id), be);
    w.Initialize(be);
  }

  private static void Put(TestWorld w, BlockPos pos, Cell cell, string faces) =>
    Put(w, pos, cell, new CellMember(cell, faces));

  private static MpShaftNetwork Run(TestWorld w, BlockPos pos) =>
    (MpShaftNetwork)w.NetworkAt(pos)!;

  private static void Tick(TestWorld w, BlockPos pos, int times = 1) {
    for (int i = 0; i < times; i++)
      Run(w, pos).OnTick(w.Accessor, 0.2f, w.Networks);
  }

  private static float Drawn(TestWorld w, BlockPos pos) {
    var tree = new TreeAttribute();
    w.GetBlockEntity(pos)!.ToTreeAttributes(tree);
    return ((ITreeAttribute)tree["turnRun"])
      .GetTreeAttribute("s0")
      .GetFloat("r");
  }

  private static float Speed(TestWorld w, BlockPos pos) {
    var store = Run(w, pos).Store;
    return store.NodeSpeed(store.IndexOf(NodeKey.Centre(pos)));
  }

  // The way a client draws the cell turning: its run's speed through the cell's drawn ratio; 0 at rest.
  private static int Seen(TestWorld w, BlockPos pos) {
    var store = Run(w, pos).Store;
    int group = store.GroupOf(store.IndexOf(NodeKey.Centre(pos)));
    return MathF.Sign(Drawn(w, pos) * store.Speed(group));
  }

  private static readonly BlockPos A = new(0, 0, 0);
  private static readonly BlockPos J = new(1, 0, 0);
  private static readonly BlockPos B = new(1, 0, 1);

  private static (TestWorld World, Junction Junction) Branch() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    Put(w, A, new Cell { Drive = 50f }, "e");
    Put(w, J, junction, "ws");
    Put(w, B, new Cell(), "n");
    return (w, junction);
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the branch is then drawn the way the line is.
  [Fact]
  public void A_branch_past_a_junction_turns_with_the_junctions_sense() {
    var (w, _) = Branch();
    using (w) {
      Tick(w, A);

      Assert.Equal(1f, Drawn(w, A));
      Assert.Equal(1f, Drawn(w, J));
      Assert.Equal(-1f, Drawn(w, B));
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the branch then reads and turns the way the line does.
  [Fact]
  public void A_branch_past_a_reversing_junction_reads_the_way_it_turns() {
    var (w, _) = Branch();
    using (w) {
      Tick(w, A, 3);
      var run = Run(w, A);

      var before = run.Read(NodeKey.Centre(J));
      var past = run.Read(NodeKey.Centre(B));

      Assert.True(before.SpeedRadS > 0f);
      Assert.Equal(before.SpeedRadS, before.DrawnSpeedRadS);
      Assert.True(past.SpeedRadS < 0f);
      Assert.Equal(past.SpeedRadS, past.DrawnSpeedRadS);
      Assert.Equal(-1, Seen(w, B));
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): at rest the branch then holds the line's ratio.
  [Fact]
  public void A_branch_at_rest_holds_the_reversed_ratio() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    using (w) {
      Put(w, A, new Cell(), "e");
      Put(w, J, junction, "ws");
      Put(w, B, new Cell(), "n");
      Tick(w, A, 2);
      var run = Run(w, A);
      var store = run.Store;

      var past = run.Read(NodeKey.Centre(B));

      Assert.Equal(0f, past.SpeedRadS);
      Assert.Equal(0f, past.DrawnSpeedRadS);
      Assert.Equal(
        -store.RatioOf(store.IndexOf(NodeKey.Centre(J))),
        store.RatioOf(store.IndexOf(NodeKey.Centre(B)))
      );
      Assert.Equal(-1f, Drawn(w, B) * Drawn(w, J));
      Assert.Equal(1, past.DrawnSense);
      Assert.Equal(1, MpRunReading.None.DrawnSense);
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the branch's angle then runs with the line's.
  [Fact]
  public void The_drawn_angle_is_the_angle_a_client_draws() {
    var (w, _) = Branch();
    using (w) {
      Tick(w, A, 6);
      var run = Run(w, A);

      var before = run.Read(NodeKey.Centre(J));
      var past = run.Read(NodeKey.Centre(B));

      Assert.True(before.AngleRad > 0d);
      Assert.Equal(-before.AngleRad, past.AngleRad, 6);
      Assert.Equal(past.AngleRad, past.DrawnAngleRad);
      Assert.Equal(before.AngleRad, before.DrawnAngleRad);
    }
  }

  // Fails when a relinked junction keeps the joint sign it had (mutant: MpShaftJoints.Gather's crossing sign constant 1), or BuildJoints leaves _anchorTopology as it was, so the cells keep the old drawn ratio.
  [Fact]
  public void The_sense_reverses_with_the_through_end() {
    var (w, junction) = Branch();
    using (w) {
      Tick(w, A, 3);
      var store = Run(w, A).Store;
      int branch = store.IndexOf(NodeKey.Centre(B));
      Assert.Equal(-1f, store.RatioOf(branch));
      Assert.Equal(-1, Seen(w, B));

      junction.Senses[BlockFacing.SOUTH] = 1;
      w.Networks.Relink(w.Accessor, J);
      Tick(w, A);

      store = Run(w, A).Store;
      branch = store.IndexOf(NodeKey.Centre(B));
      Assert.Equal(1f, store.RatioOf(branch));
      Assert.Equal(1f, Drawn(w, B));
      Assert.Equal(1, Seen(w, B));
      Assert.True(store.NodeSpeed(branch) > 0f);
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): past the new lower least key the branch is then drawn the way the line is.
  [Fact]
  public void A_run_that_gains_its_least_key_keeps_every_cells_turning_direction() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    var producer = new Cell { Drive = 50f };
    var a = new BlockPos(5, 0, 0);
    var j = new BlockPos(5, 0, 1);
    var b = new BlockPos(5, 0, 2);
    using (w) {
      Put(w, a, producer, "s");
      Put(w, j, junction, "ns");
      Put(w, b, new Cell(), "nw");
      Tick(w, a, 5);
      float turned = Speed(w, a);
      float drawnBefore = Drawn(w, a);
      Assert.True(turned * drawnBefore > 0f);

      Put(w, new BlockPos(4, 0, 2), new Cell(), "e");
      Tick(w, a);

      Assert.Equal(drawnBefore, Drawn(w, a));
      Assert.Equal(-1f, Drawn(w, b));
      Assert.True(Speed(w, a) * turned > 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when the joined run takes the idle run's frame for the producer's (mutant: SetNodeData hands DriveTorque the group speed instead of the node's), or the joint across the junction is signed +1 (mutant: Gather's crossing sign constant 1): the driven run then turns the other way, or the idle cell with it.
  [Fact]
  public void Joining_an_idle_run_that_holds_a_lower_key_keeps_the_driven_runs_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.WEST] = -1;
    var producer = new Cell { Drive = 50f };
    var idle = new BlockPos(4, 0, 0);
    var j = new BlockPos(6, 0, 0);
    var p = new BlockPos(7, 0, 0);
    using (w) {
      Put(w, j, junction, "we");
      Put(w, p, producer, "w");
      Put(w, idle, new Cell(), "e");
      Tick(w, p, 5);
      Tick(w, idle);
      Assert.NotSame(Run(w, p), Run(w, idle));
      Assert.Equal([1, 1], new[] { Seen(w, j), Seen(w, p) });

      Put(w, new BlockPos(5, 0, 0), new Cell(), "we");
      Tick(w, p, 5);

      Assert.Same(Run(w, p), Run(w, idle));
      Assert.Equal([1, 1, -1], new[] { Seen(w, j), Seen(w, p), Seen(w, idle) });
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.MinSpeed >= 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the idle run joined past it then reads the way the driven run does.
  [Fact]
  public void Joining_an_idle_run_that_holds_a_higher_key_keeps_the_driven_runs_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.EAST] = -1;
    var producer = new Cell { Drive = 50f };
    var p = new BlockPos(6, 0, 0);
    var j = new BlockPos(7, 0, 0);
    var idle = new BlockPos(9, 0, 0);
    using (w) {
      Put(w, p, producer, "e");
      Put(w, j, junction, "we");
      Put(w, idle, new Cell(), "w");
      Tick(w, p, 5);
      Tick(w, idle);
      Assert.NotSame(Run(w, p), Run(w, idle));
      float turned = Speed(w, p);
      Assert.Equal(
        [1f, 1f, 1f],
        new[] { Drawn(w, p), Drawn(w, j), Drawn(w, idle) }
      );

      Put(w, new BlockPos(8, 0, 0), new Cell(), "we");
      Tick(w, p, 5);

      Assert.Same(Run(w, p), Run(w, idle));
      Assert.Equal(
        [1f, 1f, -1f],
        new[] { Drawn(w, p), Drawn(w, j), Drawn(w, idle) }
      );
      Assert.True(turned > 0f);
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when the run left after its least key goes turns its producer the other way (mutant: SetNodeData hands DriveTorque the group speed instead of the node's).
  [Fact]
  public void Removing_a_runs_least_key_keeps_the_rests_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.WEST] = -1;
    var producer = new Cell { Drive = 50f };
    var least = new BlockPos(4, 0, 0);
    var j = new BlockPos(5, 0, 0);
    var p = new BlockPos(6, 0, 0);
    using (w) {
      Put(w, least, new Cell(), "e");
      Put(w, j, junction, "we");
      Put(w, p, producer, "w");
      Tick(w, p, 5);
      Assert.Equal(
        [-1, 1, 1],
        new[] { Seen(w, least), Seen(w, j), Seen(w, p) }
      );

      w.RemoveNode(least);
      Tick(w, p, 5);

      Assert.Equal([1, 1], new[] { Seen(w, j), Seen(w, p) });
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.MinSpeed >= 0f);
    }
  }

  // Fails when a split fragment turns its producer the other way (mutant: SetNodeData hands DriveTorque the group speed instead of the node's).
  [Fact]
  public void Splitting_a_run_keeps_each_fragments_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.WEST] = -1;
    var producer = new Cell { Drive = 50f };
    var seam = new BlockPos(4, 0, 0);
    var j = new BlockPos(5, 0, 0);
    var p = new BlockPos(6, 0, 0);
    using (w) {
      Put(w, new BlockPos(3, 0, 0), new Cell(), "e");
      Put(w, seam, new Cell(), "we");
      Put(w, j, junction, "we");
      Put(w, p, producer, "w");
      Tick(w, p, 5);
      Assert.Equal([-1, 1], new[] { Seen(w, seam), Seen(w, p) });

      w.RemoveNode(seam);
      Tick(w, p, 5);

      Assert.Equal([1, 1], new[] { Seen(w, j), Seen(w, p) });
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.MinSpeed >= 0f);
    }
  }

  // Fails when the rebuilt run turns its producer the other way (mutant: SetNodeData hands DriveTorque the group speed instead of the node's), or the joint across the junction is signed +1 (mutant: Gather's crossing sign constant 1).
  [Fact]
  public void Rebuilding_a_joined_run_from_its_root_keeps_its_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.WEST] = -1;
    var producer = new Cell { Drive = 50f };
    var idle = new BlockPos(4, 0, 0);
    var j = new BlockPos(6, 0, 0);
    var p = new BlockPos(7, 0, 0);
    using (w) {
      Put(w, j, junction, "we");
      Put(w, p, producer, "w");
      Put(w, idle, new Cell(), "e");
      Tick(w, p, 5);
      Tick(w, idle);
      Put(w, new BlockPos(5, 0, 0), new Cell(), "we");
      Tick(w, p, 5);
      Assert.Equal(1, Seen(w, p));

      w.Networks.RebuildFromRoot(w.Accessor, p, "mpshaft");
      Tick(w, p, 5);

      Assert.Equal([1, 1, -1], new[] { Seen(w, j), Seen(w, p), Seen(w, idle) });
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.MinSpeed >= 0f);
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the second junction then reverses nothing.
  [Fact]
  public void Two_junctions_on_a_path_multiply() {
    var w = NewWorld();
    var j1 = new Junction();
    var j2 = new Junction();
    j1.Senses[BlockFacing.EAST] = -1;
    j2.Senses[BlockFacing.EAST] = -1;
    using (w) {
      Put(w, new BlockPos(0, 0, 0), new Cell { Drive = 50f }, "e");
      Put(w, new BlockPos(1, 0, 0), j1, "we");
      Put(w, new BlockPos(2, 0, 0), new Cell(), "we");
      Put(w, new BlockPos(3, 0, 0), j2, "we");
      Put(w, new BlockPos(4, 0, 0), new Cell(), "w");

      Tick(w, A);

      Assert.Equal(-1f, Drawn(w, new BlockPos(2, 0, 0)));
      Assert.Equal(1f, Drawn(w, new BlockPos(4, 0, 0)));
    }
  }

  // Fails when the joint across a junction is signed +1 (mutant: Gather's crossing sign constant 1), when the refused joint marks nothing (mutant: BuildJoints leaves out SetJam), or when a marked group still turns (mutant: Step's jammed branch dropped): the ring then turns, or reads jammed while it turns.
  [Fact]
  public void A_ring_whose_senses_disagree_stands_jammed_until_a_piece_leaves() {
    var w = NewWorld();
    var f = new Junction();
    f.Senses[BlockFacing.SOUTH] = -1;
    var producer = new Junction { Drive = 100f };
    var c = new BlockPos(0, 0, 1);
    var d = new BlockPos(1, 0, 1);
    using (w) {
      Put(w, A, producer, "es");
      Put(w, J, f, "ws");
      Put(w, d, new Junction(), "wn");
      Put(w, c, new Junction(), "ne");

      Tick(w, A, 3);

      var store = Run(w, A).Store;
      Assert.True(
        store.Jammed(store.GroupOf(store.IndexOf(NodeKey.Centre(A))))
      );
      Assert.Equal(0f, Speed(w, A));
      Assert.Equal(0f, Speed(w, d));
      Assert.True(producer.MinSpeed >= 0f);

      w.RemoveNode(c);
      Tick(w, A, 3);

      store = Run(w, A).Store;
      Assert.False(
        store.Jammed(store.GroupOf(store.IndexOf(NodeKey.Centre(A))))
      );
      Assert.True(Speed(w, A) > 0f);
      Assert.Equal(-1, Seen(w, d));
    }
  }

  // Fails when the joint across a junction is signed +1 (mutant: Gather's crossing sign constant 1) the refused joint marks nothing (mutant: BuildJoints leaves out SetJam), or the closing rebuild keeps the speed its joints mixed (mutant: BuildJoints leaves out StopJammed): the ring, closed on a turning line with its producer off the run's least key, then turns or drives its producer backward.
  [Fact]
  public void A_ring_closed_on_a_turning_line_with_its_producer_at_the_far_corner_jams() {
    var w = NewWorld();
    var f = new Junction();
    f.Senses[BlockFacing.SOUTH] = -1;
    var producer = new Junction { Drive = 100f };
    var c = new BlockPos(0, 0, 1);
    var d = new BlockPos(1, 0, 1);
    using (w) {
      Put(w, A, new Junction(), "es");
      Put(w, J, f, "ws");
      Put(w, d, producer, "wn");
      Tick(w, d, 5);
      Assert.True(Speed(w, d) > 0f);

      Put(w, c, new Junction(), "ne");
      Tick(w, d, 5);

      var store = Run(w, d).Store;
      Assert.True(
        store.Jammed(store.GroupOf(store.IndexOf(NodeKey.Centre(d))))
      );
      Assert.Equal(0f, Speed(w, d));
      Assert.Equal(0f, Speed(w, A));
      Assert.True(producer.MinSpeed >= 0f);
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the cell past the link then reads the way the line does.
  [Fact]
  public void A_link_carries_the_sense_unchanged() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.EAST] = -1;
    var frame = new Frame();
    var far = new BlockPos(1, 0, 1);
    using (w) {
      Put(w, new BlockPos(-2, 0, 0), new Cell { Drive = 50f }, "e");
      Put(w, new BlockPos(-1, 0, 0), junction, "we");
      Put(w, A, new Cell(), "we");
      Put(w, J, frame, new FrameMember(frame, "ws"));
      Put(w, far, new Cell(), "n");

      Tick(w, A);

      Assert.Equal(-1f, Drawn(w, far));
    }
  }

  // Fails when SetDrive ignores its sense (the node turns forward), or when SetNodeData hands DriveTorque the node's speed instead of the speed in the producer's sense.
  [Fact]
  public void A_producer_driving_backward_turns_its_node_backward() {
    var w = NewWorld();
    var cell = new Cell { Drive = 50f, DriveSense = -1 };
    using (w) {
      Put(w, A, cell, "e");
      Put(w, J, new Cell(), "w");

      Tick(w, A, 5);

      Assert.True(Run(w, A).Store.NodeSpeed(0) < 0f);
      Assert.True(cell.MinSpeed >= 0f);
      Assert.True(cell.LastSpeed > 0f);
    }
  }

  // Fails when the joint across a junction is signed +1 whatever its senses (mutant: MpShaftJoints.Gather's crossing sign constant 1): the line then turns the way the producer does.
  [Fact]
  public void A_producer_past_a_reversing_junction_turns_the_line_the_other_way() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    var producer = new Cell { Drive = 50f };
    using (w) {
      Put(w, A, new Cell(), "e");
      Put(w, J, junction, "ws");
      Put(w, B, producer, "n");

      Tick(w, A, 5);

      Assert.True(Speed(w, B) > 0f);
      Assert.True(producer.MinSpeed >= 0f);
      Assert.Equal([-1, -1, 1], new[] { Seen(w, A), Seen(w, J), Seen(w, B) });
    }
  }

  // Fails when the joint across a junction is signed +1 (mutant: Gather's crossing sign constant 1), or a run split by a slipping link turns a part of it the other way.
  [Fact]
  public void A_slipping_link_keeps_every_drawn_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    var frame = new Frame { CapNm = 1e6f };
    var producer = new Cell { Drive = 500f };
    var load = new Cell { Inertia = 100f };
    BlockPos[] cells = [A, J, new(1, 0, 1), new(2, 0, 2), new(2, 0, 3)];
    using (w) {
      Put(w, A, producer, "e");
      Put(w, J, junction, "ws");
      Put(w, cells[2], new Cell(), "ne");
      Put(w, new BlockPos(2, 0, 1), frame, new FrameMember(frame, "ws"));
      Put(w, cells[3], new Cell { Inertia = 100f }, "ns");
      Put(w, cells[4], load, "n");
      Tick(w, A, 3);
      int[] before = [.. cells.Select(c => Seen(w, c))];
      float speed = Speed(w, A);
      Assert.Equal(1, Run(w, A).Store.GroupCount);

      frame.CapNm = 10f;
      Tick(w, A, 10);

      Assert.True(Run(w, A).Store.GroupCount > 1);
      Assert.Equal([1, 1, -1, -1, -1], before);
      Assert.Equal(before, cells.Select(c => Seen(w, c)));
      Assert.True(speed > 0f);
      Assert.True(Speed(w, A) > speed);
      Assert.True(producer.MinSpeed >= 0f);
    }
  }
}
