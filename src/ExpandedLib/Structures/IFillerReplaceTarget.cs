using System.ComponentModel;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Optional contract for a principal block that lets a block placed by hand replace one of its filler cells, as vanilla's large gear lets a peg gear take a side cell.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IFillerReplaceTarget {
  /// <summary>Whether <paramref name="block"/> may be placed in the filler cell <paramref name="cell"/> of this principal, replacing the filler.</summary>
  /// <param name="accessor">The accessor the cells are read through.</param>
  /// <param name="principalPos">Position of this principal block.</param>
  /// <param name="cell">Position of the filler cell.</param>
  /// <param name="block">The block that would stand there.</param>
  bool TakesReplacement(
    IBlockAccessor accessor,
    BlockPos principalPos,
    BlockPos cell,
    Block block
  );
}
