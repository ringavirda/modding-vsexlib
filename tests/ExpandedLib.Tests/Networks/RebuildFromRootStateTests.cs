using System.Linq;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// What a run keeps through <see cref="BlockNetworkModSystem.RebuildFromRoot"/>: the state of every network the walk takes
/// in, and on a split the share of each part, for the "mpshaft" run and the lumped "mpenergy" run.
/// </summary>
public class RebuildFromRootStateTests {
  private sealed class StorageNode : BlockEntity, IMpEnergyStorage {
    public float Inertia { get; init; }
  }

  private static BlockPos Cell(int x) => new(x, 0, 0);

  private static NodeKey Key(int x) => NodeKey.Centre(Cell(x));

  private static TestWorld NewWorld(string type) {
    var w = new TestWorld();
    if (type == "mpshaft")
      w.RegisterNetwork(type, sys => new MpShaftNetwork(sys));
    else
      w.RegisterNetwork(type, sys => new MpEnergyNetwork(sys));
    return w;
  }

  private static int _blockId = 300;

  /// <summary>Puts a cell joining along x ("we") or not at all ("ns") on the graph at <paramref name="x"/>.</summary>
  private static void Lay(
    TestWorld w,
    string type,
    int x,
    string orientation = "we",
    BlockEntity? be = null
  ) {
    w.Place(
      Cell(x),
      TestNetworkBlock.Create(type, orientation, _blockId++),
      be
    );
    w.AddNode(Cell(x), type);
  }

  /// <summary>Changes how the cell at <paramref name="x"/> joins without telling the graph, as a stage that fits a part does; the cell keeps its block entity.</summary>
  private static void Turn(
    TestWorld w,
    string type,
    int x,
    string orientation
  ) => w.Place(Cell(x), TestNetworkBlock.Create(type, orientation, _blockId++));

  private static MpShaftNetwork ShaftAt(TestWorld w, int x) =>
    (MpShaftNetwork)w.NetworkAt(Cell(x))!;

  private static MpEnergyNetwork EnergyAt(TestWorld w, int x) =>
    (MpEnergyNetwork)w.NetworkAt(Cell(x))!;

  /// <summary>Puts every node of <paramref name="run"/> in one new group at <paramref name="speed"/>, each holding <paramref name="inertia"/> kg*m^2 until a tick reads its block entity's.</summary>
  private static void Seed(MpShaftNetwork run, float inertia, float speed) {
    int group = run.Store.AddGroup(speed);
    foreach (var key in run.NodeKeys.OrderBy(k => k.Pos.X))
      run.Store.AddNode(key, group, inertia, 0f);
  }

  private static float Momentum(MpShaftNetwork run) =>
    run.Store.Nodes.Values.Sum(n =>
      run.Store.InertiaOf(n) * run.Store.NodeSpeed(n)
    );

  private static float Energy(MpShaftNetwork run) =>
    run.Store.Nodes.Values.Sum(n =>
      0.5f
      * run.Store.InertiaOf(n)
      * run.Store.NodeSpeed(n)
      * run.Store.NodeSpeed(n)
    );

  private static TestWorld TurningMainBesideLoneRoot(
    float rootInertia,
    float rootSpeed
  ) {
    var w = NewWorld("mpshaft");
    foreach (int x in new[] { 0, 1, 2 })
      Lay(w, "mpshaft", x, be: new StorageNode { Inertia = 10f });
    Seed(ShaftAt(w, 0), 10f, 4f);
    Lay(w, "mpshaft", 3, "ns", new StorageNode { Inertia = rootInertia });
    Seed(ShaftAt(w, 3), rootInertia, rootSpeed);
    Turn(w, "mpshaft", 3, "we");
    return w;
  }

  #region Joining

  // Fails when the rebuild seeds the run from the root's network alone, or merges the other runs before the root's.
  [Fact]
  public void A_still_root_joined_to_a_turning_run_keeps_its_energy_by_momentum() {
    var w = TurningMainBesideLoneRoot(rootInertia: 2f, rootSpeed: 0f);
    float before = Energy(ShaftAt(w, 0));

    var run = (MpShaftNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(3), "mpshaft")!;
    float inertia = run.Store.Nodes.Values.Sum(run.Store.InertiaOf);
    run.OnTick(w.Accessor, 0.2f, w.Networks);

    Assert.Equal(4, run.Nodes.Count);
    Assert.Equal(32f, inertia, 4);
    Assert.Equal(30f * 4f / 32f, run.Speed, 2);
    Assert.Equal(before * 30f / 32f, 0.5f * inertia * run.Speed * run.Speed, 0);
  }

  // Fails when the rebuild seeds the run from the root's network alone, or merges the other runs before the root's.
  [Fact]
  public void A_turning_root_joined_to_a_turning_run_meets_it_at_the_momentum_mean() {
    var w = TurningMainBesideLoneRoot(rootInertia: 10f, rootSpeed: 8f);

    var run = (MpShaftNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(3), "mpshaft")!;
    Assert.Equal(30f * 4f + 10f * 8f, Momentum(run), 2);
    run.OnTick(w.Accessor, 0.2f, w.Networks);

    Assert.Equal((30f * 4f + 10f * 8f) / 40f, run.Speed, 2);
  }

  // Fails when the rebuild drops the restore a flywheel of the other run left waiting on load.
  [Fact]
  public void A_load_that_rebuilds_from_a_lone_root_keeps_the_restores_waiting_in_the_run() {
    var w = NewWorld("mpshaft");
    foreach (int x in new[] { 0, 1, 2 })
      Lay(w, "mpshaft", x);
    ShaftAt(w, 0).RestoreState(Key(1), new MpShaftRunState(4f, 10f));
    Lay(w, "mpshaft", 3, "ns");
    Turn(w, "mpshaft", 3, "we");

    var run = (MpShaftNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(3), "mpshaft")!;

    Assert.Equal(4, run.Nodes.Count);
    Assert.Equal(4f, run.Speed, 4);
  }

