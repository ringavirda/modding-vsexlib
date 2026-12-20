#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Machines;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace ExpandedLib.Bills;

/// <summary>One line of a bill as it is read: the items it shows and its text in the player's
/// language.</summary>
/// <param name="Department">The department the line is listed under.</param>
/// <param name="Line">The bill line; null for a department's heading.</param>
/// <param name="Stacks">The items the line's code names, up to twelve for a wildcard; empty for a
/// heading and for a code that matches no collectible.</param>
/// <param name="Text">The heading, the line's text, or for a code matching no collectible its code
/// and the no-route phrase.</param>
public sealed record BillTextLine(
  BillDepartment Department,
  BillLine? Line,
  IReadOnlyList<ItemStack> Stacks,
  string Text
);

/// <summary>The words of a bill: the text of each line as the handbook's Bill section prints it,
/// stations, seconds and notes included.</summary>
public static class BillText
{
  private const int MaxShown = 12;

  private static readonly HashSet<string> Unmatched = new(
    StringComparer.Ordinal
  );

  private static readonly Regex Bracket = new(@"\s*\([^()]*\)\s*$");
  private static readonly Regex Number = new(@"\d+");
  private static readonly Regex Preposition = new(@"(^|\s+)\p{Ll}{1,2}$");
  private static readonly Dictionary<string, CollectibleObject[]> Matched = new(
    StringComparer.Ordinal
  );
  private static IWorldAccessor? _matchedWorld;

  /// <summary>Drops the matches and the world they were read from, and lets an unmatched code be logged again;
  /// run when a world starts loading.</summary>
  internal static void ResetForWorld()
  {
    lock (Matched)
    {
      Matched.Clear();
      _matchedWorld = null;
    }
    lock (Unmatched)
      Unmatched.Clear();
  }

  /// <summary>The heading and the lines of each department of <paramref name="bill"/>, in the
  /// order given, with the Any lines that print alike summed into the first of them where one takes no
  /// item the other does not. A code that matches no collectible is logged once and comes back with no stacks.</summary>
  /// <param name="world">The world whose collectibles and lang are read.</param>
  /// <param name="bill">An expanded bill, its lines grouped by department as
  /// <see cref="Bill.Expand(IWorldAccessor, string, int)"/> returns them.</param>
  /// <returns>One heading, then that department's lines, for each department present; empty for an
  /// empty bill.</returns>
  public static IReadOnlyList<BillTextLine> Lines(
    IWorldAccessor world,
    IReadOnlyList<BillLine> bill
  )
  {
    var lines = new List<BillTextLine>();
    foreach (
      IGrouping<BillDepartment, BillLine> department in bill.GroupBy(l =>
        l.Department
      )
    )
    {
      lines.Add(
        new BillTextLine(
          department.Key,
          null,
          [],
          Lang.Get(Heading(department.Key))
        )
      );
      foreach (BillLine line in MergeAny(world, department))
        lines.Add(Part(world, line));
    }
    return lines;
  }

  /// <summary>The lines of one department with the Any lines that print alike summed into the first of
  /// them where one takes no item the other does not; the sum keeps the code of the narrower.</summary>
  private static List<BillLine> MergeAny(
    IWorldAccessor world,
    IEnumerable<BillLine> department
  )
  {
    var merged = new List<BillLine>();
    foreach (BillLine line in department)
    {
      int at =
        line.Kind == BillLineKind.Any
          ? merged.FindIndex(m =>
            m.Kind == BillLineKind.Any && Narrower(world, m, line) != null
          )
          : -1;
      if (at < 0)
        merged.Add(line);
      else
        merged[at] = merged[at] with
        {
          Code = Narrower(world, merged[at], line)!,
          Count = merged[at].Count + line.Count,
          For = BillFor.Join(merged[at].For, line.For),
        };
    }
    return merged;
  }

