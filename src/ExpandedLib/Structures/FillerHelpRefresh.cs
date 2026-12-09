using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Keeps the interaction help of a filler cell the player looks at current with its principal.
/// The game recomposes the help only when a block changes at the selected position, and a principal's
/// update fires at the principal's own.</summary>
internal sealed class FillerHelpRefresh : ModSystem {
  public override bool ShouldLoad(EnumAppSide forSide) =>
    forSide == EnumAppSide.Client;

  public override void StartClientSide(ICoreClientAPI api) =>
    api.Event.BlockChanged += (pos, _) => OnBlockChanged(api, pos);

  /// <summary>Marks the selected filler cell dirty when <paramref name="pos"/> is its principal.</summary>
  internal static void OnBlockChanged(ICoreClientAPI capi, BlockPos pos) {
    BlockSelection? sel = capi.World.Player?.CurrentBlockSelection;
    if (sel == null || sel.Position.Equals(pos))
      return;
    if (
      capi.World.BlockAccessor.GetBlockEntity(sel.Position)
        is BlockEntityStructureFiller { Principal: { } principal }
      && principal.Equals(pos)
    )
      capi.World.BlockAccessor.MarkBlockDirty(sel.Position);
  }
}
