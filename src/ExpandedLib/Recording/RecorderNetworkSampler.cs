#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Networks;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Recording;

/// <summary>The speed and torque of the networks in a recording's area, and when a network's reading moved past what
/// the last row said.</summary>
internal sealed class RecorderNetworkSampler(
  ICoreAPI api,
  System.Func<RecorderPos, bool> concerns,
  System.Func<IEnumerable<RecorderPos>> blockEntities
)
{
  private const double Relative = 0.02;
  private const double Floor = 0.01;

  private readonly record struct Reading(
    string Type,
    double Speed,
    double Torque
  );

  private readonly Dictionary<string, Reading> last = [];

  /// <summary>Reads every network with a node the recording concerns: an exlib network that implements
  /// <see cref="IRecordedRun"/>, and the vanilla mechanical network of each block entity cell given by the
  /// constructor's source. A network is written the first time it is seen, when its speed or torque moved
  /// by more than 2% of the larger reading and more than 0.01 against its last row, and once with
  /// <c>gone</c> when it is no longer seen.</summary>
  /// <param name="budget">The recording's limit on network rows.</param>
  /// <returns>The fields of a <c>networks</c> entry; null when no row is due or <paramref name="budget"/> is
  /// spent.</returns>
  public JObject? Sample(RecorderCaps.Budget budget)
  {
    Dictionary<string, Reading> seen = Read();
    var rows = new List<JObject>();
    foreach ((string id, Reading now) in seen)
    {
      if (
        last.TryGetValue(id, out Reading was)
        && !Moved(was.Speed, now.Speed)
        && !Moved(was.Torque, now.Torque)
      )
        continue;
      last[id] = now;
      rows.Add(
        new JObject
        {
          ["id"] = id,
          ["type"] = now.Type,
          ["speed"] = Math.Round(now.Speed, 3),
          ["torque"] = Math.Round(now.Torque, 3),
        }
      );
    }
    foreach (string id in last.Keys.Where(id => !seen.ContainsKey(id)).ToList())
    {
      rows.Add(
        new JObject
        {
          ["id"] = id,
          ["type"] = last[id].Type,
          ["gone"] = true,
        }
      );
      last.Remove(id);
    }
    if (rows.Count == 0)
      return null;
    (int write, int left, bool reached) = budget.Take(rows.Count);
    if (write == 0)
      return null;
    var fields = new JObject
    {
      ["networks"] = new JArray(rows.GetRange(0, write)),
    };
    if (left > 0)
      fields["truncated"] = left;
    if (reached)
      fields["capped"] = "recording";
    return fields;
  }

  private static bool Moved(double was, double now) =>
    Math.Abs(now - was)
    > Math.Max(Relative * Math.Max(Math.Abs(was), Math.Abs(now)), Floor);

  private Dictionary<string, Reading> Read()
  {
    var seen = new Dictionary<string, Reading>();
    BlockNetworkModSystem? system =
      api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    if (system != null)
      foreach (BlockNetwork network in system.AllNetworks)
        if (
          network is IRecordedRun run
          && network.Nodes.Any(pos =>
            concerns(new RecorderPos(pos.X, pos.Y, pos.Z))
          )
        )
          seen[network.Id.ToString("N")] = new Reading(
            network.NetworkType,
            run.SpeedRadS,
            run.TorqueNm
          );
    foreach (RecorderPos at in blockEntities())
    {
      BlockEntity? be = api.World.BlockAccessor.GetBlockEntity(
        new BlockPos(at.X, at.Y, at.Z)
      );
      if (RecorderNetworks.Mechanical(be) is not { } mechanical)
        continue;
      string id = "mechanical:" + (string?)mechanical["id"];
      seen.TryAdd(
        id,
        new Reading(
          "mechanical",
          (double)mechanical["speed"]!,
          (double)mechanical["torque"]!
        )
      );
    }
    return seen;
  }
}
#endif
