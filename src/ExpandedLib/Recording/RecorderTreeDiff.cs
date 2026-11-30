#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Recording;

/// <summary>The block entities of a recording's box and what changed in the trees of the Expanded ones. An Expanded
/// block is one of the <c>exlib</c> domain or of a loaded mod that depends on <c>exlib</c>.</summary>
internal sealed class RecorderTreeDiff
{
  private const int Slices = 10;
  private const int LeafMax = 256;

  private sealed class Tracked(int slot, string code)
  {
    public int Slot { get; } = slot;
    public string Code { get; } = code;
    public Dictionary<string, string>? Baseline { get; set; }
  }

  private readonly IWorldAccessor world;
  private readonly IBlockAccessor accessor;
  private readonly RecorderPos origin;
  private readonly RecorderCaps caps;
  private readonly HashSet<string> family;
  private readonly Dictionary<RecorderPos, Tracked> trees = [];
  private readonly HashSet<RecorderPos> entities = [];
  private readonly HashSet<RecorderPos> untracked = [];
  private int nextSlot;

  public RecorderTreeDiff(ICoreAPI api, RecorderPos origin, RecorderCaps caps)
  {
    world = api.World;
    accessor = api.World.BlockAccessor;
    this.origin = origin;
    this.caps = caps;
    family =
    [
      "exlib",
      .. api
        .ModLoader.Mods.Where(mod =>
          mod.Info.Dependencies.Any(d => d.ModID == "exlib")
        )
        .Select(mod => mod.Info.ModID),
    ];
  }

  /// <summary>Every cell in the recorded area whose block has a block entity, of any domain.</summary>
  public IEnumerable<RecorderPos> Entities => entities;

  /// <summary>Takes in the block now at <paramref name="at"/>: starts or stops tracking its block entity. An Expanded
  /// block entity is tracked up to <see cref="RecorderCaps.TrackedTrees"/> cells.</summary>
  public void Seen(RecorderPos at, int blockId)
  {
    Forget(at);
    Block? block = blockId == 0 ? null : world.GetBlock(blockId);
    if (block?.EntityClass == null)
      return;
    entities.Add(at);
    if (!family.Contains(block.Code.Domain))
      return;
    if (trees.Count >= RecorderCaps.TrackedTrees)
    {
      untracked.Add(at);
      caps.UntrackedTrees = untracked.Count;
      return;
    }
    trees[at] = new Tracked(nextSlot++ % Slices, block.Code.ToString())
    {
      Baseline = Flat(at),
    };
  }

  /// <summary>Takes the tree at <paramref name="at"/> as it is now as the one later samples compare against;
  /// does nothing when the cell is not tracked.</summary>
  public void Rebaseline(RecorderPos at)
  {
    if (trees.TryGetValue(at, out Tracked? tracked))
      tracked.Baseline = Flat(at) ?? tracked.Baseline;
  }

  private void Forget(RecorderPos at)
  {
    trees.Remove(at);
    entities.Remove(at);
    if (untracked.Remove(at))
      caps.UntrackedTrees = untracked.Count;
  }

  private Dictionary<string, string>? Flat(RecorderPos at) =>
    RecorderTrees.Flat(accessor, new BlockPos(at.X, at.Y, at.Z));

  /// <summary>Reads the tracked block entities of one slice of ten and compares each with its last tree. Every
  /// tracked block entity falls in one slice, so it is read once in ten passes.</summary>
  /// <param name="pass">The listener pass's number; its remainder by ten picks the slice.</param>
  /// <returns>The fields of a <c>tree</c> entry; null when no sampled tree changed or the recording's total of
  /// path changes is spent.</returns>
  public JObject? Sample(int pass)
  {
    int slice = pass % Slices;
    var rows = new JArray();
    bool reached = false;
    foreach ((RecorderPos at, Tracked tracked) in trees)
    {
      if (tracked.Slot != slice)
        continue;
      Dictionary<string, string>? now = Flat(at);
      if (now == null)
        continue;
      Dictionary<string, string>? was = tracked.Baseline;
      tracked.Baseline = now;
      if (was == null)
        continue;
      List<JObject> changes = Changes(was, now);
      if (changes.Count == 0)
        continue;
      (int write, int left, bool spent) = caps.Trees.Take(changes.Count);
      reached |= spent;
      if (write == 0)
        continue;
      var row = new JObject
      {
        ["at"] = new JArray(at.X - origin.X, at.Y - origin.Y, at.Z - origin.Z),
        ["code"] = tracked.Code,
        ["changes"] = new JArray(changes.GetRange(0, write)),
      };
      if (left > 0)
        row["truncated"] = left;
      rows.Add(row);
    }
    if (rows.Count == 0)
      return null;
    var fields = new JObject { ["trees"] = rows };
    if (reached)
      fields["capped"] = "recording";
    return fields;
  }

  private static List<JObject> Changes(
    Dictionary<string, string> was,
    Dictionary<string, string> now
  )
  {
    var changes = new List<JObject>();
    foreach (
      string path in was.Keys.Union(now.Keys).Order(StringComparer.Ordinal)
    )
    {
      bool had = was.TryGetValue(path, out string? old);
      bool has = now.TryGetValue(path, out string? current);
      if (had && has && old == current)
        continue;
      var change = new JObject { ["path"] = path };
      if (had)
        change["old"] = Leaf(old!);
      if (has)
        change["new"] = Leaf(current!);
      changes.Add(change);
    }
    return changes;
  }

  private static JToken Leaf(string json)
  {
    JToken token = JToken.Parse(json);
    int length =
      token.Type == JTokenType.String ? ((string)token!).Length : json.Length;
    return length > LeafMax ? new JObject { ["omitted"] = length } : token;
  }
}
#endif
