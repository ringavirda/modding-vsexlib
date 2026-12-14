#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace ExpandedLib.Recording;

/// <summary>The item entities that spawned or despawned inside a recording's box since the last drain.</summary>
internal sealed class RecorderItems(
  RecorderPos origin,
  System.Func<RecorderPos, bool> inBox
)
{
  private readonly record struct Row(
    bool Spawned,
    long Id,
    double[] At,
    string Code,
    int Count,
    string? Reason
  );

  private readonly ConcurrentQueue<Row> queue = new();

  /// <summary>Whether a row waits for <see cref="Drain"/>.</summary>
  public bool Any => !queue.IsEmpty;

  /// <summary>Queues <paramref name="entity"/> as spawned when it is an item entity inside the box. Safe on any
  /// thread.</summary>
  public void Spawned(Entity entity) => Queue(entity, true, null);

  /// <summary>Queues <paramref name="entity"/> as despawned for <paramref name="reason"/> when it is an item entity
  /// inside the box. Safe on any thread.</summary>
  public void Despawned(Entity entity, EnumDespawnReason reason) =>
    Queue(entity, false, reason.ToString());

  private void Queue(Entity entity, bool spawned, string? reason)
  {
    if (entity is not EntityItem item)
      return;
    if (item.Itemstack?.Collectible is not { } collectible)
      return;
    var pos = item.Pos;
    var cell = new RecorderPos(
      (int)Math.Floor(pos.X),
      (int)Math.Floor(pos.Y),
      (int)Math.Floor(pos.Z)
    );
    if (!inBox(cell))
      return;
    queue.Enqueue(
      new Row(
        spawned,
        item.EntityId,
        [
          Math.Round(pos.X - origin.X, 2),
          Math.Round(pos.Y - origin.Y, 2),
          Math.Round(pos.Z - origin.Z, 2),
        ],
        collectible.Code.ToString(),
        item.Itemstack.StackSize,
        reason
      )
    );
  }

  /// <summary>Takes the queued rows as the fields of an <c>items</c> entry.</summary>
  /// <param name="budget">The recording's limit on item rows.</param>
  /// <returns>Null when no row is queued or <paramref name="budget"/> is spent; else <c>spawned</c> and
  /// <c>despawned</c> (each only when it holds rows) and <c>capped</c> and <c>truncated</c> when they apply.</returns>
  public JObject? Drain(RecorderCaps.Budget budget)
  {
    var rows = new List<Row>();
    while (queue.TryDequeue(out Row row))
      rows.Add(row);
    if (rows.Count == 0)
      return null;
    (int write, int left, bool reached) = budget.Take(rows.Count);
    if (write == 0)
      return null;
    var spawned = new JArray();
    var despawned = new JArray();
    foreach (Row row in rows.GetRange(0, write))
    {
      var json = new JObject
      {
        ["id"] = row.Id,
        ["at"] = new JArray(row.At[0], row.At[1], row.At[2]),
        ["code"] = row.Code,
        ["count"] = row.Count,
      };
      if (row.Spawned)
        spawned.Add(json);
      else
      {
        json["reason"] = row.Reason;
        despawned.Add(json);
      }
    }
    var fields = new JObject();
    if (spawned.Count > 0)
      fields["spawned"] = spawned;
    if (despawned.Count > 0)
      fields["despawned"] = despawned;
    if (left > 0)
      fields["truncated"] = left;
    if (reached)
      fields["capped"] = "recording";
    return fields;
  }
}
#endif
