using System;
using System.Linq;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Covers slag and one metal in a molten canal: a cell keeps one material, and the material coming
/// from upstream pushes the other on. Every test checks the totals of both materials each tick.
/// </summary>
[Collection("MetalRegistry")] // MoltenMetal.SlagCode reads the process-wide registry
public class MoltenDisplacementTests {
  public MoltenDisplacementTests() => MetalRegistry.Clear();

  #region Fixtures

  private const string Iron = "game:ingot-iron";
  private const string Copper = "game:ingot-copper";
  private const string Slag = "game:ingot-slag";

  private static readonly CanalNode Cross = CanalNode.Make(
    2,
    BlockFacing.NORTH,
    BlockFacing.EAST,
    BlockFacing.SOUTH,
    BlockFacing.WEST
  );

  /// <summary>A network of cross nodes holding <see cref="Cell"/> doubles.</summary>
  private sealed class Canal {
    private readonly TestWorld _world = new();
    private readonly System.Collections.Generic.List<Cell> _cells = [];

    private Canal(params (BlockPos Pos, Cell Cell)[] cells) {
      _world.RegisterNetwork("molten", sys => new MoltenNetwork(sys));
      foreach (var (pos, cell) in cells) {
        _world.Place(pos, Cross, cell);
        _world.Attach(cell);
        _world.AddNode(pos, "molten");
        _cells.Add(cell);
      }
    }

    public static Canal Of(params (BlockPos Pos, Cell Cell)[] cells) =>
      new(cells);

    /// <summary>A run along +X of cells with the given capacity; the first is the flow source.</summary>
    public static (Canal Canal, Cell[] Cells) Line(int count, int capacity) {
      var cells = Enumerable
        .Range(0, count)
        .Select(x => new Cell {
          IsFlowSource = x == 0,
          MaxUnitCapacity = capacity,
        })
        .ToArray();
      return (
        new Canal(cells.Select((c, x) => (new BlockPos(x, 0, 0), c)).ToArray()),
        cells
      );
    }

    public int Total(string type) =>
      _cells.Where(c => c.CellMetalType == type).Sum(c => c.CellAmount);

    /// <summary>Ticks once and asserts each material's total is unchanged by it.</summary>
    public void Tick() {
      int slag = Total(Slag);
      int iron = Total(Iron);
      int copper = Total(Copper);
      _world.Tick();
      Assert.Equal(slag, Total(Slag));
      Assert.Equal(iron, Total(Iron));
      Assert.Equal(copper, Total(Copper));
    }

    public void Tick(int times) {
      for (int t = 0; t < times; t++)
        Tick();
    }
  }

  private static void Fill(Cell cell, string type, int amount) =>
    cell.PushMetalRaw(amount, type, 1500f, null!);

  #endregion

  #region Displacement

  // Fails when a pushed cell keeps the 10 unit skin: iron stays in every cell behind the front.
  [Fact]
  public void Slag_pushes_every_iron_skin_off_a_level_run_of_nine() {
    var (canal, cells) = Canal.Line(9, 100);
    Fill(cells[0], Slag, 100);
    foreach (var c in cells.Skip(1))
      Fill(c, Iron, 10);
    canal.Tick(30);
    Assert.All(cells.Take(8), c => Assert.NotEqual(Iron, c.CellMetalType));
    Assert.Equal(80, cells[8].CellAmount);
    Assert.Equal(Iron, cells[8].CellMetalType);
  }

  // Fails when Displaces holds only for slag over metal: iron stands on the slag skins.
  [Fact]
  public void Iron_pushes_a_slag_skin_off_the_same_way() {
    var (canal, cells) = Canal.Line(9, 100);
    Fill(cells[0], Iron, 100);
    foreach (var c in cells.Skip(1))
      Fill(c, Slag, 10);
    canal.Tick(30);
    Assert.All(cells.Take(8), c => Assert.NotEqual(Slag, c.CellMetalType));
    Assert.Equal(80, cells[8].CellAmount);
    Assert.Equal(Slag, cells[8].CellMetalType);
  }

