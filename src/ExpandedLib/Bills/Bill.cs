#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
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
    BillText.Forget();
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
  ) => Expand(world, [new BillHead(code, count)]);

  /// <summary>The one bill of several products: each code's need summed over every head and every
  /// parent before it is rounded up, so two heads needing the same part make one batch of it. A head
  /// that is also a part of another head adds its own count to what that head needs of it.</summary>
  /// <param name="world">The world whose recipes and registries are read.</param>
  /// <param name="heads">The products. A head of a count below 1 is skipped; a code named twice is
  /// one head with the counts added and the route of its first mention. The route of a head applies
  /// to that code wherever it appears in the bill.</param>
  /// <returns>The lines in the order of the single-head overload; empty when no head counts.</returns>
  public static IReadOnlyList<BillLine> Expand(
    IWorldAccessor world,
    IReadOnlyList<BillHead> heads
  )
  {
    var wanted = new Dictionary<string, int>(StringComparer.Ordinal);
    var routes = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (BillHead head in heads.Where(h => h.Count >= 1))
    {
      wanted[head.Code] = wanted.GetValueOrDefault(head.Code) + head.Count;
      routes.TryAdd(head.Code, head.Route);
    }
    if (wanted.Count == 0)
      return [];

    Snapshot snapshot = Read(world);
    var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
    foreach (string head in wanted.Keys)
      Visit(world, snapshot, routes, nodes, [], head);
    foreach ((string head, int count) in wanted)
      nodes[head].Need += count;

    var lines = new List<BillLine>();
    var kept = new Dictionary<string, int>(StringComparer.Ordinal);
    var melts = new List<Node>();
    var stores = new Dictionary<string, BillLine>(StringComparer.Ordinal);
    var queue = new Queue<string>();
    foreach (
      string root in nodes.Where(n => n.Value.Parents == 0).Select(n => n.Key)
    )
      queue.Enqueue(root);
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
          Stock(stores, node.Kind, node.Code, node.Need, node.Text, node.For);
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
      IReadOnlyList<BillFor>? parents = BillFor.Join(melt.For);
      lines.AddRange(
        result.Lines.Select(l => l.For == null ? l with { For = parents } : l)
      );
      foreach (BillInput input in result.Stores)
        Stock(
          stores,
          BillLineKind.Store,
          input.Code,
          input.Quantity,
          "",
          Taker(result.Lines, input)
        );
    }
    lines.AddRange(stores.Values);
    return [.. lines.OrderBy(l => l.Department)];
  }

  /// <summary>The ways to make <paramref name="code"/> that <see cref="Expand(IWorldAccessor, IReadOnlyList{BillHead})"/>
  /// may be told to take, by <see cref="BillHead.Route"/>: the edges the engine ranks as makers.
  /// A recipe that undoes another and the frame recipe of a stage-built block are not among them;
  /// a stage-built block or a machine's declared product has only its own edge. A maker that needs no
  /// melt, neither for what it takes nor for its tools and station, comes before one that does.</summary>
  /// <param name="world">The world whose recipes and registries are read.</param>
  /// <param name="code">A full collectible code.</param>
  /// <returns>The makers, the one a bill takes by default first; empty for a code no edge makes.</returns>
  public static IReadOnlyList<BillEdge> Routes(
    IWorldAccessor world,
    string code
  )
  {
    Snapshot snapshot = Read(world);
    return snapshot.ByOutput.TryGetValue(code, out List<BillEdge>? edges)
      ? [.. edges.Take(snapshot.Makers[code])]
      : [];
  }

  /// <summary>Reads every edge of <paramref name="world"/> now, so the first expansion finds them
  /// cached. A failure is logged and the next expansion reads again; nothing is thrown.</summary>
  internal static void Warm(IWorldAccessor world)
  {
    try
    {
      Read(world);
    }
    catch (Exception e)
    {
      world.Logger.Error("Bill: reading the edges failed: {0}", e);
    }
  }

  /// <summary>Every edge the registered sources read, the ones an expansion passes over included.</summary>
  internal static IReadOnlyList<BillEdge> Edges(IWorldAccessor world) =>
    [.. Read(world).ByOutput.Values.SelectMany(e => e)];

  private static IEnumerable<BillFor>? Taker(
    IReadOnlyList<BillLine> lines,
    BillInput input
  ) =>
    lines
      .Where(l => l.Kind == BillLineKind.Work)
      .OrderBy(l => l.Code == input.Code ? 0 : 1)
      .Select(l => new BillFor(l.Department, l.Kind, l.Code, input.Quantity))
      .Take(1);

  private static void Stock(
    Dictionary<string, BillLine> stores,
    NodeKind kind,
    string code,
    double need,
    string text,
    IEnumerable<BillFor>? links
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
      text,
      links
    );

  private static void Stock(
    Dictionary<string, BillLine> stores,
    BillLineKind kind,
    string code,
    double need,
    string text,
    IEnumerable<BillFor>? links
  )
  {
    string key = $"{kind}|{code}";
    stores[key] = stores.TryGetValue(key, out BillLine? known)
      ? known with
      {
        Count = known.Count + need,
        For = BillFor.Join(known.For, links),
      }
      : new BillLine(
        BillDepartment.Stores,
        kind,
        code,
        need,
        text,
        For: BillFor.Join(links)
      );
  }

  private static void Craft(
    Node node,
    Dictionary<string, Node> nodes,
    List<BillLine> lines,
    Dictionary<string, int> kept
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
        edge.Describe?.Invoke(crafts),
        crafts * yield,
        crafts * edge.Seconds,
        BillFor.Join(node.For)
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
    var user = new BillFor(
      edge.Department,
      BillLineKind.Work,
      edge.Output,
      crafts
    );
    foreach (
      BillInput input in edge.Inputs.Where(i =>
        i.Quantity > 0 && i.Use == BillUse.Kept
      )
    )
      if (kept.TryGetValue(input.Code, out int at))
        lines[at] = lines[at] with
        {
          For = BillFor.Join(lines[at].For, [user]),
        };
      else
      {
        kept[input.Code] = lines.Count;
        lines.Add(
          new BillLine(
            BillDepartment.Kept,
            BillLineKind.Kept,
            input.Code,
            1,
            "",
            For: [user]
          )
        );
      }
    for (int i = 0; i < node.Children.Count; i++)
    {
      Node child = nodes[node.Children[i].Key];
      double added = crafts * node.Children[i].Quantity;
      child.Need += added;
      child.For.Add(
        new BillFor(
          edge.Department,
          BillLineKind.Work,
          edge.Output,
          added,
          child.Kind == NodeKind.Melt ? crafts : 0
        )
      );
      if (child.Kind == NodeKind.Melt)
        child.Pours.Add(node.Children[i].Quantity);
    }
  }

  private static string Visit(
    IWorldAccessor world,
    Snapshot snapshot,
    Dictionary<string, int> routes,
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
    if (IsVanilla(snapshot, code) || IsGathered(code))
    {
      node.Kind = NodeKind.Store;
      return code;
    }
    BillEdge? edge = Pick(snapshot, routes, code);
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
      if (
        snapshot.Groups.TryGetValue(child, out BillEdge? group)
        && routes.ContainsKey(group.Output)
      )
        child = group.Output;
      if (path.Contains(child))
      {
        child = "!" + child;
        nodes.TryAdd(child, new Node(child[1..]) { Kind = NodeKind.NoRoute });
      }
      else
        child = Visit(world, snapshot, routes, nodes, path, child);
      node.Children.Add((child, input.Quantity));
      nodes[child].Parents++;
    }
    path.Remove(code);
    return code;
  }

  private static BillEdge? Pick(
    Snapshot snapshot,
    Dictionary<string, int> routes,
    string code
  )
  {
    if (snapshot.Groups.TryGetValue(code, out BillEdge? group))
      return group;
    List<BillEdge>? edges = snapshot.ByOutput.GetValueOrDefault(code);
    if (edges == null)
      return null;
    int route = routes.GetValueOrDefault(code);
    return edges[
      route >= 0 && route < snapshot.Makers.GetValueOrDefault(code) ? route : 0
    ];
  }

  private static bool IsVanilla(Snapshot snapshot, string code) =>
    code.StartsWith(GameDomain, StringComparison.Ordinal)
    && !snapshot.Laid.Contains(code);

  private static bool IsPattern(string code) =>
    code.Contains('*') || code.Contains('{') || code.Contains("@(");

  /// <summary>What an input's code stands for in a bill: itself when it is exact or an edge makes the
  /// pattern, else the first code passing it that is in <see cref="Snapshot.Early"/>, else the first
  /// made one; <c>*</c> before the pattern when none is made. Where the codes passing it are made alike
  /// of different <c>game:</c> items it is the group of them, a key of <see cref="Snapshot.Groups"/>.</summary>
  private static string Resolve(Snapshot snapshot, string code)
  {
    if (!IsPattern(code))
      return code;
    lock (Gate)
    {
      if (snapshot.Resolved.TryGetValue(code, out string? known))
        return known;
      if (snapshot.ByOutput.ContainsKey(code))
        return snapshot.Resolved[code] = code;
      List<string> made = [.. MadeBy(snapshot, code)];
      if (made.Count == 0)
        return snapshot.Resolved[code] = "*" + code;
      string pick = made.FirstOrDefault(snapshot.Early.Contains) ?? made[0];
      return snapshot.Resolved[code] = Group(snapshot, pick, made);
    }
  }

  private static IEnumerable<string> MadeBy(Snapshot snapshot, string code)
  {
    System.Func<AssetLocation, bool> matches = BillText.Matcher(
      Placeholder.Replace(code, "*")
    );
    return snapshot.Codes.Where(c =>
      snapshot.ByOutput.ContainsKey(c)
      && !c.StartsWith(GameDomain, StringComparison.Ordinal)
      && matches(new AssetLocation(c))
      && !IsGathered(c)
    );
  }

  private static string Group(Snapshot snapshot, string pick, List<string> made)
  {
    BillEdge edge = snapshot.ByOutput[pick][0];
    BillEdge[] alike =
    [
      .. made.Select(c => snapshot.ByOutput[c][0])
        .Where(e =>
          e.Department == edge.Department
          && e.Station == edge.Station
          && e.Yield == edge.Yield
          && Masonry.Alike(e.Inputs, edge.Inputs)
        ),
    ];
    IReadOnlyList<BillInput> inputs = Masonry.Merge([
      edge.Inputs,
      .. alike.Select(e => e.Inputs),
    ]);
    if (inputs.Zip(edge.Inputs).All(p => p.First.Code == p.Second.Code))
      return pick;
    string key = Masonry.AnyOf(alike.Select(e => e.Output));
    snapshot.Groups.TryAdd(key, edge with { Inputs = inputs });
    return key;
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
      Rank(snapshot);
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
        resolved[code] = made =
          !IsPattern(code) || snapshot.ByOutput.ContainsKey(code)
            ? code
            : MadeBy(snapshot, code).FirstOrDefault() ?? "*" + code;
      return made;
    }

    bool Leaf(string code)
    {
      if (!leaves.TryGetValue(code, out bool leaf))
        leaves[code] = leaf =
          code.StartsWith('*')
          || IsVanilla(snapshot, code)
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
      bool[] keep =
      [
        .. edges.Select(
          (e, i) => own == int.MaxValue || Placed(e) || reach[i] <= own
        ),
      ];
      List<BillEdge> ranked =
      [
        .. edges.Where((e, i) => keep[i]),
        .. edges.Where((e, i) => !keep[i]),
      ];
      int makers = keep.Count(k => k);
      if (Placed(ranked[0]))
      {
        ranked = [.. ranked.Where(Placed), .. ranked.Where(e => !Placed(e))];
        makers = ranked.Count(Placed);
      }
      snapshot.ByOutput[code] = ranked;
      snapshot.Makers[code] = makers;
    }
  }

  /// <summary>Fills <see cref="Snapshot.Early"/> and moves the makers that need a melt behind those that
  /// do not, a declared product behind every worked maker. Codes that need each other are not early until
  /// one of them has a maker that needs neither.</summary>
  private static void Rank(Snapshot snapshot)
  {
    var passing = new Dictionary<string, string[]>(StringComparer.Ordinal);
    var leaves = new Dictionary<string, bool>(StringComparer.Ordinal);

    string[] Passing(string code)
    {
      if (!passing.TryGetValue(code, out string[]? made))
        passing[code] = made =
          !IsPattern(code) || snapshot.ByOutput.ContainsKey(code)
            ? [code]
            : [.. MadeBy(snapshot, code)];
      return made;
    }

    bool EarlyLeaf(string code)
    {
      if (!leaves.TryGetValue(code, out bool leaf))
        leaves[code] = leaf =
          IsVanilla(snapshot, code)
          || IsGathered(code)
          || (
            !snapshot.ByOutput.ContainsKey(code)
            && BillSources.MeltOf(code) == null
          );
      return leaf;
    }

    bool IsEarly(string code) =>
      Passing(code) is { Length: > 0 } made
        ? made.Any(c => snapshot.Early.Contains(c) || EarlyLeaf(c))
        : true;

    bool IsEarlyWay(BillEdge edge)
    {
      string station = BillSources.BlockOf(edge.Station);
      return (!station.Contains(':') || IsEarly(station))
        && edge.Inputs.All(i => i.Quantity <= 0 || IsEarly(i.Code));
    }

    static bool IsDeclared(BillEdge edge) =>
      edge.Department == BillDepartment.Stores;

    // A declaration gives no work: it answers only for a code nothing else makes and no melt answers for.
    var makers = snapshot.ByOutput.ToDictionary(
      o => o.Key,
      o =>
      {
        BillEdge[] all = [.. o.Value.Take(snapshot.Makers[o.Key])];
        return all.All(IsDeclared)
          ? BillSources.MeltOf(o.Key) == null
            ? all
            : []
          : [.. all.Where(e => !IsDeclared(e))];
      },
      StringComparer.Ordinal
    );
    for (bool changed = true; changed; )
    {
      changed = false;
      foreach ((string code, BillEdge[] edges) in makers)
        if (!snapshot.Early.Contains(code) && edges.Any(IsEarlyWay))
          changed = snapshot.Early.Add(code);
    }

    foreach ((string code, List<BillEdge> edges) in snapshot.ByOutput.ToArray())
    {
      int count = snapshot.Makers[code];
      if (count > 1)
        snapshot.ByOutput[code] =
        [
          .. edges
            .Take(count)
            .OrderBy(e =>
              IsDeclared(e) ? 2
              : IsEarlyWay(e) ? 0
              : 1
            ),
          .. edges.Skip(count),
        ];
    }
  }

  private sealed record Snapshot(
    IWorldAccessor World,
    Dictionary<string, List<BillEdge>> ByOutput,
    List<string> Codes
  )
  {
    public Dictionary<string, int> Makers { get; } =
      new(StringComparer.Ordinal);

    /// <summary>The <c>game:</c> blocks a <see cref="Masonry"/> edge lays, no leaves.</summary>
    public HashSet<string> Laid { get; } =
    [
      .. ByOutput
        .Where(o => o.Value.Any(e => e.Source == Masonry.Laying))
        .Select(o => o.Key),
    ];

    public Dictionary<string, string> Resolved { get; } =
      new(StringComparer.Ordinal);

    /// <summary>The made codes that some maker makes of codes no melt goes into, with tools and at a
    /// station made so too.</summary>
    public HashSet<string> Early { get; } = new(StringComparer.Ordinal);

    /// <summary>For the pattern of several codes made alike, the edge of the one that stands for them,
    /// its inputs taking what any of them takes.</summary>
    public ConcurrentDictionary<string, BillEdge> Groups { get; } =
      new(StringComparer.Ordinal);
  }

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
    public List<BillFor> For = [];
    public int Parents;
    public List<(string Key, double Quantity)> Children = [];
  }
}
#endif
