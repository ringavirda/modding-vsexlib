using System;
using System.Linq;
using ExpandedLib.Industry.Casting;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Covers a level run on <see cref="MoltenNetwork"/>: it hands a pour onward leaving a 10 unit skin,
/// a run with fall drains clean, and cells at one distance level by half. Runs lie along +X.
/// </summary>
[Collection("MetalRegistry")] // MoltenMetal.SlagCode reads the process-wide registry
public class MoltenLevelRunTests {
  public MoltenLevelRunTests() => MetalRegistry.Clear();

  #region Fixtures

  private const string Iron = "game:ingot-iron";

  private static readonly CanalNode Straight = CanalNode.Make(
    1,
    BlockFacing.EAST,
    BlockFacing.WEST
  );

  private static readonly CanalNode Cross = CanalNode.Make(
    2,
    BlockFacing.NORTH,
    BlockFacing.EAST,
    BlockFacing.SOUTH,
    BlockFacing.WEST
  );

  /// <summary>A run of <paramref name="falls"/>.Length cells, the first a flow source, each of
  /// capacity 100 and the fall given.</summary>
  private static (TestWorld World, Cell[] Cells) Run(params int[] falls) {
    var w = new TestWorld();
    w.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
    var cells = new Cell[falls.Length];
    for (int x = 0; x < cells.Length; x++) {
      cells[x] = new Cell {
        IsFlowSource = x == 0,
        MaxUnitCapacity = 100,
        Fall = falls[x],
      };
      var pos = new BlockPos(x, 0, 0);
      w.Place(pos, Straight, cells[x]);
      w.Attach(cells[x]);
      w.AddNode(pos, "molten");
    }
    Assert.Same(
      w.NetworkAt(new BlockPos(0, 0, 0)),
      w.NetworkAt(new BlockPos(cells.Length - 1, 0, 0))
    );
    return (w, cells);
  }

  /// <summary>Pours <paramref name="amount"/> units into the first cell, then ticks once.</summary>
  private static void PourAndTick(TestWorld w, Cell[] cells, int amount) {
    cells[0].PushMetalRaw(amount, Iron, 1500f, null!);
    w.Tick();
  }

  /// <summary>Takes up to 50 units from the last cell, as a flask's gate does.</summary>
  private static int Pull(Cell[] cells) =>
    cells[^1].DrainMetal(Math.Min(50, cells[^1].CellAmount));

  #endregion

  #region Held back

  // Fails when the skip is dropped: the farther cell levels 10 back into the emptied one.
  [Fact]
  public void A_cell_holding_back_toward_a_fuller_farther_neighbour_stays_empty() {
    var (w, cells) = Run(new int[3]);
    cells[1].HeldSide = BlockFacing.EAST;
    cells[1].HeldLimit = 20;
    cells[2].PushMetalRaw(20, Iron, 1500f, null!);
    for (int t = 0; t < 10; t++) {
      w.Tick();
      Assert.Equal(0, cells[1].CellAmount);
      Assert.Equal(20, cells[2].CellAmount);
    }
  }

  // Fails when only the end that drives the edge is asked: the swept cell is the farther one here
  // and the nearer cell hands it metal.
  [Fact]
  public void A_cell_holding_back_toward_a_nearer_neighbour_stays_empty() {
    var (w, cells) = Run(new int[3]);
    cells[2].HeldSide = BlockFacing.WEST;
    cells[2].HeldLimit = 20;
    cells[1].PushMetalRaw(20, Iron, 1500f, null!);
    for (int t = 0; t < 10; t++) {
      w.Tick();
      Assert.Equal(0, cells[2].CellAmount);
    }
    Assert.Equal(20, cells[1].CellAmount + cells[0].CellAmount);
  }

  // Fails when the skip covers every side of the cell: the held cell takes nothing from the start.
  [Fact]
  public void A_cell_holding_back_still_takes_metal_from_its_other_sides() {
    var (w, cells) = Run(new int[3]);
    cells[1].HeldSide = BlockFacing.EAST;
    cells[1].HeldLimit = 100;
    for (int t = 0; t < 3; t++) {
      cells[0].PushMetalRaw(50, Iron, 1500f, null!);
      w.Tick();
    }
    Assert.True(cells[1].CellAmount > 0);
    Assert.Equal(0, cells[2].CellAmount);
  }

  // Fails when the push reads the skip: the pushed cell keeps its iron.
  [Fact]
  public void Slag_pushing_iron_on_is_not_stopped_by_a_cell_holding_back() {
    var (w, cells) = Run(new int[3]);
    cells[1].HeldSide = BlockFacing.EAST;
    cells[1].HeldLimit = 100;
    cells[0].PushMetalRaw(50, "game:ingot-slag", 1500f, null!);
    cells[1].PushMetalRaw(20, Iron, 1500f, null!);
    w.Tick();
    Assert.Equal(20, cells[2].CellAmount);
    Assert.Equal(Iron, cells[2].CellMetalType);
  }

