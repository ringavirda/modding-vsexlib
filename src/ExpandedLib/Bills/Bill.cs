#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Checks;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Bills;

/// <summary>Expands a product into its whole bill from the edges the registered
/// <see cref="BillSources"/> read: work by department, Stores, the items kept once and the
/// left-overs. Every quantity is read from the loaded world.</summary>
public static class Bill
{
  private const string GameDomain = "game:";

  private static readonly Regex Placeholder = new(@"\{[^}]*\}");
  private static readonly object Gate = new();
  private static Snapshot? _snapshot;

  /// <summary>Drops the edges read so far; the next expansion reads them again. Called when the
  /// world's recipes or the registered sources change.</summary>
  public static void Invalidate()
  {
    lock (Gate)
      _snapshot = null;
  }

  /// <summary>The bill of <paramref name="count"/> of <paramref name="code"/>: a whole number of
  /// crafts, pours and jobs for each code, its need summed over every parent before it is rounded
  /// up. The lines come department by department in order of work, each department's lines from
  /// the product down.</summary>
  /// <param name="world">The world whose recipes and registries are read.</param>
  /// <param name="code">A full collectible code.</param>
  /// <param name="count">How many to make; 1 or more.</param>
  /// <returns>A line for the code itself when it is a leaf; never empty for a count of 1 or more.</returns>
  public static IReadOnlyList<BillLine> Expand(
    IWorldAccessor world,
    string code,
    int count
  )
  {
    Snapshot snapshot = Read(world);
    var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
    string head = Visit(world, snapshot, nodes, [], code);
    nodes[head].Need = count;

    var lines = new List<BillLine>();
    var kept = new HashSet<string>(StringComparer.Ordinal);
    var melts = new List<Node>();
    var stores = new Dictionary<string, BillLine>(StringComparer.Ordinal);
    var queue = new Queue<string>();
    queue.Enqueue(head);
    while (queue.Count > 0)
    {
      Node node = nodes[queue.Dequeue()];
      switch (node.Kind)
      {
        case NodeKind.Edge:
          Craft(node, nodes, lines, kept);
          break;
        case NodeKind.Melt:
          melts.Add(node);
          break;
        default:
          Stock(stores, node.Kind, node.Code, node.Need, node.Text);
          break;
      }
      foreach (string child in node.Children.Select(c => c.Key))
        if (--nodes[child].Parents == 0)
          queue.Enqueue(child);
    }

    foreach (Node melt in melts)
    {
      BillMeltResult result = melt.Melt!.Melt(
        world,
        melt.Code,
        melt.Need,
        melt.Pours
      );
      lines.AddRange(result.Lines);
      foreach (BillInput input in result.Stores)
        Stock(stores, BillLineKind.Store, input.Code, input.Quantity, "");
    }
    lines.AddRange(stores.Values);
    return [.. lines.OrderBy(l => l.Department)];
  }

  /// <summary>Every edge the registered sources read, the ones an expansion passes over included.</summary>
  internal static IReadOnlyList<BillEdge> Edges(IWorldAccessor world) =>
    [.. Read(world).ByOutput.Values.SelectMany(e => e)];

  /// <summary>Seconds one craft of <paramref name="code"/> takes at rated speed by its first edge;
  /// 0 when it has no edge or the edge does not know.</summary>
  internal static double Seconds(IWorldAccessor world, string code) =>
    Read(world).ByOutput.GetValueOrDefault(code)?[0].Seconds ?? 0;

  private static void Stock(
    Dictionary<string, BillLine> stores,
    NodeKind kind,
    string code,
    double need,
    string text
  ) =>
    Stock(
      stores,
      kind switch
      {
        NodeKind.Any => BillLineKind.Any,
        NodeKind.MadeBy => BillLineKind.MadeBy,
        NodeKind.NoRoute => BillLineKind.NoRoute,
        _ => BillLineKind.Store,
      },
      code,
      need,
      text
    );

  private static void Stock(
    Dictionary<string, BillLine> stores,
    BillLineKind kind,
    string code,
    double need,
    string text
  )
  {
    string key = $"{kind}|{code}";
    stores[key] = stores.TryGetValue(key, out BillLine? known)
      ? known with
      {
        Count = known.Count + need,
      }
      : new BillLine(BillDepartment.Stores, kind, code, need, text);
  }

