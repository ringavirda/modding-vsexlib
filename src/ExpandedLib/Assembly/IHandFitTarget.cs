using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Assembling;

/// <summary>Implemented by a block that takes an item fitted onto it by hand while it stands placed, turning into another block: the player holds the item in the main hand and the block's <see cref="HandAssemblySpec.Tool"/> in the off hand and holds the sneak and the right button over the piece.</summary>
public interface IHandFitTarget {
  /// <summary>The block the fit would make, asked on the client for the ghost and the line and on the server before anything is spent.</summary>
  /// <param name="accessor">The accessor of the world the block stands in.</param>
  /// <param name="pos">The cell of the placed block.</param>
  /// <param name="held">The stack in the player's main hand; never null, count at least 1.</param>
  /// <param name="failureCode">The placement failure code the player is shown, without the <c>game:placefailure-</c> prefix, with the arguments of its line, if any, each appended after a <c>|</c>. With a null result it names why the item does not fit here. With a block it refuses the fit: the block is shown as a ghost in the refused colour with the code, and the fit is never made. Null when the fit is accepted.</param>
  /// <returns>The block that would stand at <paramref name="pos"/>, or null when the held item does not fit here and no ghost is shown.</returns>
  Block? FitResult(
    IBlockAccessor accessor,
    BlockPos pos,
    ItemStack held,
    out string? failureCode
  );

  /// <summary>Makes the swap at <paramref name="pos"/> and takes one of the held item out of <paramref name="held"/>, unless the player is in creative. Runs on the server after the range, claim, tool and fastener checks passed and before the fasteners are spent, so a refusal here costs nothing; the target also checks here whatever only the server can see, such as a jam.</summary>
  /// <param name="world">The server world.</param>
  /// <param name="pos">The cell of the placed block.</param>
  /// <param name="player">The fitting player.</param>
  /// <param name="held">The slot of the main hand.</param>
  /// <param name="failureCode">When the result is false, the placement failure code the player is shown, without the <c>game:placefailure-</c> prefix, with the arguments of its line, if any, each appended after a <c>|</c>.</param>
  /// <returns>True when the swap was made; false, with nothing changed, when it was refused.</returns>
  bool Fit(
    IWorldAccessor world,
    BlockPos pos,
    IPlayer player,
    ItemSlot held,
    ref string failureCode
  );
}