  // Fails when the rebuild hands the lumped run the root's state alone instead of pooling the energy by OnMerge.
  [Fact]
  public void A_still_lumped_root_joined_to_a_turning_run_pools_the_energy() {
    var w = NewWorld("mpenergy");
    foreach (int x in new[] { 0, 1, 2 })
      Lay(w, "mpenergy", x, be: new StorageNode { Inertia = 10f });
    EnergyAt(w, 0)
      .RestoreState(
        new MpEnergyNetworkState {
          Inertia = 30f,
          StoredEnergy = 30f,
          Speed = MpEnergyNetworkState.DeriveSpeed(30f, 30f),
        }
      );
    Lay(w, "mpenergy", 3, "ns", new StorageNode { Inertia = 2f });
    EnergyAt(w, 3).OnTick(w.Accessor, 0.2f, w.Networks);
    Assert.Equal(0f, EnergyAt(w, 3).State!.StoredEnergy);
    Turn(w, "mpenergy", 3, "we");

    var run = (MpEnergyNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(3), "mpenergy")!;

    Assert.Equal(32f, run.State!.Inertia, 4);
    Assert.Equal(30f, run.State.StoredEnergy, 4);
    Assert.Equal(
      MpEnergyNetworkState.DeriveSpeed(30f, 32f),
      run.State.Speed,
      4
    );
  }

  #endregion

  #region Splitting

  // Fails when the cells outside the walk are left on no network.
  [Fact]
  public void A_rebuild_that_splits_a_shaft_run_leaves_each_part_its_cells_momentum() {
    var w = NewWorld("mpshaft");
    for (int x = 0; x <= 4; x++)
      Lay(w, "mpshaft", x);
    Seed(ShaftAt(w, 0), 3f, 4f);
    Turn(w, "mpshaft", 2, "ns");

    var near = (MpShaftNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(0), "mpshaft")!;

    var middle = ShaftAt(w, 2);
    var far = ShaftAt(w, 3);
    Assert.Same(far, ShaftAt(w, 4));
    Assert.Equal(3, new[] { near, middle, far }.Distinct().Count());
    Assert.Equal(2f * 3f * 4f, Momentum(near), 3);
    Assert.Equal(1f * 3f * 4f, Momentum(middle), 3);
    Assert.Equal(2f * 3f * 4f, Momentum(far), 3);
  }

  // Fails when the reached part keeps the whole run's state, or the remainder is left on no network.
  [Fact]
  public void A_rebuild_that_splits_a_lumped_run_leaves_each_part_its_inertias_share() {
    var w = NewWorld("mpenergy");
    for (int x = 0; x <= 4; x++)
      Lay(w, "mpenergy", x, be: new StorageNode { Inertia = 10f });
    EnergyAt(w, 0)
      .RestoreState(
        new MpEnergyNetworkState {
          Inertia = 50f,
          StoredEnergy = 100f,
          Speed = MpEnergyNetworkState.DeriveSpeed(100f, 50f),
        }
      );
    Turn(w, "mpenergy", 2, "ns");

    var near = (MpEnergyNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(0), "mpenergy")!;

    Assert.Equal(40f, near.State!.StoredEnergy, 3);
    Assert.Equal(20f, EnergyAt(w, 2).State!.StoredEnergy, 3);
    Assert.Equal(40f, EnergyAt(w, 4).State!.StoredEnergy, 3);
    Assert.Equal(20f, near.State.Inertia, 3);
  }

  // Fails when a split rebuild drops the restore waiting for a cell outside the walk, or hands the remainder the
  // restore that belongs to no node.
  [Fact]
  public void A_rebuild_that_splits_a_run_carries_each_restore_with_its_part() {
    var w = NewWorld("mpshaft");
    for (int x = 0; x <= 4; x++)
      Lay(w, "mpshaft", x);
    var run = ShaftAt(w, 0);
    run.RestoreState(Key(4), new MpShaftRunState(6f, 30f));
    run.RestoreState(new MpShaftRunState(4f, 10f));
    Turn(w, "mpshaft", 2, "ns");

    var near = (MpShaftNetwork)
      w.Networks.RebuildFromRoot(w.Accessor, Cell(0), "mpshaft")!;

    Assert.Equal(4f, near.Speed, 4);
    Assert.Equal(0f, ShaftAt(w, 2).Speed, 4);
    Assert.Equal(6f, ShaftAt(w, 4).Speed, 4);
  }

  // Fails when the remainder of a split rebuild takes the cells behind an unloaded chunk, which then never rejoin.
  [Fact]
  public void A_split_rebuild_leaves_the_cells_behind_an_unloaded_chunk_off_the_graph() {
    var w = NewWorld("mpshaft");
    int boundary = GlobalConstants.ChunkSize;
    for (int x = boundary - 3; x <= boundary + 1; x++)
      Lay(w, "mpshaft", x);
    w.UnloadChunkAt(Cell(boundary));
    Turn(w, "mpshaft", boundary - 2, "ns");

    w.Networks.RebuildFromRoot(w.Accessor, Cell(boundary - 3), "mpshaft");

    Assert.NotNull(w.NetworkAt(Cell(boundary - 1)));
    Assert.Null(w.NetworkAt(Cell(boundary)));
    Assert.Null(w.NetworkAt(Cell(boundary + 1)));
  }

  #endregion
}
