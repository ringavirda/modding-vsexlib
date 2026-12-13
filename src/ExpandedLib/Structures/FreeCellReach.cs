using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Which structure cells reach into each free cell, so the ray and collision walks find a
/// <see cref="CellReach"/> from the free cell. A structure is indexed when its principal or one of its
/// fillers is placed or loads, on either side; an entry left by a structure that is gone answers nothing,
/// since the carrying cell is read again at use. <see cref="OwnersOf"/> is safe from any thread.</summary>
public static class FreeCellReach {
  private static readonly object Gate = new();

  // The reaching cells of each reached cell; arrays are replaced whole, never changed in place.
  private static readonly ConcurrentDictionary<
    (int X, int Y, int Z),
    (int X, int Y, int Z)[]
  > OwnersByCell = new();

  // Per indexed principal, the block id and angle it was indexed at and its reach pairs.
  private static readonly Dictionary<
    (int X, int Y, int Z),
    (int BlockId, int Angle, (BlockPos Owner, BlockPos Reached)[] Pairs)
  > Indexed = new();

  private static int _cells;

  /// <summary>Indexes the reaches of the structure whose principal stands at <paramref name="principal"/>,
  /// replacing what was indexed for that position under another block or angle. Does nothing when the block
  /// there is air, not loaded or carries no reach, or was already indexed as it stands.</summary>
  /// <param name="accessor">Reads the block at <paramref name="principal"/>.</param>
  /// <param name="principal">The principal's position, dimension included.</param>
  /// <exception cref="System.ArgumentNullException"><paramref name="accessor"/> or
  /// <paramref name="principal"/> is null.</exception>
  public static void Track(IBlockAccessor accessor, BlockPos principal) {
    System.ArgumentNullException.ThrowIfNull(accessor);
    System.ArgumentNullException.ThrowIfNull(principal);
    Block? block = accessor.GetBlock(principal);
    if (block == null || block.Id == 0 || !ControlBoxes.HasReaches(block))
      return;
    int angle = block is IFillerHost host ? host.StructureAngle : 0;
    (int X, int Y, int Z) key = Key(principal);
    lock (Gate)
      if (
        Indexed.TryGetValue(key, out var was)
        && was.BlockId == block.Id
        && was.Angle == angle
      )
        return;
    (BlockPos Owner, BlockPos Reached)[] pairs =
    [
      .. ControlBoxes.ReachesOf(block, principal),
    ];
    lock (Gate) {
      Release(key);
      Indexed[key] = (block.Id, angle, pairs);
      foreach ((BlockPos owner, BlockPos reached) in pairs)
        AddOwner(Key(reached), Key(owner));
    }
  }

  /// <summary>Drops what was indexed for the structure at <paramref name="principal"/>. Does nothing for a
  /// position that indexed none.</summary>
  /// <exception cref="System.ArgumentNullException"><paramref name="principal"/> is null.</exception>
  public static void Forget(BlockPos principal) {
    System.ArgumentNullException.ThrowIfNull(principal);
    lock (Gate)
      Release(Key(principal));
  }

  /// <summary>The cells indexed as reaching into <paramref name="cell"/>, in its dimension. Safe from any
  /// thread.</summary>
  /// <returns>New positions; empty when none reaches it.</returns>
  public static IReadOnlyList<BlockPos> OwnersOf(BlockPos cell) {
    var owners = new List<BlockPos>();
    foreach (
      (int X, int Y, int Z) owner in OwnersAt(cell.X, cell.InternalY, cell.Z)
        ?? []
    )
      owners.Add(
        new BlockPos(
          owner.X,
          owner.Y % BlockPos.DimensionBoundary,
          owner.Z,
          owner.Y / BlockPos.DimensionBoundary
        )
      );
    return owners;
  }

  /// <summary>Whether any cell is reached at all; a walk tests this before any lookup.</summary>
  internal static bool Any => Volatile.Read(ref _cells) > 0;

  /// <summary>The reaching cells of the cell at <paramref name="x"/>, internal y <paramref name="y"/>,
  /// <paramref name="z"/>, each as x, internal y and z.</summary>
  /// <returns>Null when none reaches it. The array is shared and never changed.</returns>
  internal static (int X, int Y, int Z)[]? OwnersAt(int x, int y, int z) =>
    OwnersByCell.TryGetValue((x, y, z), out var owners) ? owners : null;

  private static void AddOwner(
    (int X, int Y, int Z) cell,
    (int X, int Y, int Z) owner
  ) {
    if (!OwnersByCell.TryGetValue(cell, out var owners)) {
      OwnersByCell[cell] = [owner];
      Interlocked.Increment(ref _cells);
      return;
    }
    if (System.Array.IndexOf(owners, owner) < 0)
      OwnersByCell[cell] = [.. owners, owner];
  }

  private static void Release((int X, int Y, int Z) principal) {
    if (!Indexed.Remove(principal, out var was))
      return;
    foreach ((BlockPos owner, BlockPos reached) in was.Pairs) {
      (int X, int Y, int Z) cell = Key(reached);
      if (!OwnersByCell.TryGetValue(cell, out var owners))
        continue;
      (int X, int Y, int Z)[] left = System.Array.FindAll(
        owners,
        o => o != Key(owner)
      );
      if (left.Length == owners.Length)
        continue;
      if (left.Length > 0)
        OwnersByCell[cell] = left;
      else if (OwnersByCell.TryRemove(cell, out _))
        Interlocked.Decrement(ref _cells);
    }
  }

  private static (int X, int Y, int Z) Key(BlockPos pos) =>
    (pos.X, pos.InternalY, pos.Z);
}
