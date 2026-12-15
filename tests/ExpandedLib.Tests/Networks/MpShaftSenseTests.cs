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

  // Fails when RefreshAnchors passes the store's ratio alone, without the drawn sense.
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

  // Fails when Read drops the drawn sense from DrawnSpeedRadS.
  [Fact]
  public void The_drawn_speed_follows_the_drawn_sense() {
    var (w, _) = Branch();
    using (w) {
      Tick(w, A, 3);
      var run = Run(w, A);

      var before = run.Read(NodeKey.Centre(J));
      var past = run.Read(NodeKey.Centre(B));

      Assert.True(before.SpeedRadS > 0f);
      Assert.Equal(before.SpeedRadS, before.DrawnSpeedRadS);
      Assert.True(past.SpeedRadS > 0f);
      Assert.Equal(-past.SpeedRadS, past.DrawnSpeedRadS);
    }
  }

  // Fails when Read leaves DrawnSense at +1, or takes it from the speed, which is 0 at rest.
  [Fact]
  public void The_drawn_sense_reads_at_rest() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    using (w) {
      Put(w, A, new Cell(), "e");
      Put(w, J, junction, "ws");
      Put(w, B, new Cell(), "n");
      Tick(w, A, 2);
      var run = Run(w, A);

      var before = run.Read(NodeKey.Centre(J));
      var past = run.Read(NodeKey.Centre(B));

      Assert.Equal(0f, past.SpeedRadS);
      Assert.Equal(0f, past.DrawnSpeedRadS);
      Assert.Equal(1, before.DrawnSense);
      Assert.Equal(-1, past.DrawnSense);
      Assert.Equal(1, MpRunReading.None.DrawnSense);
    }
  }

  // Fails when DrawnAngleRad is AngleRad as solved, or negates it where the run is not reversed.
  [Fact]
  public void The_drawn_angle_is_the_angle_a_client_draws() {
    var (w, _) = Branch();
    using (w) {
      Tick(w, A, 6);
      var run = Run(w, A);

      var before = run.Read(NodeKey.Centre(J));
      var past = run.Read(NodeKey.Centre(B));

      Assert.True(past.AngleRad > 0d);
      Assert.Equal(before.AngleRad, before.DrawnAngleRad);
      Assert.Equal(-past.AngleRad, past.DrawnAngleRad);
      Assert.Equal(past.DrawnSpeedRadS < 0f, past.DrawnAngleRad < 0d);
    }
  }

  // Fails when BuildJoints leaves _anchorTopology as it was, so a rebuilt store with the same topology count keeps the old senses.
  [Fact]
  public void The_sense_reverses_with_the_through_end() {
    var (w, junction) = Branch();
    using (w) {
      Tick(w, A, 3);
      var store = Run(w, A).Store;
      int branch = store.IndexOf(NodeKey.Centre(B));
      float ratio = store.RatioOf(branch);
      float speed = store.NodeSpeed(branch);
      Assert.Equal(-1f, Drawn(w, B));

      junction.Senses[BlockFacing.SOUTH] = 1;
      w.Networks.Relink(w.Accessor, J);
      Tick(w, A);

      Assert.Equal(1f, Drawn(w, B));
      store = Run(w, A).Store;
      branch = store.IndexOf(NodeKey.Centre(B));
      Assert.Equal(ratio, store.RatioOf(branch));
      Assert.True(store.NodeSpeed(branch) > 0f);
    }
  }

  // Fails when KeepDrawnSenses leaves the senses walked from a new lower least key: every cell is drawn, and the producer driven, the other way.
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

  // Fails when KeepDrawnSenses leaves the senses walked from the idle run's lower key, or picks its reference by key alone: the driven run is drawn, and its producer driven, the other way.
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
      float turned = Speed(w, p);
      Assert.Equal(
        [1f, 1f, 1f],
        new[] { Drawn(w, j), Drawn(w, p), Drawn(w, idle) }
      );

      Put(w, new BlockPos(5, 0, 0), new Cell(), "we");
      Tick(w, p, 5);

      Assert.Same(Run(w, p), Run(w, idle));
      Assert.Equal(
        [1f, 1f, -1f],
        new[] { Drawn(w, j), Drawn(w, p), Drawn(w, idle) }
      );
      Assert.True(turned > 0f);
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when OnMerge drops the absorbed run's drawn senses: the idle run's key is then the only one drawn before, and its new sense turns the driven run the other way.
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

  // Fails when KeepDrawnSenses leaves the senses walked from the new least key: the producer is driven the other way.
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
      float turned = Speed(w, p);
      Assert.Equal(-1f, Drawn(w, p));
      Assert.True(turned < 0f);

      w.RemoveNode(least);
      Tick(w, p, 5);

      Assert.Equal(-1f, Drawn(w, j));
      Assert.Equal(-1f, Drawn(w, p));
      Assert.True(Speed(w, p) < 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when OnSplitFragment leaves the fragment's drawn senses behind: the fragment walks them from its own least key and its producer is driven the other way.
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
      Assert.Equal(-1f, Drawn(w, p));

      w.RemoveNode(seam);
      Tick(w, p, 5);

      Assert.Equal(-1f, Drawn(w, j));
      Assert.Equal(-1f, Drawn(w, p));
      Assert.True(Speed(w, p) < 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when InheritStateFrom leaves the old run's drawn senses behind: the rebuilt run walks them from the joined run's lower key and its producer is driven the other way.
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
      Assert.Equal(1f, Drawn(w, p));

      w.Networks.RebuildFromRoot(w.Accessor, p, "mpshaft");
      Tick(w, p, 5);

      Assert.Equal(
        [1f, 1f, -1f],
        new[] { Drawn(w, j), Drawn(w, p), Drawn(w, idle) }
      );
      Assert.True(Speed(w, p) > 0f);
      Assert.True(producer.LastSpeed > 0f);
    }
  }

  // Fails when a junction's sense is taken without the drawn sense that reached it.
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

  // Fails when a later path overwrites the sense of a node already reached.
  [Fact]
  public void A_ring_that_disagrees_keeps_its_first_sense() {
    var w = NewWorld();
    var f = new Junction();
    f.Senses[BlockFacing.SOUTH] = -1;
    var c = new BlockPos(0, 0, 1);
    var d = new BlockPos(1, 0, 1);
    using (w) {
      Put(w, A, new Junction { Drive = 100f }, "es");
      Put(w, J, f, "ws");
      Put(w, d, new Junction(), "wn");
      Put(w, c, new Junction(), "ne");

      Tick(w, A, 3);
      var signs = new[] { Drawn(w, A), Drawn(w, J), Drawn(w, c), Drawn(w, d) };
      Tick(w, A, 3);

      Assert.Equal([1f, 1f, 1f, 1f], signs);
      Assert.Equal(
        signs,
        new[] { Drawn(w, A), Drawn(w, J), Drawn(w, c), Drawn(w, d) }
      );
      Assert.True(Run(w, A).Speed > 0f);
    }
  }

  // Fails when a link multiplies by the sense of the node it reaches instead of carrying the sense unchanged.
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

  // Fails when SetNodeData takes the producer's sense without the drawn sense of its node.
  [Fact]
  public void A_producer_past_a_reversing_junction_turns_with_the_drawn_sense() {
    var w = NewWorld();
    var junction = new Junction();
    junction.Senses[BlockFacing.SOUTH] = -1;
    using (w) {
      Put(w, A, new Cell(), "e");
      Put(w, J, junction, "ws");
      Put(w, B, new Cell { Drive = 50f }, "n");

      Tick(w, A, 5);

      var store = Run(w, A).Store;
      float speed = store.NodeSpeed(store.IndexOf(NodeKey.Centre(B)));
      Assert.True(speed < 0f);
      Assert.True(speed * Drawn(w, B) > 0f);
    }
  }

  // Fails when each run's anchor is seeded with drawn 1 again: the far run's cells then turn the other way once the link slips, and the driver past the junction is driven backward.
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
      float[] before = [.. cells.Select(c => Drawn(w, c))];
      float speed = Run(w, A)
        .Store.NodeSpeed(Run(w, A).Store.IndexOf(NodeKey.Centre(A)));
      Assert.Equal(1, Run(w, A).Store.GroupCount);

      frame.CapNm = 10f;
      Tick(w, A, 10);

      Assert.True(Run(w, A).Store.GroupCount > 1);
      Assert.Equal(before, cells.Select(c => Drawn(w, c)));
      Assert.Equal(new float[] { 1f, 1f, -1f, -1f, -1f }, before);
      Assert.True(speed > 0f);
      Assert.True(
        Run(w, A).Store.NodeSpeed(Run(w, A).Store.IndexOf(NodeKey.Centre(A)))
          > speed
      );
    }
  }
}