  // Fails when Displaces is a != b: iron pushes copper along like slag. A slag skin at the end keeps
  // the network's pass running.
  [Fact]
  public void Two_metals_stay_apart() {
    var (canal, cells) = Canal.Line(9, 100);
    Fill(cells[0], Iron, 100);
    foreach (var c in cells.Skip(1).Take(7))
      Fill(c, Copper, 10);
    Fill(cells[8], Slag, 10);
    canal.Tick(30);
    Assert.Equal((Iron, 100), (cells[0].CellMetalType, cells[0].CellAmount));
    Assert.All(
      cells.Skip(1).Take(7),
      c => Assert.Equal((Copper, 10), (c.CellMetalType, c.CellAmount))
    );
    Assert.Equal((Slag, 10), (cells[8].CellMetalType, cells[8].CellAmount));
  }

  // Fails when an arm must be empty: iron cannot pile onto the iron already in the cells by the end.
  [Fact]
  public void A_closed_end_packs_the_iron_and_holds_the_slag_behind() {
    var (canal, cells) = Canal.Line(6, 50);
    foreach (var c in cells.Skip(1))
      Fill(c, Iron, 30);
    for (int t = 0; t < 40; t++) {
      int room = cells[0].MaxUnitCapacity - cells[0].CellAmount;
      Fill(cells[0], Slag, room);
      canal.Tick();
    }
    Assert.Equal(
      [0, 0, 0, 50, 50, 50],
      cells.Select(c => c.CellMetalType == Iron ? c.CellAmount : 0)
    );
    Assert.Equal(150, canal.Total(Iron));
    Assert.All(cells.Take(3), c => Assert.Equal(Slag, c.CellMetalType));
  }

  // Fails when all the charge goes to the first arm: the dead arm takes none and the live arm 60.
  [Fact]
  public void A_tee_shares_and_a_dead_arm_keeps_its_iron_while_slag_passes_it() {
    var tee = new Cell { MaxUnitCapacity = 200 };
    var live = new Cell { MaxUnitCapacity = 100 };
    var deadNear = new Cell { MaxUnitCapacity = 20 };
    var deadFar = new Cell { MaxUnitCapacity = 20 };
    var source = new Cell { IsFlowSource = true, MaxUnitCapacity = 200 };
    var canal = Canal.Of(
      (new BlockPos(2, 0, 0), source),
      (new BlockPos(1, 0, 0), tee),
      (new BlockPos(0, 0, 0), live),
      (new BlockPos(1, 0, -1), deadNear),
      (new BlockPos(1, 0, -2), deadFar)
    );
    Fill(source, Slag, 200);
    Fill(tee, Iron, 60);
    canal.Tick();
    Assert.Equal((Iron, 40), (live.CellMetalType, live.CellAmount));
    Assert.Equal((Iron, 20), (deadNear.CellMetalType, deadNear.CellAmount));
    canal.Tick(10);
    Assert.Equal((Iron, 40), (live.CellMetalType, live.CellAmount));
    Assert.Equal((Iron, 20), (deadFar.CellMetalType, deadFar.CellAmount));
    Assert.Equal(Slag, deadNear.CellMetalType);
    Assert.Equal(Slag, tee.CellMetalType);
  }

  // Fails when the Pushed half of the test is dropped: the start keeps its 10 unit skin.
  [Fact]
  public void A_start_that_reports_Pushed_hands_its_charge_on_with_no_slag_in_the_run() {
    var (canal, cells) = Canal.Line(4, 100);
    cells[0].Pushed = true;
    Fill(cells[0], Iron, 50);
    canal.Tick();
    Assert.Equal(0, cells[0].CellAmount);
    Assert.Equal(50, cells[1].CellAmount);
  }

