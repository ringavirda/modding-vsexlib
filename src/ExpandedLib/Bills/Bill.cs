#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using ExpandedLib.Checks;
using ExpandedLib.Machines;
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
  /// parent before it is rounded up. Of recipes alike but for the diagram they keep, the diagram listed is one
  /// the bill needs anyway, else the first. A head that is also a part of another head adds its own count; a
  /// built block standing in another head's structure adds only what exceeds those that stand
  /// there.</summary>
  /// <param name="world">The world whose recipes and registries are read.</param>
  /// <param name="heads">The products; a count below 1 is skipped, a code named twice is summed. A block turned by its side or orientation that no recipe makes is read as its north variant.</param>
  /// <param name="choices">What replaces the defaults at every depth; null for none. The first for a code or
  /// pattern holds; one the world does not offer is passed over.</param>
  /// <returns>The lines in the order of the single-head overload; empty when no head counts.</returns>
  public static IReadOnlyList<BillLine> Expand(
    IWorldAccessor world,
    IReadOnlyList<BillHead> heads,
    IReadOnlyList<BillChoice>? choices = null
  )
  {
    var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (BillChoice choice in choices ?? [])
      chosen.TryAdd(choice.Of, choice.Take);
    if (!heads.Any(h => h.Count >= 1))
      return [];

    Snapshot snapshot = Read(world);
    var wanted = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (BillHead head in heads.Where(h => h.Count >= 1))
    {
      string code = Turned(world, snapshot, head.Code);
      wanted[code] = wanted.GetValueOrDefault(code) + head.Count;
    }
    var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
    foreach (string head in wanted.Keys)
      Visit(world, snapshot, wanted.Keys, chosen, nodes, [], head);
    foreach ((string head, int count) in wanted)
      nodes[head].Own = count;

    var lines = new List<BillLine>();
    var kept = new Dictionary<string, int>(StringComparer.Ordinal);
    var melts = new List<Node>();
    var stores = new Dictionary<string, BillLine>(StringComparer.Ordinal);
    var open = new List<(int Line, IReadOnlyList<string> Diagrams)>();
    var queue = new Queue<string>();
    foreach (
      string root in nodes.Where(n => n.Value.Parents == 0).Select(n => n.Key)
    )
      queue.Enqueue(root);
    while (queue.Count > 0)
    {
      Node node = nodes[queue.Dequeue()];
      node.Need += Math.Max(0, node.Own - node.Standing);
      switch (node.Kind)
      {
        case NodeKind.Edge:
          Craft(node, nodes, lines, kept, open);
          break;
        case NodeKind.Melt:
          melts.Add(node);
          break;
        default:
          Stock(
            stores,
            node.Kind,
            node.Code,
            node.Need,
            node.Text,
            node.For,
            node.AcceptsOrNull
          );
          break;
      }
      foreach (string child in node.Children.Select(c => c.Key))
        if (--nodes[child].Parents == 0)
          queue.Enqueue(child);
    }

    SettleDiagrams(nodes, lines, kept, open);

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

  /// <summary>The ways to make <paramref name="code"/> a <see cref="BillChoice"/> may name by their
  /// <see cref="BillEdge.Way"/>. A recipe that undoes another and the frame recipe of a stage-built block are
  /// not among them; a stage-built block or a machine's declared product has only its own edge. A maker that
  /// needs no melt, for its inputs, tools or station, comes before one that does.</summary>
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

  /// <summary>The smithing recipes that make <paramref name="code"/>, those of <c>game:</c> codes too, which
  /// a bill takes from Stores and <see cref="Routes"/> does not answer for.</summary>
  /// <param name="world">The world whose recipes are read.</param>
  /// <param name="code">A full collectible code.</param>
  /// <returns>One edge for each recipe, in the order loaded; empty for a code no anvil makes.</returns>
  public static IReadOnlyList<BillEdge> Forgings(
    IWorldAccessor world,
    string code
  ) => [.. GridBillSource.Forgings(world, code)];

  /// <summary>The way a position number named, for a choice saved by its place in the list of makers before
  /// ways were told apart by their station and inputs.</summary>
  /// <param name="world">The world whose recipes and registries are read.</param>
  /// <param name="code">A full collectible code.</param>
  /// <param name="number">A position from 0 among the makers as listed before the ranking by melt.</param>
  /// <returns>The way at that position; null when the number is out of range or the ranking has put another way
  /// there, so that the number cannot be trusted to name the way that was picked.</returns>
  public static BillEdge? RouteAt(IWorldAccessor world, string code, int number)
  {
    Snapshot snapshot = Read(world);
    IReadOnlyList<BillEdge> ranked = Routes(world, code);
    return
      number >= 0
      && number < ranked.Count
      && snapshot.Listed.TryGetValue(code, out string[]? listed)
      && listed[number] == ranked[number].Way
      ? ranked[number]
      : null;
  }

  /// <summary>The items a pattern of a bill may be answered with, by a <see cref="BillChoice"/> of the
  /// code: one for all that are made alike.</summary>
  /// <param name="world">The world whose recipes and registries are read.</param>
  /// <param name="pattern">A pattern as <see cref="BillLine.Accepts"/> names it.</param>
  /// <returns>Full codes, the one a bill takes by default first; empty for an exact code and for a pattern
  /// nothing made passes.</returns>
  public static IReadOnlyList<string> Items(
    IWorldAccessor world,
    string pattern
  )
  {
    Snapshot snapshot = Read(world);
    if (!IsPattern(pattern) || snapshot.ByOutput.ContainsKey(pattern))
      return [];
    var left = new List<string>(Made(snapshot, pattern));
    var items = new List<string>();
    while (left.Count > 0)
    {
      string item =
        items.Count == 0
          ? left.FirstOrDefault(snapshot.Early.Contains) ?? left[0]
          : left[0];
      items.Add(item);
      HashSet<string> alike =
      [
        .. Alike(snapshot, snapshot.ByOutput[item][0], left)
          .Select(e => e.Output),
      ];
      left.RemoveAll(alike.Contains);
    }
    return items;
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
    IEnumerable<BillFor>? links,
    IReadOnlyList<string>? accepts = null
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
      links,
      accepts
    );

  private static void Stock(
    Dictionary<string, BillLine> stores,
    BillLineKind kind,
    string code,
    double need,
    string text,
    IEnumerable<BillFor>? links,
    IReadOnlyList<string>? accepts = null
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
        For: BillFor.Join(links),
        Accepts: accepts
      );
  }

  private static void Craft(
    Node node,
    Dictionary<string, Node> nodes,
    List<BillLine> lines,
    Dictionary<string, int> kept,
    List<(int Line, IReadOnlyList<string> Diagrams)> open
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
        BillFor.Join(node.For),
        node.AcceptsOrNull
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
      if (
        (node.Diagrams.Count < 2 || input.Code != node.Diagrams[0])
        && kept.TryGetValue(input.Code, out int at)
      )
        lines[at] = lines[at] with
        {
          For = BillFor.Join(lines[at].For, [user]),
        };
      else
      {
        if (node.Diagrams.Count > 1 && input.Code == node.Diagrams[0])
          open.Add((lines.Count, node.Diagrams));
        else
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
      if (
        node.Own > 0
        && (
          node.Children[i].Placed
          || (
            edge.Department == BillDepartment.Erecting
            && child.Edge?.Department == BillDepartment.Erecting
          )
        )
      )
        child.Standing += added;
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

  /// <summary>Gives each line of <paramref name="open"/> one of its diagrams: one kept by other work, else one
  /// the bill makes or spends, else the one most of the open lines take. Lines of one diagram are joined into
  /// the first that has it.</summary>
  private static void SettleDiagrams(
    Dictionary<string, Node> nodes,
    List<BillLine> lines,
    Dictionary<string, int> kept,
    List<(int Line, IReadOnlyList<string> Diagrams)> open
  )
  {
    var joined = new List<int>();
    while (open.Count > 0)
    {
      int next = Math.Max(
        0,
        open.FindIndex(o =>
          o.Diagrams.Any(d => kept.ContainsKey(d) || nodes.ContainsKey(d))
        )
      );
      (int line, IReadOnlyList<string> diagrams) = open[next];
      string diagram =
        diagrams.FirstOrDefault(kept.ContainsKey)
        ?? diagrams.FirstOrDefault(nodes.ContainsKey)
        ?? diagrams.MaxBy(d => open.Count(o => o.Diagrams.Contains(d)))!;
      open.RemoveAt(next);
      if (kept.TryGetValue(diagram, out int at))
      {
        lines[at] = lines[at] with
        {
          For = BillFor.Join(lines[at].For, lines[line].For),
        };
        joined.Add(line);
      }
      else
      {
        lines[line] = lines[line] with { Code = diagram };
        kept[diagram] = line;
      }
    }
    foreach (int line in joined.OrderDescending())
      lines.RemoveAt(line);
  }

  // The diagrams any one of which the edge is worked under, its own first; empty for one that keeps none.
  private static IReadOnlyList<string> DiagramsOf(
    Snapshot snapshot,
    BillEdge edge
  ) =>
    GridBillSource.DiagramTwin(edge) is { } twin
      ?
      [
        .. snapshot
          .ByOutput[edge.Output]
          .Take(snapshot.Makers[edge.Output])
          .Where(e => GridBillSource.DiagramTwin(e) == twin)
          .Prepend(edge)
          .Select(e => RecipeDiagram.Of(e.Grid!)!)
          .Distinct(),
      ]
      : [];

  private static string Visit(
    IWorldAccessor world,
    Snapshot snapshot,
    ICollection<string> heads,
    Dictionary<string, string> chosen,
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
    BillEdge? edge = Pick(snapshot, chosen, code);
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
    node.Diagrams = DiagramsOf(snapshot, edge);
    path.Add(code);
    foreach (BillInput input in edge.Inputs)
    {
      if (input.Quantity <= 0 || input.Use == BillUse.Kept)
        continue;
      string child =
        input.Placed
        && heads.Contains(code)
        && heads.FirstOrDefault(h => Fills(world, h, input.Code)) is { } filled
          ? filled
          : Resolve(snapshot, chosen, input.Code);
      if (
        snapshot.Groups.TryGetValue(child, out BillEdge? group)
        && (heads.Contains(group.Output) || chosen.ContainsKey(group.Output))
      )
        child = group.Output;
      if (path.Contains(child))
      {
        child = "!" + child;
        nodes.TryAdd(child, new Node(child[1..]) { Kind = NodeKind.NoRoute });
      }
      else
        child = Visit(world, snapshot, heads, chosen, nodes, path, child);
      node.Children.Add((child, input.Quantity, input.Placed));
      nodes[child].Parents++;
      if (IsPattern(input.Code) && !nodes[child].Accepts.Contains(input.Code))
        nodes[child].Accepts.Add(input.Code);
    }
    path.Remove(code);
    return code;
  }

  private static BillEdge? Pick(
    Snapshot snapshot,
    Dictionary<string, string> chosen,
    string code
  )
  {
    if (snapshot.Groups.TryGetValue(code, out BillEdge? group))
      return group;
    List<BillEdge>? edges = snapshot.ByOutput.GetValueOrDefault(code);
    if (edges == null)
      return null;
    return chosen.TryGetValue(code, out string? way)
      ? edges
        .Take(snapshot.Makers.GetValueOrDefault(code))
        .FirstOrDefault(e => e.Way == way)
        ?? edges[0]
      : edges[0];
  }

  private static bool IsVanilla(Snapshot snapshot, string code) =>
    code.StartsWith(GameDomain, StringComparison.Ordinal)
    && !snapshot.Laid.Contains(code);

  // A block turned by its side or orientation that no edge makes is made as its north variant is.
  private static string Turned(
    IWorldAccessor world,
    Snapshot snapshot,
    string code
  ) =>
    !snapshot.ByOutput.ContainsKey(code)
    && world.GetBlock(new AssetLocation(code)) is { } block
    && ConstructionSides.North(block)?.ToString() is { } north
    && snapshot.ByOutput.ContainsKey(north)
      ? north
      : code;

  // Whether the ordered head fills the cell of a structure that names a code or a pattern: the code itself
  // turned any way, or a code the pattern passes.
  private static bool Fills(IWorldAccessor world, string head, string cell)
  {
    if (IsPattern(cell))
      return BillText.Matcher(Placeholder.Replace(cell, "*"))(
        new AssetLocation(head)
      );
    return world.GetBlock(new AssetLocation(head)) is { } block
      && ConstructionSides.North(block)?.ToString() == cell;
  }

  private static bool IsPattern(string code) =>
    code.Contains('*') || code.Contains('{') || code.Contains("@(");

  /// <summary>What an input's code stands for in a bill: itself when it is exact or an edge makes the
  /// pattern, else the chosen code where it passes, else the first code passing it that is in <see cref="Snapshot.Early"/>, else the first
  /// made one; <c>*</c> before the pattern when none is made. Where the codes passing it are made alike
  /// of different <c>game:</c> items it is the group of them, a key of <see cref="Snapshot.Groups"/>.</summary>
  private static string Resolve(
    Snapshot snapshot,
    Dictionary<string, string> chosen,
    string code
  )
  {
    if (!IsPattern(code))
      return code;
    if (
      chosen.TryGetValue(code, out string? item)
      && !snapshot.ByOutput.ContainsKey(code)
      && Made(snapshot, code) is var offered
      && offered.Contains(item)
    )
      return Group(snapshot, item, offered);
    lock (Gate)
    {
      if (snapshot.Resolved.TryGetValue(code, out string? known))
        return known;
      if (snapshot.ByOutput.ContainsKey(code))
        return snapshot.Resolved[code] = code;
      IReadOnlyList<string> made = Made(snapshot, code);
      if (made.Count == 0)
        return snapshot.Resolved[code] = "*" + code;
      string pick = made.FirstOrDefault(snapshot.Early.Contains) ?? made[0];
      return snapshot.Resolved[code] = Group(snapshot, pick, made);
    }
  }

  private static IReadOnlyList<string> Made(Snapshot snapshot, string code) =>
    snapshot.Made.GetOrAdd(code, c => [.. MadeBy(snapshot, c)]);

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

  // The edges that make one of the codes as the edge does, itself among them.
  private static BillEdge[] Alike(
    Snapshot snapshot,
    BillEdge edge,
    IEnumerable<string> made
  ) =>
    [
      .. made.Select(c => snapshot.ByOutput[c][0])
        .Where(e =>
          e.Department == edge.Department
          && e.Station == edge.Station
          && e.Yield == edge.Yield
          && Masonry.Alike(e.Inputs, edge.Inputs)
        ),
    ];

  private static string Group(
    Snapshot snapshot,
    string pick,
    IReadOnlyList<string> made
  )
  {
    BillEdge edge = snapshot.ByOutput[pick][0];
    BillEdge[] alike = Alike(snapshot, edge, made);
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
      snapshot.Listed[code] = [.. edges.Take(count).Select(e => e.Way)];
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

    /// <summary>The <see cref="BillEdge.Way"/> of each code's makers before <see cref="Rank"/> moved them.</summary>
    public Dictionary<string, string[]> Listed { get; } =
      new(StringComparer.Ordinal);

    /// <summary>The made codes each pattern passes, in the order loaded.</summary>
    public ConcurrentDictionary<string, IReadOnlyList<string>> Made { get; } =
      new(StringComparer.Ordinal);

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

    /// <summary>See <see cref="DiagramsOf"/>.</summary>
    public IReadOnlyList<string> Diagrams = [];

    /// <summary>How many the bill is asked for as a head.</summary>
    public double Own;

    /// <summary>How many of <see cref="Need"/> stand in the structures of other heads.</summary>
    public double Standing;
    public List<string> Accepts = [];
    public IReadOnlyList<string>? AcceptsOrNull =>
      Accepts.Count == 0 ? null : Accepts;
    public List<double> Pours = [];
    public List<BillFor> For = [];
    public int Parents;
    public List<(string Key, double Quantity, bool Placed)> Children = [];
  }
}
#endif
