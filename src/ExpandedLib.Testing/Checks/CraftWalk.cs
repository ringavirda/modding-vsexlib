#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Catalogues;
using ExpandedLib.Checks;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Testing;

/// <summary>Walks a mod's whole craft chain from the codes a player takes from the world: every
/// creative-tab kind of a domain must be reached, and every recipe of the domain must be able to
/// fire, round by round.</summary>
/// <remarks>The walk starts from <see cref="GatheredSources"/>, <c>ExlibChecks.Gathered</c> and the
/// kit and fires every edge whose needs are reached: grid, smithing and clay forming recipes,
/// process jobs and route stopping points, <c>ExlibChecks.Produces</c> declarations that name a
/// block, and constructions. Vanilla recipes are not walked.
/// <para>Each fired grid recipe is then crafted once, with the first wildcard variant reached before
/// it fired: at the hand grid when it fits 3 x 3, else at the first placed
/// <see cref="ExpandedLib.Machines.ICraftStation"/> whose orders hold it. A recipe with a
/// <see cref="CraftSequence"/> is crafted at a station by holding its steps, the hand grid must refuse
/// it, and every tool its steps name must be reached. A sequence of the domain must name a job or a loaded
/// grid recipe and shed only loaded items and blocks. The stations are one of each block of the
/// domain with a block entity, completed as a setup's <c>complete</c> does when the entity carries an
/// <see cref="ExpandedLib.Blocks.ExRightClickConstructable"/>, so a construction-gated station
/// crafts instead of refusing; the other edges are followed.</para></remarks>
public static class CraftWalk
{
  /// <summary>The station name <see cref="CraftedEdge.Station"/> carries for a craft in the hand
  /// grid.</summary>
  [CheckHelper("names the hand grid as a crafted edge's station")]
  public const string HandGridName = "the hand grid";

  /// <summary>One grid recipe the walk crafted.</summary>
  /// <param name="Output">The code of the recipe's product.</param>
  /// <param name="Recipe">The recipe's name.</param>
  /// <param name="Station">The code of the placed block it was crafted at, or
  /// <see cref="HandGridName"/>.</param>
  public sealed record CraftedEdge(
    string Output,
    string Recipe,
    string Station
  );

  /// <summary>What one walk read and found.</summary>
  /// <param name="Summary">One line: <c>craft walk &lt;domain&gt;: K kinds, R recipes fired (E executed,
  /// G followed), U undeclared, T on trust, F failures</c>.</param>
  /// <param name="Findings">One line per failure, <c>key | what</c>, less the known rows, then one
  /// per known row that matched no failure; empty when the walk is clean.</param>
  /// <param name="Crafted">Each grid recipe the walk crafted without a refusal.</param>
  public sealed record Result(
    string Summary,
    IReadOnlyList<string> Findings,
    IReadOnlyList<CraftedEdge> Crafted
  )
  {
    /// <summary>Seconds each stage of <see cref="Run"/> took, in order: <c>read edges</c>,
    /// <c>reach</c>, <c>execute</c>, <c>check</c>.</summary>
    public IReadOnlyList<(string Step, double Seconds)> Steps { get; init; } =
    [];

    /// <summary>One line per stage of <see cref="Steps"/>: its name and seconds.</summary>
    public string Timings() =>
      string.Join(
        Environment.NewLine,
        Steps.Select(s => $"{s.Step}: {s.Seconds:F1} s")
      );

    /// <summary>The summary line, then each finding indented.</summary>
    public override string ToString() =>
      string.Join(Environment.NewLine + "  ", [Summary, .. Findings]);
  }

  /// <summary>Walks <paramref name="domain"/>'s craft chain over the recipes <paramref name="world"/>
  /// loaded.</summary>
  /// <param name="world">A world with the domain's mod loaded by <c>LoadAssets</c> and its recipes by
  /// <see cref="TestWorld.LoadRecipes"/>.</param>
  /// <param name="domain">The domain whose kinds and recipes are walked.</param>
  /// <param name="kitFile">The kit: a JSON object from each <c>game:</c> code the player brings in (a
  /// <c>*</c> stands for any states) to <c>{ "route": "how vanilla makes it" }</c>, or to the route
  /// as a bare string. Null or a missing file is an empty kit. A row matching no loaded block or
  /// item is a finding.</param>
  /// <param name="exceptionsFile">The known failures: a JSON object from the key a finding opens
  /// with to <c>{ "why": "...", "task": "..." }</c>, or to the reason as a bare string. A row matching
  /// no finding is a finding. Null or a missing file accepts nothing.</param>
  /// <returns>The summary line and the findings.</returns>
  /// <exception cref="InvalidOperationException">A file is not a JSON object, or a row has no
  /// route or reason.</exception>
  /// <exception cref="Newtonsoft.Json.JsonException">A file is not JSON.</exception>
  public static Result Run(
    TestWorld world,
    string domain,
    string? kitFile,
    string? exceptionsFile
  ) => Run(world, domain, kitFile, exceptionsFile, null);

