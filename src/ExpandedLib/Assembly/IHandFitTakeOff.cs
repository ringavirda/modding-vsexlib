using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Assembling;

/// <summary>
/// Implemented by a block that lets one part fitted by hand onto it be taken off alone, with the tool in the main hand and sneak held, before the whole piece comes off. Served for a block fitted through <see cref="IHandFitTarget"/> as for an <see cref="IHandFitCellTarget"/>.
/// </summary>
public interface IHandFitTakeOff {
  /// <summary>What a fit already made at the point gives back; asked on the client for the take-off line and on the server before the take-off.</summary>
  /// <param name="accessor">The accessor of the world the block stands in.</param>
  /// <param name="principal">The principal's cell.</param>
  /// <param name="at">The cell aimed and the hit in it.</param>
  /// <returns>The removal; null when no fitted part stands at the point, which leaves the click to the block's other take-off.</returns>
  HandFitRemoval? FittedAt(
    IBlockAccessor accessor,
    BlockPos principal,
    HandFitPoint at
  );

  /// <summary>Takes the fitted part at the point off, without returning anything: the server gives <see cref="HandFitRemoval.Parts"/> and the fasteners to the player.</summary>
  /// <param name="world">The server world.</param>
  /// <param name="principal">The principal's cell.</param>
  /// <param name="at">The cell aimed and the hit in it.</param>
  /// <param name="player">The player taking it off.</param>
  /// <returns>True when the part was taken off; false, with nothing changed, when it was not.</returns>
  bool TakeOff(
    IWorldAccessor world,
    BlockPos principal,
    HandFitPoint at,
    IPlayer player
  );
}