  private static string? Narrower(IWorldAccessor world, BillLine a, BillLine b)
  {
    CollectibleObject[] ofA = Matches(world, a.Code);
    CollectibleObject[] ofB = Matches(world, b.Code);
    if (
      ofA.Length == 0
      || ofB.Length == 0
      || AnyName(world, a.Code) != AnyName(world, b.Code)
    )
      return null;
    int shared = ofA.Intersect(ofB).Count();
    return shared == ofA.Length ? a.Code
      : shared == ofB.Length ? b.Code
      : null;
  }

  /// <summary>The ways of <see cref="Bill.Routes"/> that differ to a player, in its order. Ways at one
  /// place are told apart by what they take, and of those that still read alike the first stands.
  /// Recipes alike but for the diagram they keep are one way, the first's, that names every diagram. A
  /// machine's declared product is left out beside a worked way that is the same act.</summary>
  /// <param name="world">The world whose recipes, collectibles and lang are read.</param>
  /// <param name="code">A full collectible code.</param>
  /// <returns>The ways, the one a bill takes by default first; empty for a code no edge makes.</returns>
  public static IReadOnlyList<BillWay> Ways(IWorldAccessor world, string code)
  {
    IReadOnlyList<BillEdge> routes = Bill.Routes(world, code);
    return
    [
      .. routes
        .Select((edge, at) => (edge, at))
        .Where(w => w.at == 0 || !IsRepeated(w.edge, routes))
        .GroupBy(w => GridBillSource.DiagramTwin(w.edge) ?? $"{w.at}")
        .Select(alike => new Route(
          alike.First().edge,
          alike.First().at,
          [
            .. alike
              .Select(w => w.edge.Grid)
              .OfType<GridRecipe>()
              .Select(RecipeDiagram.Of)
              .OfType<string>()
              .Distinct(),
          ]
        ))
        .GroupBy(r => PlaceOf(world, r.Edge))
        .SelectMany(place =>
          Apart(world, [.. place])
            .Zip(
              place,
              (material, r) =>
                (r.At, Way: new BillWay(r.Edge.Way, place.Key, material))
            )
        )
        .DistinctBy(w => w.Way.Text)
        .OrderBy(w => w.At)
        .Select(w => w.Way),
    ];
  }

  /// <summary>The sources a line of a bill may be switched between: the ways to make its item, and each
  /// other item that passes one of its patterns.</summary>
  /// <param name="world">The world whose recipes, collectibles and lang are read.</param>
  /// <param name="line">A line of a bill.</param>
  /// <param name="choices">The choices the bill was expanded with.</param>
  /// <returns>The sources in a fixed order of items, exactly one of them current; empty for a line with one
  /// source, and for a leaf, a kept item, a byproduct and a furnace's own lines.</returns>
  public static IReadOnlyList<BillOption> Options(
    IWorldAccessor world,
    BillLine line,
    IReadOnlyList<BillChoice> choices
  )
  {
    if (
      line.Kind is not (BillLineKind.Work or BillLineKind.MadeBy)
      || line.Department
        is BillDepartment.Bloomery
          or BillDepartment.Puddling
          or BillDepartment.Cupola
          or BillDepartment.BlastFurnace
    )
      return [];
    (string Pattern, IReadOnlyList<string> Items)[] asked =
    [
      .. (line.Accepts ?? []).Select(p => (p, Bill.Items(world, p))),
    ];
    List<string> items = [.. asked.SelectMany(a => a.Items).Distinct()];
    if (!items.Contains(line.Code))
      items.Insert(0, line.Code);

    IReadOnlyList<BillWay> ways = Ways(world, line.Code);
    string? way = choices.FirstOrDefault(c => c.Of == line.Code)?.Take;
    int current = Math.Max(0, ways.ToList().FindIndex(w => w.Take == way));
    var options = new List<BillOption>();
    foreach (string item in items)
      if (item != line.Code)
        options.Add(
          new BillOption(
            Called(world, item),
            false,
            [
              .. asked
                .Where(a => a.Items.Contains(item))
                .Select(a => new BillChoice(
                  a.Pattern,
                  a.Items[0] == item ? "" : item
                )),
              new BillChoice(item, ""),
            ]
          )
        );
      else if (ways.Count == 0)
        options.Add(new BillOption(Called(world, item), true, []));
      else
        options.AddRange(
          ways.Select(
            (w, i) =>
              new BillOption(
                w.Text,
                i == current,
                [new BillChoice(item, i == 0 ? "" : w.Take)]
              )
          )
        );
    return options.Count > 1 ? options : [];
  }

