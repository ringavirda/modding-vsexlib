using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Molten;

/// <summary>
/// The per-cell contract the <see cref="MoltenNetwork"/> flow driver needs from each molten-canal
/// block entity: stored metal, capacity, the flow-blocking latches, and the flow-source and
/// drain-fitting capability flags.
/// </summary>
public interface IMoltenCell {
  /// <summary>Units of liquid metal held by this cell, or of solidified metal once latched.</summary>
  int CellAmount { get; }

  /// <summary>Full code of the metal in this cell, e.g. "game:ingot-iron"; empty when empty.</summary>
  string CellMetalType { get; }

  /// <summary>This cell's metal temperature ( deg C).</summary>
  float CellTemperature { get; }

  /// <summary>This cell's metal capacity, in units.</summary>
  int MaxUnitCapacity { get; }

  /// <summary>Whether this cell is clay-sealed: a manual valve severing flow at its position.</summary>
  bool Sealed { get; }

  /// <summary>Whether this cell's metal has solidified, blocking flow until chiselled or broken.</summary>
  bool Solidified { get; }

  /// <summary>True for a cell that seeds the flow (the canal start); the distance-from-start BFS roots here.</summary>
  bool IsFlowSource { get; }

  /// <summary>True for a drain fitting (tap, mold pedestal): an edge into it moves the whole
  /// difference rather than half and is exempt from a rule's
  /// <see cref="MoltenFlowRules.MinFlowGap"/>, so a run empties into it.</summary>
  bool AcceptsSubMinimumFlow { get; }

  /// <summary>This cell's flow rules, read on every tick; null by default. A connection where
  /// either cell returns null moves metal by the network's defaults:
  /// <c>IndustryValues.MoltenFlowRate</c> units per tick, no gap floor, half the difference sideways
  /// and the whole of it downhill or into a drain fitting.</summary>
  MoltenFlowRules? FlowRules => null;

  /// <summary>True for a drain fitting whose mold is present, has room, has not solidified and is set
  /// to pour; read on every tick, false by default. A cell within
  /// <c>IndustryValues.MoltenMoldDrawRadius</c> canal hops of one hands a nearer horizontal neighbour the
  /// whole difference while it holds more, with no gap floor, and takes none back (exdocs
  /// exlib/design/mechanics/molten-network.md, section 3).</summary>
  bool IsOpenMold => false;

  /// <summary>Whole voxels this cell's metal bed lies below a level cell's in the same block row, read
  /// on every tick; 0 by default. A connection of different fall is directed: the horizontal cell of
  /// smaller fall, or the vertical cell above of larger fall, hands the other its whole charge at the
  /// connection's rate (exdocs exlib/design/mechanics/molten-network.md, section 3).</summary>
  int Fall => 0;

  /// <summary>True while this cell has been offered metal it refused because it holds the other
  /// material of a slag and metal pair; the network then hands this cell's whole charge on as if
  /// slag or metal were arriving from upstream. False by default.</summary>
  bool Pushed => false;

  /// <summary>True while this cell, emptied by a push toward <paramref name="side"/>, stays empty on
  /// that side: the network moves no metal across a level connection when either cell holds back
  /// toward the other. A cell ends it once any metal enters it or the neighbour holds more than the
  /// push left in it. False by default.</summary>
  /// <param name="side">The horizontal face of this cell, looking at the neighbour.</param>
  /// <param name="neighbourAmount">Units held by the neighbour at <paramref name="side"/>.</param>
  bool HoldsBack(BlockFacing side, int neighbourAmount) => false;

  /// <summary>Whether a plate closes this cell's joint at <paramref name="face"/>, so a station beside it at that face draws nothing from it; false by default.</summary>
  /// <param name="face">The horizontal face of this cell, looking at the station.</param>
  bool IsPlatedAt(BlockFacing face) => false;

  /// <summary>Rebuilds the server temperature carrier after a world load; only type and temperature persist.</summary>
  void EnsureMetalStack(IWorldAccessor world);

  /// <summary>Pushes up to <paramref name="amount"/> units of <paramref name="metalType"/> into this cell, temperature-averaging with same-type metal present; returns the amount accepted.</summary>
  int PushMetalRaw(
    int amount,
    string metalType,
    float temperature,
    IWorldAccessor world
  );

  /// <summary>Removes up to <paramref name="amount"/> liquid units from this cell; returns the amount drained.</summary>
  int DrainMetal(int amount);

  /// <summary>Per-tick thermal update: refreshes the displayed temperature from the time-based decay and latches solidification once the metal drops below its melting point.</summary>
  void UpdateThermal(IWorldAccessor world);
}