  #endregion

  #region Level run

  // Fails when a level cell hands onward half the difference: a long run carries a few units a second.
  [Fact]
  public void A_level_run_of_twenty_cells_fed_fifty_a_second_delivers_fifty_at_its_end() {
    var (w, cells) = Run(new int[20]);
    for (int t = 0; t < 120; t++) {
      PourAndTick(w, cells, 50);
      Pull(cells);
    }
    for (int t = 0; t < 10; t++) {
      PourAndTick(w, cells, 50);
      Assert.Equal(50, Pull(cells));
    }
  }

  // Fails when the skin is dropped: the cells empty to nothing.
  [Fact]
  public void A_level_run_keeps_ten_units_a_cell_once_the_pour_stops() {
    var (w, cells) = Run(new int[20]);
    for (int t = 0; t < 10; t++) {
      PourAndTick(w, cells, 50);
      Pull(cells);
    }
    for (int t = 0; t < 100; t++) {
      w.Tick();
      Pull(cells);
    }
    Assert.All(cells.Take(19), c => Assert.Equal(10, c.CellAmount));
    Assert.Equal(0, cells[^1].CellAmount);
  }

  // Fails when a fall is treated as level: the cells keep a skin.
  [Fact]
  public void A_run_with_fall_keeps_no_metal_once_the_pour_stops() {
    var (w, cells) = Run(0, 1, 2, 3, 4, 5);
    for (int t = 0; t < 4; t++) {
      PourAndTick(w, cells, 50);
      Pull(cells);
    }
    for (int t = 0; t < 20; t++) {
      w.Tick();
      Pull(cells);
    }
    Assert.All(cells, c => Assert.Equal(0, c.CellAmount));
  }

  // Fails when the hand-onward step is also applied toward the start: metal swaps ends every tick.
  [Fact]
  public void An_idle_level_run_settles_without_swapping_its_charge() {
    var (w, cells) = Run(new int[5]);
    cells[0].PushMetalRaw(100, Iron, 1500f, null!);
    for (int t = 0; t < 60; t++)
      w.Tick();
    var settled = cells.Select(c => c.CellAmount).ToArray();
    for (int t = 0; t < 6; t++) {
      w.Tick();
      Assert.Equal(settled, cells.Select(c => c.CellAmount));
    }
  }

  // Fails when a level giver hands all but its skin to a farther cell whatever that cell holds: a
  // tee beside the start circles its charge with period 4 and never settles.
  [Fact]
  public void An_idle_tee_settles_without_swapping_its_charge() {
    var w = new TestWorld();
    w.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
    (BlockPos Pos, Cell Cell)[] cells =
    [
      (
        new BlockPos(0, 0, 0),
        new Cell { IsFlowSource = true, MaxUnitCapacity = 100 }
      ),
      (new BlockPos(1, 0, 0), new Cell { MaxUnitCapacity = 50 }),
      (new BlockPos(1, 0, -1), new Cell { MaxUnitCapacity = 50 }),
      (new BlockPos(1, 0, 1), new Cell { MaxUnitCapacity = 50 }),
    ];
    foreach (var (pos, cell) in cells) {
      w.Place(pos, Cross, cell);
      w.Attach(cell);
      w.AddNode(pos, "molten");
    }
    for (int t = 0; t < 2; t++) {
      cells[0].Cell.PushMetalRaw(50, Iron, 1500f, null!);
      w.Tick();
    }
    for (int t = 0; t < 60; t++)
      w.Tick();
    var settled = cells.Select(c => c.Cell.CellAmount).ToArray();
    for (int t = 0; t < 6; t++) {
      w.Tick();
      Assert.Equal(settled, cells.Select(c => c.Cell.CellAmount));
    }
  }

