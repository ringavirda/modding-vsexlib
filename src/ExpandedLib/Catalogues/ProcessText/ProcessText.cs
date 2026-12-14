using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The process text generator: reads <see cref="ProcessEdge"/>s from registered
/// <see cref="IProcessTextSource"/>s once per world and prints a collectible's <c>Made from</c> and
/// <c>Used for</c> lines and a part-worked stack's progress pair.
/// </summary>
public sealed class ProcessText {
  /// <summary>The process-wide generator, filled by each mod's <c>Start</c> and built at <c>AssetsFinalize</c>.</summary>
  public static ProcessText Shared { get; } = new();

  /// <summary>Routes a line names before it says how many more there are.</summary>
  public const int NamedRoutes = 2;

  /// <summary>The lang key of a machine's name as a process line says it: <c>exlib:processtext-machine-</c>
  /// and the machine key. A mod that declares data for a machine supplies the key.</summary>
  /// <param name="machine">The machine key a craft sequence, job or machine kind is filed under; a domain prefix is dropped.</param>
  public static string StationKey(string machine) =>
    "exlib:processtext-machine-" + machine[(machine.IndexOf(':') + 1)..];

  /// <summary>Empties <see cref="Shared"/>; run when a world starts loading.</summary>
  internal static void ResetForWorld() => Shared.Clear();

  private readonly List<IProcessTextSource> _sources = [];
  private readonly List<IProgressReader> _readers = [];
  private IWorldAccessor? _world;
  private List<ProcessEdge>? _edges;

  /// <summary>Names that keep their capital when a name is set lower case inside a line: the whole name
  /// or its first word, compared ignoring case.</summary>
  public ISet<string> ProperNouns { get; } =
    new HashSet<string>(StringComparer.OrdinalIgnoreCase);

  /// <summary>Adds <paramref name="source"/>. Sources are read in registration order, so an item's lines
  /// list the first-registered source's routes first. A source whose <see cref="IProcessTextSource.Id"/>
  /// is already held is ignored.</summary>
  public void Register(IProcessTextSource source) {
    if (_sources.Any(s => s.Id == source.Id))
      return;
    _sources.Add(source);
    _edges = null;
  }

  /// <summary>Adds <paramref name="reader"/>; the first reader that claims and reads a stack answers for it.
  /// A reader already registered is ignored.</summary>
  public void RegisterReader(IProgressReader reader) {
    if (!_readers.Contains(reader))
      _readers.Add(reader);
  }

  /// <summary>Reads every source's edges now, for <paramref name="world"/>.</summary>
  public void Build(IWorldAccessor world) {
    _world = world;
    _edges = null;
    _ = Edges;
  }

  /// <summary>Every edge, in source registration order and then declaration order; empty before
  /// <see cref="Build"/>. Built on first read after a change and kept.</summary>
  public IReadOnlyList<ProcessEdge> Edges => _edges ??= Collect();

  /// <summary>The edges that take <paramref name="code"/> in or make it, in <see cref="Edges"/> order.</summary>
  /// <param name="code">Full collectible code, compared ignoring case.</param>
  public IReadOnlyList<ProcessEdge> EdgesFor(string code) =>
    [.. Edges.Where(e => Same(e.Input, code) || Same(e.Output, code))];

  /// <summary>Whether a data edge or a progress reader names <paramref name="collectible"/>.</summary>
  public bool Names(CollectibleObject collectible) =>
    (
      collectible.Code != null
      && EdgesFor(collectible.Code.ToString()).Count > 0
    ) || _readers.Any(r => r.Claims(collectible));

  /// <summary>The progress of <paramref name="stack"/>, or null when no reader knows it as part worked.</summary>
  public ProgressState? ProgressOf(ItemStack stack) {
    foreach (IProgressReader reader in _readers)
      if (
        reader.Claims(stack.Collectible)
        && reader.TryRead(stack, out ProgressState? state)
      )
        return state;
    return null;
  }

  /// <summary>The lines of <paramref name="stack"/>'s tooltip: the progress pair for a part-worked stack,
  /// else <c>Made from</c> and <c>Used for</c> where it has routes.</summary>
  /// <returns>Zero to two translated lines.</returns>
  public IReadOnlyList<string> Lines(ItemStack stack, ProcessWords words) {
    if (ProgressOf(stack) is { } state)
      return Progress(stack, state, words);
    string code = stack.Collectible.Code.ToString();
    return
    [
      .. new[] { MadeFrom(code, words), UsedFor(code, words) }.OfType<string>(),
    ];
  }

