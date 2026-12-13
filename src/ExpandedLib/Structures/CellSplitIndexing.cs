using ExpandedLib.Blocks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Structures;

/// <summary>Indexes the blocks that give selection boxes past their cell into <see cref="FreeCellReach"/> where
/// the placement and removal patches do not see them: on the server as a chunk column loads, on the client as a
/// chunk loads and whenever a block there changes.</summary>
internal sealed class CellSplitIndexing : ModSystem {
  public override void StartServerSide(ICoreServerAPI api) =>
    api.Event.ChunkColumnLoaded += (coord, chunks) => {
      for (int y = 0; y < chunks.Length; y++)
        CellSplitBlocks.Scan(api.World, coord.X, y, coord.Y, chunks[y]);
    };

  public override void StartClientSide(ICoreClientAPI api) {
    api.Event.ChunkDirty += (coord, chunk, reason) => {
      if (reason == EnumChunkDirtyReason.NewlyLoaded)
        CellSplitBlocks.Scan(api.World, coord.X, coord.Y, coord.Z, chunk);
    };
    api.Event.BlockChanged += (pos, _) =>
      CellSplitBlocks.Track(api.World.BlockAccessor, pos);
  }
}