  /// <summary>As <see cref="Run(TestWorld, string, string?, string?)"/>, crafting only the recipes
  /// whose product <paramref name="owns"/> accepts.</summary>
  /// <remarks>Reading the edges, reaching and every check but the crafting run whole, so every
  /// shard reports the same findings of those. A known row whose key is the product of a recipe
  /// the shard does not craft is not judged stale by it. The shards of one <see cref="Shard"/> split
  /// together report the crafting findings of the whole walk, each of them once.</remarks>
  /// <param name="owns">Whether this walk crafts the recipes making a product code; null crafts
  /// all.</param>
  /// <returns>As <see cref="Run(TestWorld, string, string?, string?)"/>, the summary counting the
  /// recipes this walk crafted as executed.</returns>
  /// <exception cref="InvalidOperationException">A file is not a JSON object, or a row has no
  /// route or reason.</exception>
  /// <exception cref="Newtonsoft.Json.JsonException">A file is not JSON.</exception>
  public static Result Run(
    TestWorld world,
    string domain,
    string? kitFile,
    string? exceptionsFile,
    System.Func<string, bool>? owns
  )
  {
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var steps = new List<(string, double)>();
    void Lap(string step)
    {
      steps.Add((step, watch.Elapsed.TotalSeconds));
      watch.Restart();
    }
    CollectibleObject[] all =
    [
      .. world
        .World.Items.Where(i => i?.Code != null)
        .Cast<CollectibleObject>(),
      .. world.World.Blocks.Where(b => b is { Id: not 0 }),
    ];
    IReadOnlyDictionary<string, string> kit = CraftWalkFiles.Kit(kitFile);
    IReadOnlyDictionary<string, string> known = CraftWalkFiles.Known(
      exceptionsFile
    );
    var found = new List<(string Key, string Line)>();

    var reached = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (string code in Seeded(all, kit).Keys)
      reached[code] = 0;
    foreach (string row in kit.Keys.Where(k => !all.Any(c => Matches(k, c))))
      found.Add((row, $"{row} | kit row matches no loaded block or item"));

    List<WalkEdge> edges = CraftWalkEdges.Read(world, domain, all);
    Lap("read edges");
    var fired = new bool[edges.Count];
    var firedIn = new int[edges.Count];
    int rounds = 0;
    while (true)
    {
      int[] ready =
      [
        .. Enumerable
          .Range(0, edges.Count)
          .Where(i => !fired[i] && Ready(edges[i], reached)),
      ];
      if (ready.Length == 0)
        break;
      rounds++;
      foreach (int i in ready)
      {
        fired[i] = true;
        firedIn[i] = rounds;
        reached.TryAdd(edges[i].Output, rounds);
      }
    }

    Lap("reach");
    var crafted = new List<CraftedEdge>();
    bool[] executed = CraftWalkRuns.Execute(
      world,
      domain,
      edges,
      firedIn,
      reached,
      all,
      found,
      crafted,
      owns
    );
    Lap("execute");

    for (int i = 0; i < edges.Count; i++)
    {
      if (!fired[i] || edges[i].Sequence is not { } sequence)
        continue;
      var named = new HashSet<string>(StringComparer.Ordinal);
      for (int step = 0; step < sequence.Steps.Length; step++)
        foreach (
          string pattern in new[]
          {
            sequence.Steps[step].Tool,
            sequence.Steps[step].Offhand,
          }.OfType<string>()
        )
          if (
            named.Add(pattern)
            && !all.Any(c =>
              reached.ContainsKey(c.Code.ToString()) && Matches(pattern, c)
            )
          )
            found.Add(
              (
                edges[i].Output,
                $"{edges[i].Output} | {edges[i].Name} step {step + 1} names {pattern}, which nothing reached"
              )
            );
    }

    foreach (string machine in CraftSequenceRegistry.Shared.Machines)
    foreach (
      CraftSequence sequence in CraftSequenceRegistry.Shared.Sequences(machine)
    )
    {
      if (new AssetLocation(sequence.Recipe).Domain != domain)
        continue;
      Job? job = JobRegistry.Shared.Find(sequence.Recipe);
      if (
        job == null
        && !world.World.GridRecipes.Any(r =>
          string.Equals(
            r.Name?.ToString(),
            sequence.Recipe,
            StringComparison.OrdinalIgnoreCase
          )
        )
      )
        found.Add(
          (
            sequence.Recipe,
            $"{sequence.Recipe} | the sequence of {machine} names no loaded grid recipe"
          )
        );
      if (
        sequence.Chips is { } chips
        && !all.Any(c => c.Code.Equals(new AssetLocation(chips)))
      )
        found.Add(
          (
            sequence.Recipe,
            $"{sequence.Recipe} | the sequence of {machine} chips {chips}, which no loaded item or block is"
          )
        );
      foreach (CraftStep step in sequence.Steps)
        if (
          step.Draws is { } draws
          && !all.Any(c => c.Code.Equals(new AssetLocation(draws)))
        )
          found.Add(
            (
              sequence.Recipe,
              $"{sequence.Recipe} | the sequence of {machine} draws {draws}, which no loaded item or block is"
            )
          );
      foreach (CraftStep step in sequence.Steps)
        if (
          step.Shape is { } shape
          && world.Api.Assets.TryGet(
            new AssetLocation(shape)
              .WithPathPrefixOnce("shapes/")
              .WithPathAppendixOnce(".json")
          ) == null
        )
          found.Add(
            (
              sequence.Recipe,
              $"{sequence.Recipe} | the sequence of {machine} shapes {shape}, which no loaded asset is"
            )
          );
      AssetLocation[] ingredients =
      [
        .. job?.Inputs.Where(i => !i.IsMetal)
          .Select(i => new AssetLocation(i.Code))
          ?? [],
        .. world
          .World.GridRecipes.Where(r =>
            string.Equals(
              r.Name?.ToString(),
              sequence.Recipe,
              StringComparison.OrdinalIgnoreCase
            )
          )
          .SelectMany(r => r.Ingredients?.Values.AsEnumerable() ?? [])
          .Where(i => i.Code != null)
          .Select(i => i.Code),
      ];
      for (int n = 0; n < sequence.Steps.Length; n++)
        foreach (string pattern in sequence.Steps[n].Uses)
          if (
            !ingredients.Any(i =>
              WildcardUtil.Match(new AssetLocation(pattern), i)
            )
          )
            found.Add(
              (
                sequence.Recipe,
                $"{sequence.Recipe} | the sequence of {machine} step {n + 1} uses {pattern}, which no ingredient of the recipe matches"
              )
            );
      foreach (CraftByproduct by in sequence.Byproducts)
        if (!all.Any(c => c.Code.Equals(new AssetLocation(by.Code))))
          found.Add(
            (
              sequence.Recipe,
              $"{sequence.Recipe} | the sequence of {machine} sheds {by.Code}, which no loaded item or block is"
            )
          );
    }

    Dictionary<string, WalkNeed> undeclared = [];
    for (int i = 0; i < edges.Count; i++)
      if (!fired[i])
        foreach (WalkNeed need in edges[i].Needs)
          if (
            Waits(need, reached)
            && new AssetLocation(need.Label).Domain == "game"
            && undeclared.TryAdd(need.Label, need)
          )
            found.Add(
              (
                need.Label,
                $"{need.Label} | asked for by {edges[i].Name}, in none of GatheredSources, a Gathered declaration or the kit file"
              )
            );

    ILookup<string, CollectibleObject> kinds = all.Where(c =>
        c.Code.Domain == domain
      )
      .ToLookup(ObtainabilityCheck.KindOf);
    string[] asked =
    [
      .. kinds
        .Where(k => k.Any(c => c.CreativeInventoryTabs is { Length: > 0 }))
        .Select(k => k.Key),
    ];
    string[] unreached =
    [
      .. asked.Where(k =>
        !kinds[k].Any(c => reached.ContainsKey(c.Code.ToString()))
      ),
    ];
    var inUnreached = new HashSet<string>(
      unreached.SelectMany(k => kinds[k]).Select(c => c.Code.ToString()),
      StringComparer.Ordinal
    );
    var kindFindings = new List<(string Key, string Line)>();
    foreach (string kind in unreached)
    {
      HashSet<string> members = [.. kinds[kind].Select(c => c.Code.ToString())];
      WalkEdge[] making = [.. edges.Where(e => members.Contains(e.Output))];
      if (making.Length == 0)
      {
        kindFindings.Add(
          (kind, $"{kind} | unreached after round {rounds}: no recipe makes it")
        );
        continue;
      }
      foreach (WalkEdge edge in making)
      {
        WalkNeed blocker = edge.Needs.First(n => Waits(n, reached));
        if (
          undeclared.ContainsKey(blocker.Label)
          || blocker.Codes.Any(inUnreached.Contains)
        )
          continue;
        kindFindings.Add(
          (
            kind,
            $"{kind} | unreached after round {rounds}: {edge.Name} waits on {blocker.Label}, which nothing reaches"
          )
        );
        break;
      }
    }
    if (kindFindings.Count == 0 && undeclared.Count == 0)
      foreach (string kind in unreached)
        kindFindings.Add(
          (
            kind,
            $"{kind} | unreached after round {rounds}: its recipes wait on each other"
          )
        );
    found.AddRange(kindFindings);

    HashSet<string> elsewhere =
    [
      .. owns == null
        ? []
        : edges
          .Where((e, i) => firedIn[i] > 0 && e.Grid != null && !owns(e.Output))
          .Select(e => e.Output),
    ];
    string[] failures =
    [
      .. found.Where(f => !known.ContainsKey(f.Key)).Select(f => f.Line),
      .. known
        .Keys.Where(k => found.All(f => f.Key != k) && !elsewhere.Contains(k))
        .Select(k => $"{k} | known row matches no failure; remove it"),
    ];
    int count = fired.Count(f => f);
    int ran = executed.Count(e => e);
    int trust = Enumerable
      .Range(0, edges.Count)
      .Count(i => fired[i] && edges[i].OnTrust);
    int inputless = ExlibChecks
      .Produced()
      .Count(d => d.Domain == domain && d.At == null);
    Lap("check");
    return new Result(
      $"craft walk {domain}: {asked.Length} kinds, {count} recipes fired ({ran} executed, {count - ran} followed), {inputless} undeclared, {trust} on trust, {failures.Length} failures",
      failures,
      crafted
    )
    {
      Steps = steps,
    };
  }