  // A declared product carries no work of its own: without a block to name, or at a place or of a
  // structure that another way already makes it by, it is that way told again.
  private static bool IsRepeated(BillEdge edge, IReadOnlyList<BillEdge> routes)
  {
    if (edge.Department != BillDepartment.Stores)
      return false;
    if (DeclaredAt(edge) is not { } at)
      return true;
    var pattern = new AssetLocation(at);
    return routes.Any(r =>
      r.Department == BillDepartment.Erecting
      || (
        r.Department != BillDepartment.Stores
        && WildcardUtil.Match(
          pattern,
          new AssetLocation(BillSources.BlockOf(r.Station))
        )
      )
    );
  }

  private static string? DeclaredAt(BillEdge edge) =>
    edge.Inputs.FirstOrDefault(i => i.Use == BillUse.Kept)?.Code;

  private static string PlaceOf(IWorldAccessor world, BillEdge edge) =>
    edge.Department == BillDepartment.Erecting
      ? Lang.Get(ExlibLang.BillDeptErecting)
      : StationName(
        world,
        edge.Department == BillDepartment.Stores
          ? DeclaredAt(edge) ?? edge.Station
          : edge.Station
      ) ?? edge.Station;

  // A way with its place among the routes and the diagrams any one of which it keeps.
  private sealed record Route(
    BillEdge Edge,
    int At,
    IReadOnlyList<string> Diagrams
  );

  /// <summary>For each of several ways at one place what it alone takes: the used-up inputs not every
  /// one of them has, then for those still alike the kept ones; empty where nothing differs. A way of several
  /// diagrams names them even so.</summary>
  private static string[] Apart(
    IWorldAccessor world,
    IReadOnlyList<Route> edges
  )
  {
    string[] used = Differing(world, edges, BillUse.Consumed);
    string[] kept = new string[edges.Count];
    foreach (
      IGrouping<string, int> alike in Enumerable
        .Range(0, edges.Count)
        .GroupBy(i => used[i])
    )
    {
      string[] names = Differing(
        world,
        [.. alike.Select(i => edges[i])],
        BillUse.Kept
      );
      foreach ((int i, string name) in alike.Zip(names))
        kept[i] = name;
    }
    return
    [
      .. used.Zip(
        kept,
        (u, k) => string.Join(", ", new[] { u, k }.Where(n => n.Length > 0))
      ),
    ];
  }

  private static string[] Differing(
    IWorldAccessor world,
    IReadOnlyList<Route> edges,
    BillUse use
  )
  {
    string[] either =
    [
      .. edges.Select(r =>
        use == BillUse.Kept && r.Diagrams.Count > 1
          ? r
            .Diagrams.Select(d => Called(world, d))
            .Aggregate((a, b) => Lang.Get(ExlibLang.ProcesstextEither, a, b))
          : ""
      ),
    ];
    HashSet<string>[] names =
    [
      .. edges.Select(
        (r, i) =>
          r
            .Edge.Inputs.Where(n => n.Use == use)
            .Where(n => Matches(world, n.Code).Length > 0)
            .Where(n => either[i] == "" || !r.Diagrams.Contains(n.Code))
            .Select(n => Called(world, n.Code))
            .ToHashSet()
      ),
    ];
    return
    [
      .. names.Select(
        (own, i) =>
          string.Join(
            ", ",
            own.Where(n => !names.All(o => o.Contains(n)))
              .Append(either[i])
              .Where(n => n.Length > 0)
          )
      ),
    ];
  }

