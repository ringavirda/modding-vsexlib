#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.DevTools;

/// <summary>The solid and fluid block ids of a recording's box as they stood at the last read, and the chunks the
/// game said changed since. A <c>touched</c> recording holds only the cells its actions named.</summary>
internal sealed class RecorderCells
{
  /// <summary>One cell whose block id differs from the last read.</summary>
  internal readonly record struct Change(
    RecorderPos At,
    string Layer,
    int Old,
    int New
  );

  private const int Chunk = 32;
  private const int Solid = BlockLayersAccess.SolidBlocks;
  private const int Fluid = BlockLayersAccess.Fluid;
  private const int Wide = 33;
  private const int Tall = 33;
  private const int Reach = 16;
  private const int Below = 16;

  private readonly IBlockAccessor accessor;
  private readonly RecorderPos origin;
  private readonly Action<RecorderPos, int>? solidSeen;
  private readonly int[]? solid;
  private readonly int[]? fluid;
  private readonly Dictionary<RecorderPos, (int Solid, int Fluid)>? held;
  private readonly HashSet<(int, int, int)> dirty = [];
  private readonly HashSet<(int, int, int)> rebase = [];
  private readonly HashSet<(int, int, int)> holding = [];
  private readonly object gate = new();

  /// <summary>Reads the box around <paramref name="origin"/>, x and z from -16 to +16 and y from -16 to +16, or
  /// holds nothing yet when <paramref name="touchedOnly"/>. A chunk that is not loaded reads as air until it is
  /// rebaselined.</summary>
  /// <param name="solidSeen">Called with the cell and its block id for every solid layer cell this reads that
  /// differs from the last read, the player's own cells and the first read included.</param>
  public RecorderCells(
    IBlockAccessor accessor,
    RecorderPos origin,
    bool touchedOnly,
    Action<RecorderPos, int>? solidSeen = null
  )
  {
    this.accessor = accessor;
    this.origin = origin;
    this.solidSeen = solidSeen;
    if (touchedOnly)
    {
      held = [];
      return;
    }
    solid = new int[Wide * Tall * Wide];
    fluid = new int[Wide * Tall * Wide];
    foreach ((int cx, int cy, int cz) in BoxChunks())
      if (!ReadChunk(cx, cy, cz, null, null))
        rebase.Add((cx, cy, cz));
  }

  /// <summary>Whether the cell at <paramref name="at"/> lies in the box.</summary>
  public bool InBox(RecorderPos at) =>
    Math.Abs(at.X - origin.X) <= Reach
    && Math.Abs(at.Z - origin.Z) <= Reach
    && at.Y >= origin.Y - Below
    && at.Y < origin.Y - Below + Tall;

  /// <summary>Starts holding the cell at <paramref name="at"/> of a <c>touched</c> recording as it reads now; does
  /// nothing when it is held or the recording holds the whole box.</summary>
  public void Hold(RecorderPos at)
  {
    if (held == null || held.ContainsKey(at))
      return;
    int id = Id(at, Solid);
    held[at] = (id, Id(at, Fluid));
    solidSeen?.Invoke(at, id);
    lock (gate)
      holding.Add((at.X >> 5, at.Y >> 5, at.Z >> 5));
  }

  /// <summary>Notes that the game marked the chunk dirty. Safe on any thread.</summary>
  public void MarkDirty(int cx, int cy, int cz)
  {
    if (!Concerns(cx, cy, cz))
      return;
    lock (gate)
      dirty.Add((cx, cy, cz));
  }

  /// <summary>Notes that the chunk was loaded: its next read takes the cells as they are and reports nothing.
  /// Safe on any thread.</summary>
  public void MarkLoaded(int cx, int cy, int cz)
  {
    if (!Concerns(cx, cy, cz))
      return;
    lock (gate)
      rebase.Add((cx, cy, cz));
  }

  /// <summary>Reads the chunks marked since the last call and takes their cells as the new state.</summary>
  /// <param name="own">The cells the player's own actions changed; their new ids are taken and not
  /// reported.</param>
  /// <returns>Every other cell that differs, in no fixed order; empty when none does.</returns>
  public List<Change> Read(ISet<RecorderPos> own)
  {
    (int, int, int)[] marked;
    (int, int, int)[] loaded;
    lock (gate)
    {
      if (dirty.Count == 0 && rebase.Count == 0)
        return [];
      marked = [.. dirty];
      loaded = [.. rebase];
      dirty.Clear();
      rebase.Clear();
    }
    var changes = new List<Change>();
    foreach ((int cx, int cy, int cz) in loaded)
      if (!ReadChunk(cx, cy, cz, null, null))
        MarkLoaded(cx, cy, cz);
    foreach ((int cx, int cy, int cz) in marked)
      if (!ReadChunk(cx, cy, cz, own, changes))
        MarkLoaded(cx, cy, cz);
    return changes;
  }