  /// <summary>The <paramref name="owns"/> of shard number <paramref name="shard"/> of
  /// <paramref name="shards"/>: true for the product codes a stable hash of the code puts in that
  /// shard, so the shards of one split own every code between them and none twice.</summary>
  /// <param name="shard">The shard, from 0 to <paramref name="shards"/> less 1.</param>
  /// <param name="shards">How many shards the walk is split into; at least 1.</param>
  public static System.Func<string, bool> Shard(int shard, int shards) =>
    output => Hash(output) % shards == shard;

  private static int Hash(string text)
  {
    uint hash = 2166136261;
    foreach (char c in text)
      hash = (hash ^ c) * 16777619;
    return (int)(hash & 0x7fffffff);
  }

  /// <summary>The codes among <paramref name="all"/> that need no recipe: those a
  /// <see cref="GatheredSources"/> entry, an <see cref="ExlibChecks.Gathered"/> declaration or a
  /// kit row matches.</summary>
  /// <param name="all">The collectibles the walk covers.</param>
  /// <param name="kit">The kit rows, as <see cref="CraftWalkFiles.Kit"/> reads them.</param>
  /// <returns>Each such code with how it is had: <c>gathered</c> or <c>kit</c>.</returns>
  internal static Dictionary<string, string> Seeded(
    IReadOnlyList<CollectibleObject> all,
    IReadOnlyDictionary<string, string> kit
  )
  {
    IReadOnlyList<GatheredSources.Source> gathered = GatheredSources.All;
    IReadOnlyList<ExlibChecks.Gather> declared = ExlibChecks.GatheredDeclared();
    var seeded = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (CollectibleObject c in all)
      if (
        gathered.Any(s => s.Type == c.ItemClass && Matches(s.Pattern, c))
        || declared.Any(g => Matches(g.Pattern, c))
      )
        seeded[c.Code.ToString()] = "gathered";
      else if (kit.Keys.Any(k => Matches(k, c)))
        seeded[c.Code.ToString()] = "kit";
    return seeded;
  }

