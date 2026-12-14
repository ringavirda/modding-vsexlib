#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.DevTools;

/// <summary>The solid block ids of the chunks around the player as they stood at the last read, so a block that
/// changed near the player with no action of theirs (a blast, a collapse) can be reported with its old
/// code.</summary>
internal sealed class RecorderNearBlocks
{
  /// <summary>One cell near the player whose block id differs from the last read.</summary>
  internal readonly record struct Change(RecorderPos At, int Old, int New);

  /// <summary>The distance (blocks, on each axis) from the player within which a changed cell is
  /// reported.</summary>
  public const int Radius = 16;

  private const int Chunk = 32;
  private const int Solid = BlockLayersAccess.SolidBlocks;

  private readonly IBlockAccessor accessor;
  private readonly System.Func<RecorderPos> player;
  private readonly Dictionary<(int, int, int), int[]> snapshots = [];
  private readonly HashSet<(int, int, int)> watched = [];
  private readonly HashSet<(int, int, int)> dirty = [];
  private readonly HashSet<(int, int, int)> reloaded = [];
  private readonly object gate = new();

  /// <summary>Takes the chunks within <see cref="Radius"/> of the player as the state to diff against.</summary>
  /// <param name="accessor">The world's block accessor.</param>
  /// <param name="player">The player's feet block, absolute; read on the main thread.</param>
  public RecorderNearBlocks(
    IBlockAccessor accessor,
    System.Func<RecorderPos> player
  )
  {
    this.accessor = accessor;
    this.player = player;
    Watch(player());
  }

  /// <summary>Notes that the game marked the chunk dirty. Safe on any thread.</summary>
  public void MarkDirty(int cx, int cy, int cz)
  {
    lock (gate)
      if (watched.Contains((cx, cy, cz)))
        dirty.Add((cx, cy, cz));
  }

  /// <summary>Notes that the chunk was loaded: its snapshot is taken again. Safe on any thread.</summary>
  public void MarkLoaded(int cx, int cy, int cz)
  {
    lock (gate)
      if (watched.Contains((cx, cy, cz)))
        reloaded.Add((cx, cy, cz));
  }

  /// <summary>Reads the chunks marked dirty since the last call and takes their cells as the new state.</summary>
  /// <param name="own">The cells the player's own actions changed; not reported.</param>
  /// <param name="covered">Cells another entry kind already reports; not reported.</param>
  /// <returns>The cells within <see cref="Radius"/> of the player that differ, nearest first; empty when
  /// none does.</returns>
  public List<Change> Read(
    ISet<RecorderPos> own,
    System.Func<RecorderPos, bool> covered
  )
  {
    (int, int, int)[] marked;
    (int, int, int)[] loaded;
    lock (gate)
    {
      marked = [.. dirty];
      loaded = [.. reloaded];
      dirty.Clear();
      reloaded.Clear();
    }
    foreach ((int, int, int) key in loaded)
      snapshots.Remove(key);
    RecorderPos at = player();
    Watch(at);
    var changes = new List<Change>();
    foreach ((int cx, int cy, int cz) in marked)
    {
      if (
        !snapshots.TryGetValue((cx, cy, cz), out int[]? known)
        || accessor.GetChunk(cx, cy, cz) is not { } chunk
      )
        continue;
      for (int i = 0; i < known.Length; i++)
      {
        int id = chunk.UnpackAndReadBlock(i, Solid);
        if (id == known[i])
          continue;
        int old = known[i];
        known[i] = id;
        var cell = new RecorderPos(
          cx * Chunk + (i & 31),
          cy * Chunk + (i >> 10),
          cz * Chunk + ((i >> 5) & 31)
        );
        if (
          Math.Abs(cell.X - at.X) <= Radius
          && Math.Abs(cell.Y - at.Y) <= Radius
          && Math.Abs(cell.Z - at.Z) <= Radius
          && !own.Contains(cell)
          && !covered(cell)
        )
          changes.Add(new Change(cell, old, id));
      }
    }
    return [.. changes.OrderBy(c => Distance(c.At, at))];
  }

  private static long Distance(RecorderPos a, RecorderPos b)
  {
    long dx = a.X - b.X;
    long dy = a.Y - b.Y;
    long dz = a.Z - b.Z;
    return dx * dx + dy * dy + dz * dz;
  }

  private void Watch(RecorderPos at)
  {
    int x0 = (at.X - Radius) >> 5;
    int x1 = (at.X + Radius) >> 5;
    int y0 = (at.Y - Radius) >> 5;
    int y1 = (at.Y + Radius) >> 5;
    int z0 = (at.Z - Radius) >> 5;
    int z1 = (at.Z + Radius) >> 5;
    foreach ((int, int, int) key in snapshots.Keys.ToArray())
      if (
        key.Item1 < x0 - 1
        || key.Item1 > x1 + 1
        || key.Item2 < y0 - 1
        || key.Item2 > y1 + 1
        || key.Item3 < z0 - 1
        || key.Item3 > z1 + 1
      )
        snapshots.Remove(key);
    for (int cx = x0; cx <= x1; cx++)
    for (int cy = y0; cy <= y1; cy++)
    for (int cz = z0; cz <= z1; cz++)
    {
      if (
        snapshots.ContainsKey((cx, cy, cz))
        || accessor.GetChunk(cx, cy, cz) is not { } chunk
      )
        continue;
      var ids = new int[Chunk * Chunk * Chunk];
      for (int i = 0; i < ids.Length; i++)
        ids[i] = chunk.UnpackAndReadBlock(i, Solid);
      snapshots[(cx, cy, cz)] = ids;
    }
    lock (gate)
    {
      watched.Clear();
      watched.UnionWith(snapshots.Keys);
    }
  }
}
#endif
