using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The process text generator: reads <see cref="ProcessEdge"/>s from registered
/// <see cref="IProcessTextSource"/>s once per world and prints a collectible's action lines, a part-worked
/// stack's progress lines, and the handbook's <c>Created by</c> and <c>Ingredient for</c> lists.
/// </summary>
public sealed class ProcessText {
  /// <summary>The process-wide generator, filled by each mod's <c>Start</c> and built at <c>AssetsFinalize</c>.</summary>
  public static ProcessText Shared { get; } = new();

  /// <summary>Routes a line names before it says how many more there are.</summary>
  public const int NamedRoutes = 2;

  /// <summary>Action lines a tooltip prints, the last of them the count of the rest when there are more.</summary>
  public const int ActionLines = 3;

  /// <summary>Outputs an action line names before it says how many more there are. The <c>Built into</c> and <c>In the grid</c> lines name three.</summary>
  public const int NamedOutputs = 2;

  /// <summary>The lang key of an action: <c>exlib:processtext-action-</c>, the verb and the machine key.
  /// A mod that declares data for a machine supplies the key.</summary>
  /// <param name="verb">The kind of action, such as <c>job</c>, <c>craft</c> or <c>step-turn</c>.</param>
  /// <param name="machine">The machine key; a domain prefix is dropped.</param>
  public static string ActionKey(string verb, string machine) =>
    "exlib:processtext-action-"
    + verb
    + "-"
    + machine[(machine.IndexOf(':') + 1)..];

  private static readonly string[] RankedSources =
  [
    ProcessJobTextSource.SourceId,
    "exlib:machiningjobs",
    "exlib:craftsequences",
    JobTextSource.SourceId,
    "exlib:recipediagrams",
  ];

  private const int NamedBuilds = 3;

  private const int NoteRank = 90;
  private const int BuildsRank = 99;

  /// <summary>The lang key of a machine's name as a process line says it: <c>exlib:processtext-machine-</c>
  /// and the machine key. A mod that declares data for a machine supplies the key.</summary>
  /// <param name="machine">The machine key a craft sequence, job or machine kind is filed under; a domain prefix is dropped.</param>
  public static string StationKey(string machine) =>
    "exlib:processtext-machine-" + machine[(machine.IndexOf(':') + 1)..];

  /// <summary>Empties <see cref="Shared"/>; run when a world starts loading.</summary>
  internal static void ResetForWorld() => Shared.Clear();

  private readonly List<IProcessTextSource> _sources = [];
  private readonly List<IProgressReader> _readers = [];
  private readonly List<(
    string Input,
    string Output,
    System.Func<ItemStack, bool> Takes
  )> _gates = [];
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

  /// <summary>Adds a condition on every action edge from <paramref name="input"/> to <paramref name="output"/>,
  /// whichever source declared it: the stack's tooltip prints the edge only when <paramref name="takes"/> accepts
  /// the stack, beside the edge's own <see cref="ProcessEdge.Takes"/>. Gates stack.</summary>
  /// <param name="input">Full code of the edge's input, compared ignoring case.</param>
  /// <param name="output">Full code of the edge's output, compared ignoring case.</param>
  /// <param name="takes">Asked with the stack the tooltip is of.</param>
  public void Gate(
    string input,
    string output,
    System.Func<ItemStack, bool> takes
  ) => _gates.Add((input, output, takes));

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