  private static string Heading(BillDepartment department) =>
    department switch
    {
      BillDepartment.Erecting => ExlibLang.BillDeptErecting,
      BillDepartment.Bench => ExlibLang.BillDeptBench,
      BillDepartment.MachineShop => ExlibLang.BillDeptMachineshop,
      BillDepartment.Mill => ExlibLang.BillDeptMill,
      BillDepartment.Smithy => ExlibLang.BillDeptSmithy,
      BillDepartment.Bloomery => ExlibLang.BillDeptBloomery,
      BillDepartment.Puddling => ExlibLang.BillDeptPuddling,
      BillDepartment.Foundry => ExlibLang.BillDeptFoundry,
      BillDepartment.Cupola => ExlibLang.BillDeptCupola,
      BillDepartment.BlastFurnace => ExlibLang.BillDeptBlastfurnace,
      BillDepartment.Stores => ExlibLang.BillDeptStores,
      _ => ExlibLang.BillDeptKept,
    };

  private static BillTextLine Part(IWorldAccessor world, BillLine line)
  {
    ItemStack[] stacks = Stacks(world, line.Code);
    if (stacks.Length == 0)
    {
      LogUnmatched(world, line.Code);
      return new BillTextLine(
        line.Department,
        line,
        [],
        $"{line.Code}: " + Lang.Get(ExlibLang.BillNoroute)
      );
    }
    string name = Called(world, line.Code);
    string counted = Counted(line, name);
    string text = line.Kind switch
    {
      BillLineKind.Work when line.Notes is { Count: > 0 } => Noted(
        world,
        line,
        name
      ),
      BillLineKind.Work => Work(world, line, counted),
      BillLineKind.Byproduct => Lang.Get(ExlibLang.BillByproduct, counted),
      BillLineKind.Any when IsGraded(world, line.Code) => Lang.Get(
        ExlibLang.BillAny,
        counted
      ),
      BillLineKind.MadeBy => MadeBy(world, line, counted),
      BillLineKind.NoRoute => $"{name}: " + Lang.Get(ExlibLang.BillNoroute),
      _ => counted,
    };
    return new BillTextLine(line.Department, line, stacks, text);
  }

  private static string Work(
    IWorldAccessor world,
    BillLine line,
    string counted
  )
  {
    string text = counted;
    if (line.Text.Length > 0 && StationName(world, line.Text) is { } station)
      text += ", " + station;
    if (line.Seconds > 0)
      text +=
        ", "
        + Lang.Get(
          ExlibLang.BillSeconds,
          line.Seconds.ToString("0.#", CultureInfo.InvariantCulture)
        );
    return text;
  }

  private static string Noted(IWorldAccessor world, BillLine line, string name)
  {
    string station =
      line.Text.Length > 0 ? StationName(world, line.Text) ?? "" : "";
    return name
      + string.Concat(
        line.Notes!.Select(note =>
          ", "
          + Lang.Get(
            note.Key,
            [
              .. note.Figures.Select(f =>
                f.ToString("0.##", CultureInfo.InvariantCulture)
              ),
              station,
            ]
          )
        )
      );
  }

  private static string Counted(BillLine line, string name) =>
    line.Kind == BillLineKind.Kept
      ? name
      : Lang.Get(
          ExlibLang.ConstructionInfoStack,
          (line.Kind == BillLineKind.Work ? line.Pieces : line.Count).ToString(
            "0.##",
            CultureInfo.InvariantCulture
          ),
          name
        )
        .Trim();

  private static string MadeBy(
    IWorldAccessor world,
    BillLine line,
    string counted
  ) =>
    line.Text.Length > 0 && StationName(world, line.Text) is { } station
      ? $"{counted}, " + Lang.Get(ExlibLang.BillMadeby, station)
      : counted;