  // Fails when a tee hands each arm all but its skin in turn: the arm sorted first takes the whole
  // spare every tick and the other stands empty past the cold-shut time.
  [Fact]
  public void A_tee_fed_beside_the_start_feeds_both_drawn_arms_every_tick() {
    var w = new TestWorld();
    w.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
    var source = new Cell { IsFlowSource = true, MaxUnitCapacity = 200 };
    var tee = new Cell { MaxUnitCapacity = 200 };
    var stub = new Cell { MaxUnitCapacity = 100 };
    var coupling = new Cell { MaxUnitCapacity = 100 };
    (BlockPos Pos, Cell Cell)[] cells =
    [
      (new BlockPos(2, 0, 0), source),
      (new BlockPos(1, 0, 0), tee),
      (new BlockPos(0, 0, 0), stub),
      (new BlockPos(1, 0, -1), coupling),
    ];
    foreach (var (pos, cell) in cells) {
      w.Place(pos, Cross, cell);
      w.Attach(cell);
      w.AddNode(pos, "molten");
    }
    void Tick() {
      source.PushMetalRaw(100, Iron, 1500f, null!);
      w.Tick();
    }
    Tick();
    Assert.True(tee.CellAmount > 0);
    Tick();
    Assert.True(stub.CellAmount > 0, $"stub {stub.CellAmount}");
    Assert.True(coupling.CellAmount > 0, $"coupling {coupling.CellAmount}");
    int stubIdle = 0,
      couplingIdle = 0,
      stubLongest = 0,
      couplingLongest = 0;
    for (int t = 0; t < 7; t++) {
      stub.DrainMetal(stub.CellAmount);
      coupling.DrainMetal(coupling.CellAmount);
      Tick();
      stubIdle = stub.CellAmount == 0 ? stubIdle + 1 : 0;
      couplingIdle = coupling.CellAmount == 0 ? couplingIdle + 1 : 0;
      stubLongest = Math.Max(stubLongest, stubIdle);
      couplingLongest = Math.Max(couplingLongest, couplingIdle);
    }
    // One network tick is one second.
    int limit = (int)SandStationLogic.ColdShutSeconds;
    Assert.True(stubLongest <= limit, $"stub stood empty {stubLongest} ticks");
    Assert.True(
      couplingLongest <= limit,
      $"coupling stood empty {couplingLongest} ticks"
    );
    Assert.Equal(100, stub.CellAmount + coupling.CellAmount);
  }

  // Fails when the share counts an arm already served, the start, or an arm the tee cannot push on
  // to: the level arms take 34 and 33, or 34, 22 and 16, and the rest stays in the tee.
  [Theory]
  [InlineData("three arms", 100, 34, 33, 33)]
  [InlineData("short west", 20, 20, 40, 40)]
  [InlineData("full south", 100, 50, 50, 55)]
  [InlineData("sealed south", 100, 50, 50, 0)]
  [InlineData("solid south", 100, 50, 50, 0)]
  [InlineData("copper south", 100, 50, 50, 5)]
  [InlineData("fuller south", 100, 50, 50, 80)]
  [InlineData("falling south", 100, 50, 50, 10)]
  [InlineData("drain south", 100, 50, 50, 10)]
  [InlineData("conveying south", 100, 50, 50, 10)]
  [InlineData("mold beyond south", 100, 50, 50, 10)]
  [InlineData("part-filled south", 100, 34, 33, 93)]
  [InlineData("deep south", 100, 45, 45, 110)]
  public void A_tee_shares_its_spare_between_the_arms_that_can_take_it(
    string south,
    int westRoom,
    int westAfter,
    int northAfter,
    int southAfter
  ) {
    var w = new TestWorld();
    w.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
    var conveying = new MoltenFlowRules(100, 0, true, false);
    var tee = new Cell {
      MaxUnitCapacity = 200,
      FlowRules = south == "conveying south" ? conveying : null,
    };
    var west = new Cell { MaxUnitCapacity = westRoom };
    var north = new Cell { MaxUnitCapacity = 100 };
    var southCell = new Cell {
      MaxUnitCapacity = south is "fuller south" or "deep south" ? 200 : 100,
      Sealed = south == "sealed south",
      Solidified = south == "solid south",
      Fall = south == "falling south" ? 1 : 0,
      AcceptsSubMinimumFlow = south == "drain south",
      FlowRules = south == "conveying south" ? conveying : null,
    };
    (BlockPos Pos, Cell Cell)[] cells =
    [
      (
        new BlockPos(2, 0, 0),
        new Cell { IsFlowSource = true, MaxUnitCapacity = 200 }
      ),
      (new BlockPos(1, 0, 0), tee),
      (new BlockPos(0, 0, 0), west),
      (new BlockPos(1, 0, -1), north),
      (new BlockPos(1, 0, 1), southCell),
    ];
    if (south == "mold beyond south")
      cells =
      [
        .. cells,
        (new BlockPos(1, 0, 2), new Cell { MaxUnitCapacity = 100 }),
        (
          new BlockPos(1, 0, 3),
          new Cell
          {
            MaxUnitCapacity = 100,
            AcceptsSubMinimumFlow = true,
            IsOpenMold = true,
          }
        ),
      ];
    foreach (var (pos, cell) in cells) {
      w.Place(pos, Cross, cell);
      w.Attach(cell);
      w.AddNode(pos, "molten");
    }
    tee.PushMetalRaw(110, Iron, 1500f, null!);
    if (south == "full south")
      southCell.PushMetalRaw(100, Iron, 1500f, null!);
    if (south == "copper south")
      southCell.PushMetalRaw(5, "game:ingot-copper", 1500f, null!);
    if (south == "fuller south")
      southCell.PushMetalRaw(150, Iron, 1500f, null!);
    if (south == "part-filled south")
      southCell.PushMetalRaw(60, Iron, 1500f, null!);
    if (south == "deep south")
      southCell.PushMetalRaw(100, Iron, 1500f, null!);
    w.Tick();
    Assert.Equal(
      [westAfter, northAfter, southAfter],
      new[] { west, north, southCell }.Select(c => c.CellAmount)
    );
  }