  /// <summary>The <c>Made from</c> line of <paramref name="code"/>.</summary>
  /// <returns>The translated line, or null when no edge makes it.</returns>
  public string? MadeFrom(string code, ProcessWords words) =>
    Line(
      words,
      ExlibLang.ProcesstextMadefrom,
      MadeRoutes(code),
      MadeBody(words)
    );

  /// <summary>The <c>Used for</c> line of <paramref name="code"/>.</summary>
  /// <returns>The translated line, or null when no edge takes it in.</returns>
  public string? UsedFor(string code, ProcessWords words) =>
    Line(
      words,
      ExlibLang.ProcesstextUsedfor,
      UsedRoutes(code),
      UsedBody(words)
    );

  /// <summary>Every route that makes <paramref name="code"/>, one entry each: the head the <c>Made from</c>
  /// line names it by, then each detail on its own line. A hand route beside a machine route folds into
  /// the machine route's head and adds its details after the machine's.</summary>
  /// <param name="code">Full collectible code, compared ignoring case.</param>
  /// <param name="words">The lookups the text is printed with.</param>
  /// <returns>The entries in <see cref="Edges"/> order; empty when no edge makes the collectible.</returns>
  public IReadOnlyList<ProcessListEntry> CreatedBy(
    string code,
    ProcessWords words
  ) => Entries(words, MadeRoutes(code), MadeBody(words), r => [r.Edge.Input]);

  /// <summary>Every route that takes <paramref name="code"/> in, one entry each, in the form of
  /// <see cref="CreatedBy"/>.</summary>
  /// <param name="code">Full collectible code, compared ignoring case.</param>
  /// <param name="words">The lookups the text is printed with.</param>
  /// <returns>The entries in <see cref="Edges"/> order; empty when no edge takes the collectible in.</returns>
  public IReadOnlyList<ProcessListEntry> IngredientFor(
    string code,
    ProcessWords words
  ) => Entries(words, UsedRoutes(code), UsedBody(words), r => [r.Edge.Output]);

  private List<(ProcessEdge Edge, List<ProcessEdge> Hand)> MadeRoutes(
    string code
  ) =>
    Routes(EdgesFor(code).Where(e => Same(e.Output, code) && e.Into == null));

  private List<(ProcessEdge Edge, List<ProcessEdge> Hand)> UsedRoutes(
    string code
  ) => Routes(EdgesFor(code).Where(e => Same(e.Input, code)));

  private System.Func<ProcessEdge, string, string> MadeBody(
    ProcessWords words
  ) =>
    (edge, phrase) =>
      words.Say(
        ExlibLang.ProcesstextIn,
        [Counted(words, edge.InputCount, edge.Input), phrase]
      );

  private System.Func<ProcessEdge, string, string> UsedBody(
    ProcessWords words
  ) =>
    (edge, phrase) =>
      edge.Into != null
        ? words.Say(edge.Into, [Lower(words.ItemName(edge.Output))])
        : words.Say(
          ExlibLang.ProcesstextOut,
          [phrase, Counted(words, edge.OutputCount, edge.Output)]
        );

  private List<ProcessListEntry> Entries(
    ProcessWords words,
    List<(ProcessEdge Edge, List<ProcessEdge> Hand)> routes,
    System.Func<ProcessEdge, string, string> body,
    System.Func<(ProcessEdge Edge, List<ProcessEdge> Hand), string[]> codes
  ) =>
    [
      .. routes.Select(r => new ProcessListEntry(
        RouteText(words, r, body, false),
        [
          .. new[] { r.Edge }
            .Concat(r.Hand)
            .SelectMany(e => e.Details)
            .Select(d => DetailText(words, d).TrimStart(' ', ',', ';')),
        ],
        codes(r)
      )),
    ];

  private static List<(ProcessEdge Edge, List<ProcessEdge> Hand)> Routes(
    IEnumerable<ProcessEdge> edges
  ) {
    List<ProcessEdge> all = [.. edges];
    bool Pair(ProcessEdge a, ProcessEdge b) =>
      Same(a.Input, b.Input) && Same(a.Output, b.Output);
    var routes = new List<(ProcessEdge, List<ProcessEdge>)>();
    foreach (ProcessEdge edge in all) {
      if (edge.Hand && all.Any(m => !m.Hand && Pair(m, edge)))
        continue;
      routes.Add(
        (edge, edge.Hand ? [] : [.. all.Where(h => h.Hand && Pair(h, edge))])
      );
    }
    return routes;
  }