  /// <summary>The name of the first block <paramref name="station"/> (a code, a wildcard or a key
  /// of <see cref="BillSources.RegisterStation"/>) matches; "by hand" for the hand station; the text
  /// itself when it has no domain; "Anvil" and "Clay forming" for the sites of smithing and clay
  /// recipes; null, logged once, when a code matches none.</summary>
  private static string? StationName(IWorldAccessor world, string station)
  {
    if (station == GridBillSource.HandStation)
      return Lang.Get(ExlibLang.BillHand);
    if (station == GridBillSource.AnvilStation)
      return Lang.Get(ExlibLang.BillAnvil);
    if (station == GridBillSource.ClayStation)
      return Lang.Get(ExlibLang.BillClayforming);
    string block = BillSources.BlockOf(station);
    if (!block.Contains(':'))
      return block;
    ItemStack[] stacks = Stacks(world, block);
    if (stacks.Length > 0)
      return stacks[0].GetName();
    LogUnmatched(world, station);
    return null;
  }

  private static void LogUnmatched(IWorldAccessor world, string code)
  {
    bool first;
    lock (Unmatched)
      first = Unmatched.Add(code);
    if (first)
      world.Logger.Warning("Bill text: '{0}' matches no collectible.", code);
  }

  internal static ItemStack[] Stacks(IWorldAccessor world, string code) =>
    [.. Matches(world, code).Take(MaxShown).Select(c => new ItemStack(c))];

  /// <summary>Drops the matches of the patterns read so far.</summary>
  internal static void Forget()
  {
    lock (Matched)
      Matched.Clear();
  }

  /// <summary>Every collectible a line's code names, in the order loaded; a pattern names no block a player
  /// cannot hold unless it names nothing else. Those of a pattern are kept for the world last asked of.</summary>
  private static CollectibleObject[] Matches(IWorldAccessor world, string code)
  {
    if (!code.Contains('*') && !code.Contains("@("))
    {
      var at = new AssetLocation(code);
      CollectibleObject? found =
        (CollectibleObject?)world.GetItem(at) ?? world.GetBlock(at);
      return found == null || found.Code == null ? [] : [found];
    }
    lock (Matched)
    {
      if (!ReferenceEquals(_matchedWorld, world))
        Matched.Clear();
      _matchedWorld = world;
      if (Matched.TryGetValue(code, out CollectibleObject[]? known))
        return known;
    }
    System.Func<AssetLocation, bool> matches = Matcher(code);
    CollectibleObject[] all =
    [
      .. world.Collectibles.Where(c => c?.Code != null && matches(c.Code)),
    ];
    if (Array.Exists(all, IsHoldable))
      all = Array.FindAll(all, IsHoldable);
    lock (Matched)
      return ReferenceEquals(_matchedWorld, world) ? Matched[code] = all : all;
  }

  // A block in no creative tab, or hidden from the handbook, is a state of the world: a thin layer of sand,
  // the turned variant of a placed block.
  private static bool IsHoldable(CollectibleObject made) =>
    made is not Block
    || (
      (
        made.CreativeInventoryTabs?.Any(t => !string.IsNullOrEmpty(t)) == true
        || made.CreativeInventoryStacks != null
      )
      && made.Attributes?["handbook"]["exclude"].AsBool(false) != true
    );

  /// <summary>The name a bill line of <paramref name="code"/> is called by, a pattern's by what its
  /// kinds share.</summary>
  /// <param name="world">The world whose collectibles and lang are read.</param>
  /// <param name="code">A collectible code or a pattern.</param>
  /// <returns>The name; the code itself for one that matches no collectible.</returns>
  public static string Called(IWorldAccessor world, string code) =>
    BillSources.NameOf(code) is { } key ? Lang.Get(key) : AnyName(world, code);

  // Grades are codes alike but for a number (tier1, tier2): the name they share reads as one of them.
  private static bool IsGraded(IWorldAccessor world, string code) =>
    BillSources.NameOf(code) == null
    && Matches(world, code)
      .Select(c => c.Code.ToString())
      .GroupBy(c => Number.Replace(c, "#"))
      .Any(g => g.Count() > 1);

