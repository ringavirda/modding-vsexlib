using System.Diagnostics.CodeAnalysis;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>How far a stack part way through a process has come.</summary>
/// <param name="Output">Full code of what the process ends in.</param>
/// <param name="Done">Units done. From 0 up to <paramref name="Total"/>.</param>
/// <param name="Total">Units the process takes. Above 0.</param>
/// <param name="UnitKey">Full lang key of the unit's word, e.g. <c>exlib:progress-unit-steps</c>.</param>
/// <param name="NextText">The next step as the station words it, already translated.</param>
/// <param name="NextTool">Name of the tool the next step is worked with, or null for none.</param>
public sealed record ProgressState(
  string Output,
  int Done,
  int Total,
  string UnitKey,
  string NextText,
  string? NextTool = null
);

/// <summary>Reads the progress of the stacks one mod's stations leave part worked.</summary>
public interface IProgressReader {
  /// <summary>Whether this reader may answer for <paramref name="collectible"/>. Run once at load to choose where <see cref="ProcessTextInfo"/> is attached.</summary>
  bool Claims(CollectibleObject collectible);

  /// <summary>Reads <paramref name="stack"/>'s progress.</summary>
  /// <param name="stack">The stack under the cursor.</param>
  /// <param name="state">The progress; unset when this returns false.</param>
  /// <returns>False when the stack is not part way through a process this reader knows.</returns>
  bool TryRead(ItemStack stack, [NotNullWhen(true)] out ProgressState? state);
}
