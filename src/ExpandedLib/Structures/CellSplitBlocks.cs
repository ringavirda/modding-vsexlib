using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Which blocks of the loaded mods may give selection boxes reaching past their cell, and the
/// indexing of those blocks into <see cref="FreeCellReach"/> where no block entity initialises to do it:
/// when one is placed, removed, changed or loads in a chunk. Blocks of the game's own domain are never
/// judged.</summary>
internal static class CellSplitBlocks {
  private const string GameDomain = "game";
  private const float Margin = 1e-4f;

  private static readonly ConditionalWeakTable<Block, object> Judged = new();
  private static readonly ConditionalWeakTable<IWorldAccessor, int[]> Ids =
    new();
  private static readonly object Yes = new();
  private static readonly object No = new();

  /// <summary>Whether <paramref name="block"/> is of a mod's domain and either has a static selection box
  /// over a cell it does not stand in or overrides <c>GetSelectionBoxes</c>. Decided once per block.</summary>
  internal static bool Gives(Block block) {
    if (block.Id == 0 || block.Code == null || block.Code.Domain == GameDomain)
      return false;
    if (Judged.TryGetValue(block, out object? known))
      return known == Yes;
    bool gives =
      Overhangs(block.SelectionBoxes)
      || OverridesBoxes(block)
      || block is IFillerHost;
    Judged.AddOrUpdate(block, gives ? Yes : No);
    return gives;
  }

  internal static bool Overhangs(Cuboidf[]? boxes) {
    foreach (Cuboidf box in boxes ?? [])
      foreach (Vec3i cell in Covered(box))
        if (cell.X != 0 || cell.Y != 0 || cell.Z != 0)
          return true;
    return false;
  }

  /// <summary>The cells <paramref name="box"/>, in blocks from its own cell's min corner, covers beyond a margin of
  /// 1e-4 block at each face, so a box that meets a face to within float error stays in its cell.</summary>
  /// <returns>Offsets from the box's own cell; empty for a box thinner than the margin.</returns>
  internal static IEnumerable<Vec3i> Covered(Cuboidf box) =>
    ControlBoxes.CellsOf(
      new Cuboidf(
        box.X1 + Margin,
        box.Y1 + Margin,
        box.Z1 + Margin,
        box.X2 - Margin,
        box.Y2 - Margin,
        box.Z2 - Margin
      )
    );

  private static bool OverridesBoxes(Block block) =>
    block
      .GetType()
      .GetMethod(
        nameof(Block.GetSelectionBoxes),
        BindingFlags.Public | BindingFlags.Instance,
        null,
        [typeof(IBlockAccessor), typeof(BlockPos)],
        null
      )
      ?.DeclaringType != typeof(Block);

  /// <summary>Indexes the block at <paramref name="pos"/> again, its filler cells included, after a structure
  /// placed them: <see cref="FreeCellReach.Refresh"/> for a block that <see cref="Gives"/> boxes, else
  /// <see cref="FreeCellReach.Track"/>.</summary>
  internal static void Restand(IBlockAccessor accessor, BlockPos pos) {
    if (Gives(accessor.GetBlock(pos)))
      FreeCellReach.Refresh(accessor, pos);
    else
      FreeCellReach.Track(accessor, pos);
  }

  /// <summary>Indexes <paramref name="pos"/> when the block there <see cref="Gives"/> boxes.</summary>
  internal static void Track(IBlockAccessor accessor, BlockPos pos) {
    Block block = accessor.GetBlock(pos);
    if (Gives(block))
      FreeCellReach.Track(accessor, pos);
    else if (block.Id == 0)
      FreeCellReach.Forget(pos);
  }

  /// <summary>Indexes every block in <paramref name="chunk"/> that <see cref="Gives"/> boxes and has no
  /// block entity, whose initialisation would index it.</summary>
  /// <param name="world">Reads the registry and the blocks.</param>
  /// <param name="chunkX">The chunk's x index.</param>
  /// <param name="chunkY">The chunk's y index, dimension included.</param>
  /// <param name="chunkZ">The chunk's z index.</param>
  /// <param name="chunk">The loaded chunk.</param>
  /// <returns>How many blocks were handed to <see cref="FreeCellReach.Track"/>.</returns>
  internal static int Scan(
    IWorldAccessor world,
    int chunkX,
    int chunkY,
    int chunkZ,
    IWorldChunk? chunk
  ) {
    int[] ids = IdsOf(world);
    if (ids.Length == 0 || chunk?.Data == null)
      return 0;
    HashSet<int> present = [.. ids.Where(chunk.Data.ContainsBlock)];
    if (present.Count == 0)
      return 0;
    int size = GlobalConstants.ChunkSize;
    int found = 0;
    for (int i = 0; i < size * size * size; i++) {
      if (!present.Contains(chunk.Data[i]))
        continue;
      int y = chunkY * size + i / (size * size);
      var pos = new BlockPos(
        chunkX * size + i % size,
        y % BlockPos.DimensionBoundary,
        chunkZ * size + i / size % size,
        y / BlockPos.DimensionBoundary
      );
      FreeCellReach.Track(world.BlockAccessor, pos);
      found++;
    }
    return found;
  }

  private static int[] IdsOf(IWorldAccessor world) =>
    Ids.GetValue(
      world,
      w =>
        [
          .. w
            .Blocks.Where(b => b != null && b.EntityClass == null && Gives(b))
            .Select(b => b.Id),
        ]
    );
}