  /// <summary>The name that fits everything <paramref name="code"/> matches: the one name of them all,
  /// without the closing bracket they differ in; else the two names of two; else the words all begin or
  /// end with, the more of them; when they share none, the words found in each wherever they stand, or
  /// where no name begins with one of those the words each of two families of names begin with, else the
  /// word more than half of them end or begin with, else the first's name.</summary>
  internal static string AnyName(IWorldAccessor world, string code)
  {
    string[] full =
    [
      .. Matches(world, code)
        .Select(c => new ItemStack(c).GetName())
        .Distinct(),
    ];
    if (full.Length < 2)
      return full.Length == 0 ? code : full[0];
    string[] names =
      full.Select(n => Bracket.Match(n).Value).Distinct().Count() == 1
        ? full
        : [.. full.Select(n => Bracket.Replace(n, "")).Distinct()];
    if (names.Length == 1)
      return names[0];
    if (names.Length == 2)
      return $"{names[0]} / {names[1]}";
    string[][] words = [.. names.Select(n => n.Split(' '))];
    string start = string.Join(' ', Shared(words));
    string end = string.Join(
      ' ',
      Shared([.. words.Select(w => w.Reverse().ToArray())]).Reverse()
    );
    string common = Trimmed(end.Length > start.Length ? end : start);
    if (common.Length > 0)
      return Capital(common);
    string[] anywhere =
    [
      .. words[0].Where(w => words.All(o => Has(o, w)) && w.Any(char.IsLetter)),
    ];
    IGrouping<string, string[]>[] families =
    [
      .. words.GroupBy(w => w[0], StringComparer.InvariantCultureIgnoreCase),
    ];
    if (families.Length == 2 && !families.Any(f => Has(anywhere, f.Key)))
      return string.Join(
        " / ",
        families.Select(f => string.Join(' ', Shared([.. f]))).Select(Trimmed)
      );
    common = Trimmed(string.Join(' ', anywhere));
    return common.Length > 0
      ? Capital(common)
      : Held(words.Select(w => w[^1]))
        ?? Held(words.Select(w => w[0]))
        ?? full[0];
  }

  // The word more than half of the names have in the same place, capitalised.
  private static string? Held(IEnumerable<string> placed)
  {
    string[] all = [.. placed];
    IGrouping<string, string> top = all.GroupBy(
        w => w,
        StringComparer.InvariantCultureIgnoreCase
      )
      .OrderByDescending(g => g.Count())
      .First();
    string word = Trimmed(top.Key);
    return top.Count() * 2 > all.Length && word.Length > 0
      ? Capital(word)
      : null;
  }

  private static bool Has(string[] words, string word) =>
    words.Contains(word, StringComparer.InvariantCultureIgnoreCase);

  private static string Capital(string name) =>
    char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];

  // A preposition left at the end stood before the word the names differ in ("Sand of").
  private static string Trimmed(string name) =>
    Preposition.Replace(name.Trim(' ', ',', ':', '-'), "");

  private static IEnumerable<string> Shared(string[][] words) =>
    words[0]
      .TakeWhile(
        (word, i) =>
          words.All(w =>
            i < w.Length
            && w[i].Equals(word, StringComparison.InvariantCultureIgnoreCase)
          )
      );

  /// <summary>The test a code written as a wildcard (<c>domain:path-*</c>) or as the game's
  /// regular expression form (<c>domain:@(path-a|path-b)</c>, or <c>@(domain:a|domain:b)</c>
  /// for the whole code) applies to a collectible's code.</summary>
  internal static System.Func<AssetLocation, bool> Matcher(string code)
  {
    int at = code.IndexOf("@(", StringComparison.Ordinal);
    if (at < 0 || (at > 0 && code[at - 1] != ':'))
    {
      var wildcard = new AssetLocation(code);
      return c => WildcardUtil.Match(wildcard, c);
    }
    var expression = new Regex("^" + code[(at + 1)..] + "$");
    if (at == 0)
      return c => expression.IsMatch(c.ToString());
    string domain = code[..(at - 1)];
    return c =>
      (domain == "*" || c.Domain == domain) && expression.IsMatch(c.Path);
  }
}
#endif
