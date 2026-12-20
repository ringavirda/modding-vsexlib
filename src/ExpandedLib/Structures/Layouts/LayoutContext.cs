using System.Collections.Generic;

namespace ExpandedLib.Structures;

/// <summary>What a layout is checked against: the block's footprint, the stage names of its definition
/// and the element names of its shape.</summary>
/// <param name="Footprint">The cells the block occupies, north frame, the principal at (0, 0, 0).</param>
/// <param name="StageNames">The construction stage names of the definition, in stage order: the stage at
/// index <c>i</c> is stage <c>i</c> of <c>CurrentCompletedStage</c>. Empty for a block with no stages.</param>
/// <param name="Elements">The names of every element of the block's shape, at any depth.</param>
public sealed record LayoutContext(
  IReadOnlySet<(int X, int Y, int Z)> Footprint,
  IReadOnlyList<string> StageNames,
  IReadOnlySet<string> Elements
);