  // Fails when a tee's arm that the first arm's push has left level with the tee gets nothing of its
  // part: the second arm stays at 60 and the tee at 60.
  [Fact]
  public void A_tee_gives_an_arm_its_part_when_the_first_arm_has_levelled_it() {
    var w = new TestWorld();
    w.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
    var tee = new Cell { MaxUnitCapacity = 200 };
    var west = new Cell { MaxUnitCapacity = 200 };
    var north = new Cell { MaxUnitCapacity = 200 };
    var source = new Cell { IsFlowSource = true, MaxUnitCapacity = 200 };
    (BlockPos Pos, Cell Cell)[] cells =
    [
      (new BlockPos(2, 0, 0), source),
      (new BlockPos(1, 0, 0), tee),
      (new BlockPos(0, 0, 0), west),
      (new BlockPos(1, 0, -1), north),
    ];
    foreach (var (pos, cell) in cells) {
      w.Place(pos, Cross, cell);
      w.Attach(cell);
      w.AddNode(pos, "molten");
    }
    tee.PushMetalRaw(110, Iron, 1500f, null!);
    west.PushMetalRaw(60, Iron, 1500f, null!);
    north.PushMetalRaw(60, Iron, 1500f, null!);
    w.Tick();
    // The tee's last 10 levels with the source after the arms take their parts.
    Assert.Equal(
      [110, 110, 5, 5],
      new[] { west, north, tee, source }.Select(c => c.CellAmount)
    );
  }

  // Fails when cells at one distance from the start hand over all but the skin in place of half.
  [Fact]
  public void Two_cells_at_one_distance_level_by_half() {
    var w = new TestWorld();
    w.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
    var cells = new[]
    {
      new Cell { MaxUnitCapacity = 100 },
      new Cell { MaxUnitCapacity = 100 },
    };
    for (int x = 0; x < 2; x++) {
      var pos = new BlockPos(x, 0, 0);
      w.Place(pos, Straight, cells[x]);
      w.Attach(cells[x]);
      w.AddNode(pos, "molten");
    }
    cells[0].PushMetalRaw(60, Iron, 1500f, null!);
    w.Tick();
    Assert.Equal([30, 30], cells.Select(c => c.CellAmount));
  }

  #endregion

  #region Stand-ins

  /// <summary>A molten node block with connectors on <see cref="Faces"/> only.</summary>
  private sealed class CanalNode : BlockNetworkNode {
    public BlockFacing[] Faces { get; init; } = [];

    public override string NetworkType => "molten";

    public override bool HasConnectorAt(BlockFacing face) =>
      Array.IndexOf(Faces, face) >= 0;

    public static CanalNode Make(int id, params BlockFacing[] faces) =>
      TestBlocks.Configure(
        new CanalNode { Faces = faces },
        $"test:canalnode-{id}",
        id
      );
  }

  /// <summary>A molten cell holding whole units at a fixed 1500 C.</summary>
  private sealed class Cell : BlockEntity, IMoltenCell {
    public int CellAmount { get; set; }

    public string CellMetalType { get; set; } = "";

    public float CellTemperature => 1500f;

    public int MaxUnitCapacity { get; init; }

    public bool Sealed { get; init; }

    public bool Solidified { get; init; }

    public bool IsFlowSource { get; init; }

    public bool AcceptsSubMinimumFlow { get; init; }

    public int Fall { get; init; }

    public MoltenFlowRules? FlowRules { get; init; }

    public bool IsOpenMold { get; init; }

    public BlockFacing? HeldSide { get; set; }

    public int HeldLimit { get; set; }

    public bool HoldsBack(BlockFacing side, int neighbourAmount) =>
      side == HeldSide && neighbourAmount <= HeldLimit;

    public void EnsureMetalStack(IWorldAccessor world) { }

    public int PushMetalRaw(
      int amount,
      string metalType,
      float temperature,
      IWorldAccessor world
    ) {
      if (CellAmount > 0 && metalType != CellMetalType)
        return 0;
      int accepted = Math.Min(amount, MaxUnitCapacity - CellAmount);
      CellAmount += accepted;
      CellMetalType = metalType;
      return accepted;
    }

    public int DrainMetal(int amount) {
      int drained = Math.Min(amount, CellAmount);
      CellAmount -= drained;
      if (CellAmount == 0)
        CellMetalType = "";
      return drained;
    }

    public void UpdateThermal(IWorldAccessor world) { }
  }

  #endregion
}
