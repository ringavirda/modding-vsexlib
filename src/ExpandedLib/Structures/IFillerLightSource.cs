using System.ComponentModel;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Optional contract for a principal block whose filler cells give light, such as a furnace
/// whose fire shows at the cells the fire fills. A principal without it leaves its filler cells dark.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IFillerLightSource {
  /// <summary>Called by <c>BlockStructureFiller.GetLightHsv</c> on both sides, whenever the game asks what a
  /// filler cell of this principal emits: on a light update and when the client builds a chunk mesh.</summary>
  /// <param name="blockAccessor">The accessor the game lit the cell through.</param>
  /// <param name="principalPos">Position of this principal block.</param>
  /// <param name="fillerPos">Position of the filler cell being lit.</param>
  /// <param name="stack">The item stack being lit, or null when a placed block is asked.</param>
  /// <returns>The HSV the cell emits, as hue, saturation and brightness bytes; brightness 0 for a dark
  /// cell. The array is passed to the game as is, so it is never null or empty, and the filler does not
  /// fall back to the base light for it.</returns>
  byte[] GetFillerLightHsv(
    IBlockAccessor blockAccessor,
    BlockPos principalPos,
    BlockPos fillerPos,
    ItemStack? stack
  );
}