  private static void Craft(
    Node node,
    Dictionary<string, Node> nodes,
    List<BillLine> lines,
    HashSet<string> kept
  )
  {
    BillEdge edge = node.Edge!;
    int yield = Math.Max(1, edge.Yield);
    int crafts = (int)Math.Ceiling(node.Need / yield);
    lines.Add(
      new BillLine(
        edge.Department,
        BillLineKind.Work,
        edge.Output,
        crafts,
        edge.Station,
        edge.Describe?.Invoke(crafts)
      )
    );
    if (crafts * yield > node.Need)
      lines.Add(
        new BillLine(
          edge.Department,
          BillLineKind.Leftover,
          edge.Output,
          crafts * yield - node.Need,
          edge.Station
        )
      );
    foreach (BillInput by in edge.Byproducts.Where(b => b.Quantity > 0))
      lines.Add(
        new BillLine(
          edge.Department,
          BillLineKind.Leftover,
          by.Code,
          crafts * by.Quantity,
          edge.Station
        )
      );
    foreach (BillInput input in edge.Inputs.Where(i => i.Quantity > 0))
      if (input.Use == BillUse.Kept && kept.Add(input.Code))
        lines.Add(
          new BillLine(
            BillDepartment.Kept,
            BillLineKind.Kept,
            input.Code,
            1,
            ""
          )
        );
    for (int i = 0; i < node.Children.Count; i++)
    {
      Node child = nodes[node.Children[i].Key];
      child.Need += crafts * node.Children[i].Quantity;
      if (child.Kind == NodeKind.Melt)
        child.Pours.Add(node.Children[i].Quantity);
    }
  }

  private static string Visit(
    IWorldAccessor world,
    Snapshot snapshot,
    Dictionary<string, Node> nodes,
    HashSet<string> path,
    string code
  )
  {
    if (nodes.ContainsKey(code))
      return code;
    var node = new Node(code);
    nodes[code] = node;
    if (code.StartsWith('*'))
    {
      node.Kind = NodeKind.Any;
      node.Code = code[1..];
      return code;
    }
    if (
      code.StartsWith(GameDomain, StringComparison.Ordinal) || IsGathered(code)
    )
    {
      node.Kind = NodeKind.Store;
      return code;
    }
    BillEdge? edge = snapshot.ByOutput.GetValueOrDefault(code)?[0];
    if (
      edge is { Department: BillDepartment.Stores }
      && BillSources.MeltOf(code) is { } declared
    )
    {
      node.Melt = declared;
      node.Kind = NodeKind.Melt;
      return code;
    }
    if (edge is { Department: BillDepartment.Stores })
    {
      node.Kind = NodeKind.MadeBy;
      string? at = edge.Inputs.FirstOrDefault(i => i.Use == BillUse.Kept)?.Code;
      node.Text =
        at == null ? edge.Station
        : BillSources.IsWorkedBlock(at) ? ""
        : at;
      return code;
    }
    if (edge == null)
    {
      node.Melt = BillSources.MeltOf(code);
      node.Kind = node.Melt != null ? NodeKind.Melt : NodeKind.NoRoute;
      return code;
    }
    node.Kind = NodeKind.Edge;
    node.Edge = edge;
    path.Add(code);
    foreach (BillInput input in edge.Inputs)
    {
      if (input.Quantity <= 0 || input.Use == BillUse.Kept)
        continue;
      string child = Resolve(snapshot, input.Code);
      if (path.Contains(child))
      {
        child = "!" + child;
        nodes.TryAdd(child, new Node(child[1..]) { Kind = NodeKind.NoRoute });
      }
      else
        child = Visit(world, snapshot, nodes, path, child);
      node.Children.Add((child, input.Quantity));
      nodes[child].Parents++;
    }
    path.Remove(code);
    return code;
  }

  private static string Resolve(Snapshot snapshot, string code)
  {
    if (!code.Contains('*') && !code.Contains('{'))
      return code;
    var pattern = new AssetLocation(Placeholder.Replace(code, "*"));
    string? made = snapshot.Codes.FirstOrDefault(c =>
      WildcardUtil.Match(pattern, new AssetLocation(c))
      && snapshot.ByOutput.ContainsKey(c)
      && !c.StartsWith(GameDomain, StringComparison.Ordinal)
      && !IsGathered(c)
    );
    return made ?? "*" + code;
  }