  private string? Line(
    ProcessWords words,
    string headKey,
    List<(ProcessEdge Edge, List<ProcessEdge> Hand)> routes,
    System.Func<ProcessEdge, string, string> body
  ) {
    if (routes.Count == 0)
      return null;
    List<string> parts =
    [
      .. routes.Select(r => RouteText(words, r, body, true)),
    ];
    string joined = parts[0];
    for (int i = 1; i < Math.Min(parts.Count, NamedRoutes); i++)
      joined = words.Say(ExlibLang.ProcesstextOr, [joined, parts[i]]);
    if (parts.Count > NamedRoutes)
      joined = words.Say(
        ExlibLang.ProcesstextMore,
        [joined, parts.Count - NamedRoutes]
      );
    return words.Say(headKey, [joined]);
  }

  private string RouteText(
    ProcessWords words,
    (ProcessEdge Edge, List<ProcessEdge> Hand) route,
    System.Func<ProcessEdge, string, string> body,
    bool details
  ) {
    string phrase = Phrase(words, route.Edge, details);
    foreach (ProcessEdge hand in route.Hand)
      phrase = words.Say(
        ExlibLang.ProcesstextHandor,
        [phrase, Phrase(words, hand, details)]
      );
    return body(route.Edge, phrase);
  }

  private string Phrase(ProcessWords words, ProcessEdge edge, bool details) {
    string phrase = words.Say(
      edge.Process,
      [Lower(words.ItemName(edge.Input)), Lower(words.ItemName(edge.Output))]
    );
    if (edge.Station != null)
      phrase = words.Say(
        ExlibLang.ProcesstextAt,
        [phrase, words.Say(edge.Station, [])]
      );
    if (details)
      foreach (ProcessDetail detail in edge.Details)
        phrase += DetailText(words, detail);
    return phrase;
  }

  private string DetailText(ProcessWords words, ProcessDetail detail) =>
    words.Say(
      detail.Key,
      [
        .. detail.Args.Select(a =>
          a.StartsWith("item:", StringComparison.Ordinal)
            ? Lower(words.ItemName(a["item:".Length..]))
            : a
        ),
      ]
    );

  private string Counted(ProcessWords words, int count, string code) {
    string name = Lower(words.ItemName(code));
    return count <= 1
      ? words.Say(ExlibLang.ProcesstextOne, [name])
      : words.Say(ExlibLang.ProcesstextCount, [count, name]);
  }

  private IReadOnlyList<string> Progress(
    ItemStack stack,
    ProgressState state,
    ProcessWords words
  ) {
    string output = StripShared(
      words.ItemName(state.Output),
      words.StackName(stack)
    );
    string next =
      state.NextTool == null
        ? words.Say(ExlibLang.ProgressNext, [state.NextText])
        : words.Say(
          ExlibLang.ProgressNextTool,
          [state.NextText, state.NextTool]
        );
    return
    [
      words.Say(
        ExlibLang.ProgressUnfinished,
        [Lower(output), state.Done, state.Total, words.Say(state.UnitKey, [])]
      ),
      next,
    ];
  }

  private static string StripShared(string name, string own) {
    static string Word(string w) => w.Trim('(', ')', ',', ' ');
    HashSet<string> held = new(
      own.Split(' ').Select(Word),
      StringComparer.OrdinalIgnoreCase
    );
    string[] words = name.Split(' ');
    int skip = 0;
    while (skip < words.Length - 1 && held.Contains(Word(words[skip])))
      skip++;
    return string.Join(' ', words.Skip(skip));
  }

  private string Lower(string name) {
    if (name.Length == 0 || ProperNouns.Contains(name))
      return name;
    string first = name.Split(' ')[0];
    return ProperNouns.Contains(first)
      ? name
      : char.ToLowerInvariant(name[0]) + name[1..];
  }

  private static bool Same(string a, string b) =>
    string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

  private List<ProcessEdge> Collect() {
    var edges = new List<ProcessEdge>();
    if (_world == null)
      return edges;
    var seen = new Dictionary<string, int>();
    foreach (IProcessTextSource source in _sources)
      foreach (ProcessEdge edge in source.Edges(_world)) {
        if (Same(edge.Input, edge.Output))
          continue;
        string key =
          $"{edge.Input}|{edge.Output}|{edge.Station}|{edge.Process}|{edge.Into}".ToLowerInvariant();
        if (seen.TryGetValue(key, out int held)) {
          if (edge.Hand && !edges[held].Hand)
            edges[held] = edge;
          continue;
        }
        seen[key] = edges.Count;
        edges.Add(edge);
      }
    return edges;
  }

  /// <summary>Drops every source, reader and edge, and the proper-noun names.</summary>
  public void Clear() {
    _sources.Clear();
    _readers.Clear();
    ProperNouns.Clear();
    _world = null;
    _edges = null;
  }
}