  // Fails when the pusher test is > 0: a slag skin of 10 pushes the iron skins on.
  [Fact]
  public void A_slag_skin_of_ten_pushes_nothing_on_an_idle_level_run() {
    var (canal, cells) = Canal.Line(4, 100);
    Fill(cells[0], Slag, 10);
    foreach (var c in cells.Skip(1))
      Fill(c, Iron, 10);
    canal.Tick(10);
    Assert.Equal(
      [(Slag, 10), (Iron, 10), (Iron, 10), (Iron, 10)],
      cells.Select(c => (c.CellMetalType, c.CellAmount))
    );
  }

  // Fails when Feeds drops the open-mold clause: the cell nearer the source feeds the farther one,
  // the iron skin beside the mold is not pushed, and slag does not take its place.
  [Fact]
  public void Beside_an_open_mold_off_the_main_run_iron_goes_toward_the_mold() {
    var (canal, cells) = Canal.Line(5, 100);
    cells[2].AcceptsSubMinimumFlow = true;
    cells[2].IsOpenMold = true;
    Fill(cells[2], Iron, 10);
    Fill(cells[3], Iron, 10);
    Fill(cells[4], Slag, 100);
    canal.Tick(2);
    Assert.Equal((Iron, 20), (cells[2].CellMetalType, cells[2].CellAmount));
    Assert.Equal(Slag, cells[3].CellMetalType);
  }

  // Fails when Feeds drops the fall clause: the foot of the fall is not pushed and its iron stays.
  [Fact]
  public void The_foot_of_a_fall_is_pushed_by_slag_on_the_slope() {
    var source = new Cell {
      IsFlowSource = true,
      MaxUnitCapacity = 100,
      Fall = 1,
    };
    var foot = new Cell { MaxUnitCapacity = 100, Fall = 1 };
    var onward = new Cell { MaxUnitCapacity = 100, Fall = 1 };
    var slope = new Cell { MaxUnitCapacity = 100, Fall = 0 };
    var canal = Canal.Of(
      (new BlockPos(0, 0, 0), source),
      (new BlockPos(1, 0, 0), foot),
      (new BlockPos(2, 0, 0), onward),
      (new BlockPos(1, 0, -1), slope)
    );
    Fill(foot, Iron, 10);
    Fill(slope, Slag, 100);
    canal.Tick(3);
    Assert.Equal((Iron, 10), (onward.CellMetalType, onward.CellAmount));
    Assert.Equal(Slag, foot.CellMetalType);
  }

  // Fails when the edge skip is dropped: the fuller arm hands 100 units back into the pushed cell,
  // the push returns only 100, and the cell keeps iron the slag cannot enter.
  [Fact]
  public void No_iron_runs_back_into_a_pushed_cell_from_a_fuller_arm() {
    var source = new Cell { IsFlowSource = true, MaxUnitCapacity = 100 };
    var pushed = new Cell { MaxUnitCapacity = 200 };
    var arm = new Cell { MaxUnitCapacity = 400 };
    var canal = Canal.Of(
      (new BlockPos(0, 0, 0), source),
      (new BlockPos(1, 0, 0), pushed),
      (new BlockPos(2, 0, 0), arm)
    );
    Fill(source, Slag, 100);
    Fill(pushed, Iron, 10);
    Fill(arm, Iron, 350);
    canal.Tick();
    Assert.Equal(Slag, pushed.CellMetalType);
    Assert.Equal((Iron, 360), (arm.CellMetalType, arm.CellAmount));
  }

  #endregion

  #region Stand-ins

  /// <summary>A molten node block with connectors on all four horizontal faces.</summary>
  private sealed class CanalNode : BlockNetworkNode {
    public BlockFacing[] Faces { get; init; } = [];

    public override string NetworkType => "molten";

    public override bool HasConnectorAt(BlockFacing face) =>
      Array.IndexOf(Faces, face) >= 0;

    public static CanalNode Make(int id, params BlockFacing[] faces) =>
      TestBlocks.Configure(
        new CanalNode { Faces = faces },
        $"test:displacenode-{id}",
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

    public bool AcceptsSubMinimumFlow { get; set; }

    public int Fall { get; init; }

    public bool IsOpenMold { get; set; }

    public bool Pushed { get; set; }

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