  private static bool IsGathered(string code)
  {
    var at = new AssetLocation(code);
    return ExlibChecks
      .GatheredDeclared()
      .Any(g => WildcardUtil.Match(new AssetLocation(g.Pattern), at));
  }

  private static Snapshot Read(IWorldAccessor world)
  {
    lock (Gate)
    {
      if (_snapshot != null && ReferenceEquals(_snapshot.World, world))
        return _snapshot;
      var byOutput = BillSources
        .All(world)
        .GroupBy(e => e.Output)
        .ToDictionary(
          g => g.Key,
          g => g.OrderBy(e => e.Department).ToList(),
          StringComparer.Ordinal
        );
      var snapshot = new Snapshot(
        world,
        byOutput,
        [
          .. world
            .Collectibles.Where(c => c?.Code != null)
            .Select(c => c.Code.ToString()),
        ]
      );
      Ground(snapshot);
      return _snapshot = snapshot;
    }
  }

  /// <summary>Moves behind the others every edge of a code that takes something at least as many
  /// steps from a leaf as the code itself: a recipe that undoes another (a block split back into
  /// its plates) never makes the code its own product is made from. A stage-built block's edge and a
  /// machine's declared product stay first: the frame recipe beside the stages is only their first
  /// part.</summary>
  private static void Ground(Snapshot snapshot)
  {
    var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
    var leaves = new Dictionary<string, bool>(StringComparer.Ordinal);
    var depth = new Dictionary<string, int>(StringComparer.Ordinal);

    string Take(string code)
    {
      if (!resolved.TryGetValue(code, out string? made))
        resolved[code] = made = Resolve(snapshot, code);
      return made;
    }

    bool Leaf(string code)
    {
      if (!leaves.TryGetValue(code, out bool leaf))
        leaves[code] = leaf =
          code.StartsWith('*')
          || code.StartsWith(GameDomain, StringComparison.Ordinal)
          || IsGathered(code)
          || BillSources.MeltOf(code) != null;
      return leaf;
    }

    int Steps(string code) =>
      Leaf(code) ? 0 : depth.GetValueOrDefault(code, int.MaxValue);

    int Reach(BillEdge edge)
    {
      if (edge.Department == BillDepartment.Stores)
        return -1;
      int worst = 0;
      foreach (BillInput input in edge.Inputs)
        if (input.Quantity > 0 && input.Use != BillUse.Kept)
          worst = Math.Max(worst, Steps(Take(input.Code)));
      return worst;
    }

    for (bool changed = true; changed; )
    {
      changed = false;
      foreach ((string code, List<BillEdge> edges) in snapshot.ByOutput)
      foreach (BillEdge edge in edges)
      {
        int reach = Reach(edge);
        if (
          reach != int.MaxValue
          && reach + 1 < depth.GetValueOrDefault(code, int.MaxValue)
        )
        {
          depth[code] = reach + 1;
          changed = true;
        }
      }
    }

    static bool Placed(BillEdge e) =>
      e.Department is BillDepartment.Stores or BillDepartment.Erecting;

    foreach ((string code, List<BillEdge> edges) in snapshot.ByOutput.ToArray())
    {
      int[] reach = [.. edges.Select(e => Placed(e) ? -1 : Reach(e))];
      int own = int.MaxValue;
      for (int i = 0; i < edges.Count; i++)
        if (!Placed(edges[i]))
          own = Math.Min(own, reach[i]);
      if (own == int.MaxValue)
        continue;
      snapshot.ByOutput[code] =
      [
        .. edges.Where((e, i) => Placed(e) || reach[i] <= own),
        .. edges.Where((e, i) => !Placed(e) && reach[i] > own),
      ];
    }
  }

  private sealed record Snapshot(
    IWorldAccessor World,
    Dictionary<string, List<BillEdge>> ByOutput,
    List<string> Codes
  );

  private enum NodeKind
  {
    Store,
    Any,
    MadeBy,
    NoRoute,
    Melt,
    Edge,
  }

  private sealed class Node(string code)
  {
    public string Code = code;
    public NodeKind Kind;
    public BillEdge? Edge;
    public IBillMelt? Melt;
    public string Text = "";
    public double Need;
    public List<double> Pours = [];
    public int Parents;
    public List<(string Key, double Quantity)> Children = [];
  }
}
#endif