  private static bool Matches(string pattern, CollectibleObject c) =>
    AnyOf(pattern) is { } whole
      ? whole.IsMatch(c.Code.ToString())
      : WildcardUtil.Match(new AssetLocation(pattern), c.Code);

  private static bool Waits(WalkNeed need, Dictionary<string, int> reached) =>
    AnyOf(need.Label) is { } whole
      ? !reached.Keys.Any(whole.IsMatch)
      : !need.Codes.Any(reached.ContainsKey);

  /// <summary>The regex an any-of code (<c>@(game:a|game:b.*)</c>) is over the whole
  /// <c>domain:path</c> code; null for any other code, and one that matches nothing for an
  /// any-of whose pattern is not a regex.</summary>
  internal static Regex? AnyOf(string code)
  {
    if (!code.StartsWith("@(", StringComparison.Ordinal))
      return null;
    string body = code.EndsWith(')') ? code[2..^1] : code[2..];
    try
    {
      return new Regex($"^(?:{body})$", RegexOptions.CultureInvariant);
    }
    catch (ArgumentException)
    {
      return new Regex("(?!)");
    }
  }

  private static bool Ready(WalkEdge edge, Dictionary<string, int> reached) =>
    edge.Needs.All(n => !Waits(n, reached));
}
#endif
