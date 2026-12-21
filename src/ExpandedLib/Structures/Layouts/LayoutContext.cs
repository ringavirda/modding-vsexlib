using System.Collections.Generic;

namespace ExpandedLib.Structures;

/// <summary>What a layout is checked against: what the block's definition says beside it.</summary>
/// <param name="BehaviourCells">The cells the definition's <c>fillerOffsets</c> rows give a behaviour, port or
/// attach flag, north frame, the principal at (0, 0, 0). Empty for a definition with no rows.</param>
/// <param name="StageNames">The construction stage names of the definition, in stage order: the stage at
/// index <c>i</c> is stage <c>i</c> of <c>CurrentCompletedStage</c>. Empty for a block with no stages.</param>
public sealed record LayoutContext(
  IReadOnlySet<(int X, int Y, int Z)> BehaviourCells,
  IReadOnlyList<string> StageNames
);