  /// <summary>The lines of <paramref name="stack"/>'s tooltip: the lines of its progress state when it is
  /// part worked, else the action lines of what it can be used for.</summary>
  /// <remarks>Action lines come from the edges that take the stack's collectible in, whose
  /// <see cref="ProcessEdge.Action"/> is set, that are not <see cref="ProcessEdge.HandbookOnly"/> and whose
  /// <see cref="ProcessEdge.Takes"/> accepts the stack. Sources not named below come first in registration
  /// order, then shear jobs, machining jobs, craft sequences, diagram recipes, notes (edges that make
  /// nothing) and builds. Edges of one action make one line, naming two outputs and counting the rest;
  /// outputs that print the same name count once. A hand edge beside a machine edge of the same input and
  /// output adds an <c>Or</c> line after the machine's. Past <see cref="ActionLines"/> lines the last is
  /// the count of the rest, and what stands before it is the notes, then the first lines in order; a note is
  /// never the line that is dropped.</remarks>
  /// <returns>Zero to <see cref="ActionLines"/> translated lines, or the progress lines.</returns>
  public IReadOnlyList<string> Lines(ItemStack stack, ProcessWords words) {
    if (ProgressOf(stack) is { } state)
      return state.Lines ?? Progress(stack, state, words);
    return Actions(stack, words);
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
    Routes(
      EdgesFor(code)
        .Where(e =>
          e.Process.Length > 0 && Same(e.Output, code) && e.Into == null
        )
    );

  private List<(ProcessEdge Edge, List<ProcessEdge> Hand)> UsedRoutes(
    string code
  ) =>
    Routes(
      EdgesFor(code).Where(e => e.Process.Length > 0 && Same(e.Input, code))
    );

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
            ? a["item:".Length..]
              .Split('|')
              .Select(code => Lower(words.ItemName(code)))
              .Aggregate(
                (first, next) =>
                  words.Say(ExlibLang.ProcesstextEither, [first, next])
              )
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

  private List<string> Actions(ItemStack stack, ProcessWords words) {
    string code = stack.Collectible.Code.ToString();
    string own = words.StackName(stack);
    List<ProcessEdge> edges =
    [
      .. Edges
        .Where(e =>
          e.Action != null
          && !e.HandbookOnly
          && Same(e.Input, code)
          && (e.Takes?.Invoke(stack) ?? true)
          && _gates.All(g =>
            !Same(g.Input, e.Input)
            || !Same(g.Output, e.Output)
            || g.Takes(stack)
          )
        )
        .OrderBy(Rank),
    ];
    bool Pair(ProcessEdge a, ProcessEdge b) =>
      Same(a.Input, b.Input) && Same(a.Output, b.Output);
    edges.RemoveAll(b =>
      b.Action == ExlibLang.ProcesstextActionBuilt
      && edges.Any(m =>
        m.Action != ExlibLang.ProcesstextActionBuilt && Pair(m, b)
      )
    );
    var groups =
      new List<(
        string Action,
        List<string> Outputs,
        List<string> Or,
        bool Three
      )>();
    foreach (ProcessEdge edge in edges) {
      if (edge.Hand && edges.Any(m => !m.Hand && Pair(m, edge)))
        continue;
      string action = words.Say(edge.Action!, edge.ActionArgs ?? []);
      int at = groups.FindIndex(g => g.Action == action);
      if (at < 0) {
        groups.Add(
          (
            action,
            [],
            [],
            edge.Action
              is ExlibLang.ProcesstextActionBuilt
                or ExlibLang.ProcesstextActionDiagram
          )
        );
        at = groups.Count - 1;
      }
      string output =
        edge.Output.Length == 0 ? "" : OutputText(words, edge, own);
      if (output.Length > 0 && !groups[at].Outputs.Contains(output))
        groups[at].Outputs.Add(output);
    }
    foreach (ProcessEdge hand in edges.Where(e => e.Hand)) {
      ProcessEdge? twin = edges.FirstOrDefault(m => !m.Hand && Pair(m, hand));
      if (twin == null)
        continue;
      string twinAction = words.Say(twin.Action!, twin.ActionArgs ?? []);
      string or = words.Say(
        ExlibLang.ProcesstextActionOr,
        [LowerFirst(words.Say(hand.Action!, hand.ActionArgs ?? []))]
      );
      List<string> held = groups.First(g => g.Action == twinAction).Or;
      if (!held.Contains(or))
        held.Add(or);
    }
    for (int i = 0; i < groups.Count; i++)
      for (int j = groups.Count - 1; j > i; j--) {
        if (
          groups[i].Outputs.Count == 0
          || !groups[i].Outputs.SequenceEqual(groups[j].Outputs)
        )
          continue;
        groups[i]
          .Or.Add(
            words.Say(
              ExlibLang.ProcesstextActionOr,
              [LowerFirst(groups[j].Action)]
            )
          );
        groups[i].Or.AddRange(groups[j].Or);
        groups.RemoveAt(j);
      }
    List<(string Text, bool Note)> lines = [];
    foreach (
      (
        string action,
        List<string> outputs,
        List<string> or,
        bool three
      ) in groups
    ) {
      lines.Add(
        outputs.Count == 0
          ? (action, true)
          : (
            words.Say(
              ExlibLang.ProcesstextActionLine,
              [action, OutputList(words, outputs, three)]
            ),
            false
          )
      );
      lines.AddRange(or.Select(o => (o, false)));
    }
    if (lines.Count <= ActionLines)
      return [.. lines.Select(l => l.Text)];
    int notes = Math.Min(lines.Count(l => l.Note), ActionLines - 1);
    int plain = ActionLines - 1 - notes;
    var kept = new List<string>();
    foreach ((string text, bool note) in lines)
      if (note ? notes-- > 0 : plain-- > 0)
        kept.Add(text);
    kept.Add(
      words.Say(ExlibLang.ProcesstextActionMore, [lines.Count - kept.Count])
    );
    return kept;
  }

  private static int Rank(ProcessEdge edge) {
    if (
      edge.Source == ConstructionTextSource.SourceId
      || edge.Action == ExlibLang.ProcesstextActionBuilt
    )
      return BuildsRank;
    if (edge.Output.Length == 0)
      return NoteRank;
    int at = Array.IndexOf(RankedSources, edge.Source);
    return at < 0 ? 0 : at + 1;
  }

  private string OutputText(ProcessWords words, ProcessEdge edge, string own) {
    var location = new AssetLocation(edge.Output);
    bool bare = edge.Action == ExlibLang.ProcesstextActionDiagram;
    string? keyed = bare
      ? null
      : words.SayIf?.Invoke(
        location.Domain + ":itemcount-" + location.Path,
        [edge.OutputCount]
      );
    if (keyed != null)
      return keyed;
    string name =
      bare && words.Layout != null ? LowerName(words.Layout(edge.Output))
      : edge.FullName ? LowerName(words.ItemName(edge.Output))
      : ShortName(words.ItemName(edge.Output), own);
    return edge.OutputCount <= 1 || bare
      ? name
      : words.Say(ExlibLang.ProcesstextTimes, [edge.OutputCount, name]);
  }

  private static string OutputList(
    ProcessWords words,
    List<string> outputs,
    bool three
  ) =>
    outputs.Count switch {
      1 => outputs[0],
      NamedOutputs => words.Say(
        ExlibLang.ProcesstextListAnd,
        [outputs[0], outputs[1]]
      ),
      NamedBuilds when three => words.Say(
        ExlibLang.ProcesstextListThree,
        [outputs[0], outputs[1], outputs[2]]
      ),
      _ when three => words.Say(
        ExlibLang.ProcesstextListMoreThree,
        [outputs[0], outputs[1], outputs[2], outputs.Count - NamedBuilds]
      ),
      _ => words.Say(
        ExlibLang.ProcesstextListMore,
        [outputs[0], outputs[1], outputs.Count - NamedOutputs]
      ),
    };

  private string ShortName(string name, string own) {
    string[] words = name.Split(' ');
    string[] held = own.Split(' ');
    static bool Match(string a, string b) =>
      string.Equals(
        a.Trim('(', ')', ','),
        b.Trim('(', ')', ','),
        StringComparison.OrdinalIgnoreCase
      );
    int head = 0;
    while (
      head < words.Length - 1
      && head < held.Length
      && Match(words[head], held[head])
    )
      head++;
    int tail = 0;
    while (
      head + tail < words.Length - 1
      && tail < held.Length - head
      && Match(words[^(tail + 1)], held[^(tail + 1)])
    )
      tail++;
    if (head > 0 && words[head].StartsWith('('))
      head = 0;
    return LowerName(
      string.Join(' ', words.Skip(head).Take(words.Length - head - tail))
    );
  }

  private string LowerName(string name) =>
    ProperNouns.Contains(name)
      ? name
      : string.Join(
        ' ',
        name.Split(' ')
          .Select(w =>
            string.Join(
              '-',
              w.Split('-')
                .Select(part =>
                  IsTitleCase(part) && !ProperNouns.Contains(part)
                    ? part[..Lead(part)]
                      + char.ToLowerInvariant(part[Lead(part)])
                      + part[(Lead(part) + 1)..]
                    : part
                )
            )
          )
      );

  private static int Lead(string word) =>
    word.Length - word.TrimStart('(').Length;

  private static bool IsTitleCase(string word) {
    int at = Lead(word);
    return word.Length > at + 1
      && char.IsUpper(word[at])
      && char.IsLower(word[at + 1]);
  }

  private static string LowerFirst(string text) =>
    text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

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
          $"{edge.Input}|{edge.Output}|{edge.Station}|{edge.Process}|{edge.Into}|{edge.Action}".ToLowerInvariant();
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

  /// <summary>Drops every source, gate, reader and edge, and the proper-noun names.</summary>
  public void Clear() {
    _sources.Clear();
    _gates.Clear();
    _readers.Clear();
    ProperNouns.Clear();
    _world = null;
    _edges = null;
  }
}
