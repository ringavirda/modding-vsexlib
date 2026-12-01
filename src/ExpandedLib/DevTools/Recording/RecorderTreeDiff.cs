#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.DevTools;

/// <summary>The block entities of a recording's box and what changed in the trees of the tracked ones. A tracked
/// block is one of the domains the entry providers name.</summary>
internal sealed class RecorderTreeDiff
{
  private const int Slices = 10;
  private const int LeafMax = 256;

  /// <summary>The last path segments of tree values that are clocks: a value that advances with game time by
  /// itself, so its changes say nothing about what the player did. They are never written; a later clock is one
  /// more entry.</summary>
  private static readonly HashSet<string> ClockLeaves =
  [
    "ff_cursor",
    "pm_lastHours",
  ];

  /// <summary>A float path moves a row once its change passes this share of its last written value.</summary>
  internal const double FloatRelative = 0.05;

  /// <summary>The smallest change that moves a float path, so a value near zero does not write every sample.</summary>
  internal const double FloatFloor = 0.01;

  /// <summary>Passes of the listener, 100 ms each, after which a float path that changed at all is written
  /// whatever its size: five seconds.</summary>
  internal const int FloatPasses = 50;

  private sealed class Tracked(int slot, string code)
  {
    public int Slot { get; } = slot;
    public string Code { get; } = code;
    public Dictionary<string, string>? Baseline { get; set; }
    public int BaselinePass { get; set; }
    public Dictionary<string, int> Written { get; } = [];
    public int Spent { get; set; }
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
  private int lastPass;

  public RecorderTreeDiff(
    ICoreAPI api,
    RecorderPos origin,
    RecorderCaps caps,
    IEnumerable<string> domains
  )
  {
    world = api.World;
    accessor = api.World.BlockAccessor;
    this.origin = origin;
    this.caps = caps;
    family = [.. domains];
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
      BaselinePass = lastPass,
    };
  }

  /// <summary>Takes the tree at <paramref name="at"/> as it is now as the one later samples compare against.
  /// Clock paths are left out and no float change is held back.</summary>
  /// <returns>The path changes between the previous baseline and the tree now, as a <c>tree</c> entry writes
  /// them, unbudgeted; null when the cell is not tracked, had no baseline or could not be read (the baseline is then
  /// kept).</returns>
  public List<JObject>? Rebaseline(RecorderPos at)
  {
    if (!trees.TryGetValue(at, out Tracked? tracked))
      return null;
    Dictionary<string, string>? now = Flat(at);
    if (now == null)
      return null;
    Dictionary<string, string>? was = tracked.Baseline;
    List<JObject>? changes =
      was == null ? null : Changes(tracked, was, now, lastPass + FloatPasses);
    tracked.Baseline = now;
    tracked.BaselinePass = lastPass;
    tracked.Written.Clear();
    return changes;
  }

  private void Forget(RecorderPos at)
  {
    trees.Remove(at);
    entities.Remove(at);
    if (untracked.Remove(at))
      caps.UntrackedTrees = untracked.Count;
  }

  private Dictionary<string, string>? Flat(RecorderPos at)
  {
    Dictionary<string, string>? leaves = RecorderTrees.Flat(
      accessor,
      new BlockPos(at.X, at.Y, at.Z)
    );
    return leaves
      ?.Where(pair =>
        !ClockLeaves.Contains(pair.Key[(pair.Key.LastIndexOf('/') + 1)..])
      )
      .ToDictionary(pair => pair.Key, pair => pair.Value);
  }

  /// <summary>Reads the tracked block entities of one slice of ten and compares each with its last tree. Every
  /// tracked block entity falls in one slice, so it is read once in ten passes. Clock paths are left out. A float
  /// path is written when it moved past <see cref="FloatRelative"/> of its last written value (and
  /// <see cref="FloatFloor"/>) or <see cref="FloatPasses"/> passes after its last write; its baseline stays the
  /// last written value. Each block entity writes at most <see cref="RecorderCaps.TreeShare"/> changes; past that
  /// its changes count as dropped and the other block entities go on.</summary>
  /// <param name="pass">The listener pass's number; its remainder by ten picks the slice.</param>
  /// <returns>The fields of a <c>tree</c> entry; null when no sampled tree changed or the recording's total of
  /// path changes is spent.</returns>
  public JObject? Sample(int pass)
  {
    lastPass = pass;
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
      if (was == null)
      {
        tracked.Baseline = now;
        continue;
      }
      List<JObject> changes = Changes(tracked, was, now, pass);
      if (changes.Count == 0)
        continue;
      int share = Math.Max(0, RecorderCaps.TreeShare - tracked.Spent);
      int offered = Math.Min(changes.Count, share);
      caps.Trees.Drop(changes.Count - offered);
      (int write, int left, bool spent) = caps.Trees.Take(offered);
      left += changes.Count - offered;
      tracked.Spent += write;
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
    Tracked tracked,
    Dictionary<string, string> was,
    Dictionary<string, string> now,
    int pass
  )
  {
    var changes = new List<JObject>();
    var next = new Dictionary<string, string>(now);
    foreach (
      string path in was.Keys.Union(now.Keys).Order(StringComparer.Ordinal)
    )
    {
      bool had = was.TryGetValue(path, out string? old);
      bool has = now.TryGetValue(path, out string? current);
      if (had && has && old == current)
        continue;
      if (
        had
        && has
        && Held(
          old!,
          current!,
          pass - tracked.Written.GetValueOrDefault(path, tracked.BaselinePass)
        )
      )
      {
        next[path] = old!;
        continue;
      }
      tracked.Written[path] = pass;
      var change = new JObject { ["path"] = path };
      if (had)
        change["old"] = Leaf(old!);
      if (has)
        change["new"] = Leaf(current!);
      changes.Add(change);
    }
    tracked.Baseline = next;
    return changes;
  }

  private static bool Held(string old, string current, int passesSince)
  {
    if (
      passesSince >= FloatPasses
      || !(IsFloat(old) || IsFloat(current))
      || !double.TryParse(
        old,
        NumberStyles.Float,
        CultureInfo.InvariantCulture,
        out double a
      )
      || !double.TryParse(
        current,
        NumberStyles.Float,
        CultureInfo.InvariantCulture,
        out double b
      )
    )
      return false;
    return Math.Abs(b - a) < Math.Max(FloatRelative * Math.Abs(a), FloatFloor);
  }

  private static bool IsFloat(string json) =>
    json.AsSpan().IndexOfAny('.', 'e', 'E') >= 0;

  private static JToken Leaf(string json)
  {
    JToken token = JToken.Parse(json);
    int length =
      token.Type == JTokenType.String ? ((string)token!).Length : json.Length;
    return length > LeafMax ? new JObject { ["omitted"] = length } : token;
  }
}
#endif