  private bool Concerns(int cx, int cy, int cz)
  {
    if (held == null)
      return Intersects(cx, cy, cz);
    lock (gate)
      return holding.Contains((cx, cy, cz));
  }

  private bool Intersects(int cx, int cy, int cz) =>
    cx * Chunk <= origin.X + Reach
    && cx * Chunk + Chunk > origin.X - Reach
    && cz * Chunk <= origin.Z + Reach
    && cz * Chunk + Chunk > origin.Z - Reach
    && cy * Chunk < origin.Y - Below + Tall
    && cy * Chunk + Chunk > origin.Y - Below;

  private static bool InChunk(RecorderPos at, int cx, int cy, int cz) =>
    at.X >> 5 == cx && at.Y >> 5 == cy && at.Z >> 5 == cz;

  private IEnumerable<(int, int, int)> BoxChunks()
  {
    for (int cx = (origin.X - Reach) >> 5; cx <= (origin.X + Reach) >> 5; cx++)
    for (
      int cy = (origin.Y - Below) >> 5;
      cy <= (origin.Y - Below + Tall - 1) >> 5;
      cy++
    )
    for (int cz = (origin.Z - Reach) >> 5; cz <= (origin.Z + Reach) >> 5; cz++)
      yield return (cx, cy, cz);
  }

  private int Index(RecorderPos at) =>
    ((at.Y - origin.Y + Below) * Wide + (at.Z - origin.Z + Reach)) * Wide
    + (at.X - origin.X + Reach);

  private int Id(RecorderPos at, int layer) =>
    accessor.GetChunk(at.X >> 5, at.Y >> 5, at.Z >> 5) is { } chunk
      ? chunk.UnpackAndReadBlock(LocalIndex(at), layer)
      : 0;

  private static int LocalIndex(RecorderPos at) =>
    ((at.Y & 31) * Chunk + (at.Z & 31)) * Chunk + (at.X & 31);

  // False when the chunk is not loaded.
  private bool ReadChunk(
    int cx,
    int cy,
    int cz,
    ISet<RecorderPos>? own,
    List<Change>? changes
  )
  {
    IWorldChunk? chunk = accessor.GetChunk(cx, cy, cz);
    if (chunk == null)
      return false;
    if (held != null)
    {
      foreach (RecorderPos at in held.Keys.ToArray())
        if (InChunk(at, cx, cy, cz))
        {
          int index = LocalIndex(at);
          (int s, int f) = held[at];
          int ns = chunk.UnpackAndReadBlock(index, Solid);
          int nf = chunk.UnpackAndReadBlock(index, Fluid);
          held[at] = (ns, nf);
          if (ns != s)
            solidSeen?.Invoke(at, ns);
          Report(at, s, f, ns, nf, own, changes);
        }
      return true;
    }
    int x0 = Math.Max(cx * Chunk, origin.X - Reach);
    int x1 = Math.Min(cx * Chunk + Chunk - 1, origin.X + Reach);
    int y0 = Math.Max(cy * Chunk, origin.Y - Below);
    int y1 = Math.Min(cy * Chunk + Chunk - 1, origin.Y - Below + Tall - 1);
    int z0 = Math.Max(cz * Chunk, origin.Z - Reach);
    int z1 = Math.Min(cz * Chunk + Chunk - 1, origin.Z + Reach);
    for (int y = y0; y <= y1; y++)
    for (int z = z0; z <= z1; z++)
    for (int x = x0; x <= x1; x++)
    {
      var at = new RecorderPos(x, y, z);
      int index = LocalIndex(at);
      int ns = chunk.UnpackAndReadBlock(index, Solid);
      int nf = chunk.UnpackAndReadBlock(index, Fluid);
      int cell = Index(at);
      int s = solid![cell];
      int f = fluid![cell];
      if (ns == s && nf == f)
        continue;
      solid[cell] = ns;
      fluid[cell] = nf;
      if (ns != s)
        solidSeen?.Invoke(at, ns);
      Report(at, s, f, ns, nf, own, changes);
    }
    return true;
  }

  private static void Report(
    RecorderPos at,
    int s,
    int f,
    int ns,
    int nf,
    ISet<RecorderPos>? own,
    List<Change>? changes
  )
  {
    if (changes == null || own.Contains(at))
      return;
    if (ns != s)
      changes.Add(new Change(at, "solid", s, ns));
    if (nf != f)
      changes.Add(new Change(at, "fluid", f, nf));
  }
}
#endif
