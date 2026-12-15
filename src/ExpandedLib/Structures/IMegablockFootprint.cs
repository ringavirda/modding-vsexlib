using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>A block that reserves filler cells around its principal cell and shows that footprint while its
/// item is held. A block that implements it is previewed by <see cref="CollectibleBehaviorMegablockPreview"/>;
/// <see cref="BlockFilledMegastructure"/> implements it, and a <see cref="Networks.BlockNetworkNode"/> that
/// implements it attaches the preview itself when it loads on the client.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IMegablockFootprint {
  /// <summary>The variant a placement of this block by <paramref name="byPlayer"/> puts down.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="byPlayer">The player placing.</param>
  /// <param name="blockSel">The placement selection: already offset across the face when the aimed block is
  /// not replaceable, with <c>DidOffset</c> set as vanilla sets it.</param>
  /// <returns>The block the placement puts down; null when that variant is missing.</returns>
  Block? PlacedBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel
  );

  /// <summary>The footprint cells a principal at <paramref name="pos"/> takes in
  /// <paramref name="world"/>, the principal's own cell included or not as the block's placement fills it.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="pos">The principal cell, in world coordinates.</param>
  /// <returns>A new list of world positions; empty when the block reserves none.</returns>
  List<FillerCell> ReservedCellsAt(IWorldAccessor world, BlockPos pos);

  /// <summary>How many cells above the placing cell the principal stands, so that a block whose principal is not
  /// in its bottom row is placed by that row: the aimed cell is the centre of the bottom row, whatever the
  /// block's lowest filler is. The preview and the placement both read it.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="placing">The placing cell, already offset across the aimed face.</param>
  /// <returns>Cells, 0 or more; 0 by default, where the principal stands in the placing cell.</returns>
  int PlacingLift(IWorldAccessor world, BlockPos placing) => 0;

  /// <summary>The cell a block stands in once placed at <paramref name="placing"/>: the placing cell raised by
  /// <see cref="PlacingLift"/> for a block that implements this interface, else the placing cell itself. The
  /// placed-block event carries the placing cell, not this one.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="held">The block placed; null reads as an ordinary block.</param>
  /// <param name="placing">The placing cell, already offset across the aimed face.</param>
  /// <returns>A new position; <paramref name="placing"/> is not changed.</returns>
  static BlockPos Landed(
    IWorldAccessor world,
    Block? held,
    BlockPos placing
  ) =>
    held is IMegablockFootprint mega
      ? placing.UpCopy(mega.PlacingLift(world, placing))
      : placing.Copy();

  /// <summary>Whether a principal at <paramref name="pos"/> finds room for its fillers.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="pos">The principal cell, in world coordinates.</param>
  /// <returns>False when the placement would be refused; the preview then shows every cell refused when no
  /// single cell is to blame.</returns>
  bool HasRoomAt(IWorldAccessor world, BlockPos pos);

  /// <summary>Whether the held block's preview draws the block <see cref="PlacedBlock"/> returns, as it will
  /// stand, translucent at the placing cell, instead of tinting the footprint.</summary>
  bool PreviewsPlacedShape { get; }

  /// <summary>Whether the click of the held block on <paramref name="selection"/> acts on the aimed block
  /// instead of placing, so the preview shows nothing there. A sneaking player places first, so the preview is
  /// not hidden for one.</summary>
  /// <param name="world">The world the aim is in; read only.</param>
  /// <param name="player">The player aiming.</param>
  /// <param name="selection">The block looked at.</param>
  /// <returns>True when the held block's own interaction claims the aim; false for a block whose click places
  /// it, the default.</returns>
  bool ClaimsAim(
    IWorldAccessor world,
    IPlayer player,
    BlockSelection selection
  ) => false;
}
