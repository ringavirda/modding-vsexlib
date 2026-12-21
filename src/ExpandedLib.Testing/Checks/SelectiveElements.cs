using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Testing;

/// <summary>
/// Guards the <c>selectiveElements</c> a definition writes, and the <c>addElements</c> and
/// <c>removeElements</c> of its construction stages, against the shape it points at.
/// </summary>
/// <remarks>An exact name draws its element and drops the children; the subtree form is
/// <c>Base/*</c>. The matching rule is in exdocs/exlib/design/mechanics/process-extension.md.</remarks>
public static class SelectiveElements {
  /// <summary>What one run read and found.</summary>
  /// <param name="Lists">The <c>selectiveElements</c> arrays read, in <c>shape</c> and every
  /// <c>shapebytype</c> entry, and the <c>stages</c> tables with element names.</param>
  /// <param name="Paths">The paths across those arrays and the stage element names.</param>
  /// <param name="Findings">One line per definition and path, as
  /// <c>{golden path}: {path}: {reason}</c>.</param>
  public sealed record Result(
    int Lists,
    int Paths,
    IReadOnlyList<string> Findings
  );

  /// <summary>Runs the rule over every <c>selectiveElements</c> array in <paramref name="defs"/>,
  /// and over the <c>addElements</c> and <c>removeElements</c> names of each <c>stages</c> table
  /// judged as <c>name/*</c>, a layout's elements among them, against the <c>base</c> shapes of the object that carries them.</summary>
  /// <remarks>A path ending in <c>/*</c> or in a prefix wildcard such as <c>Axle*</c> names the
  /// subtree and passes; an exact name is a finding when that element has children. A shape of
  /// another domain is not read. On a definition with <c>shapebytype</c>, a list beside no
  /// <c>base</c> is the one <c>ToJson</c> spreads into the entries, which are read instead.</remarks>
  /// <param name="defs">The definitions to read.</param>
  /// <param name="domain">The mod's domain; a <c>base</c> naming another domain is skipped.</param>
  /// <param name="shapesDirectory">The mod's <c>assets/{domain}/shapes</c> folder.</param>
  /// <returns>The arrays and paths read, and one finding per path that names no element, drops
  /// the children of one, or sits beside no <c>base</c> or beside a shape file that does not
  /// exist; no findings when clean.</returns>
  /// <exception cref="Newtonsoft.Json.JsonReaderException">A shape is not a JSON object.</exception>
  public static Result Check(
    IEnumerable<IExDef> defs,
    string domain,
    string shapesDirectory
  ) {
    var shapes = new Dictionary<string, JArray?>(StringComparer.Ordinal);
    int lists = 0,
      paths = 0;
    var findings = new List<string>();

    void Visit(JToken node, string golden, bool spread) {
      if (node is JObject obj) {
        string? shape = (string?)obj["base"];
        if (
          obj["selectiveElements"] is JArray selective
          && (shape != null || !spread)
        ) {
          lists++;
          foreach (string path in selective.Select(s => (string)s!)) {
            paths++;
            if (
              Verdict(shape, path, domain, shapes, shapesDirectory) is { } finding
            )
              findings.Add($"{golden}: {path}: {finding}");
          }
        }
        foreach (JProperty p in obj.Properties())
          Visit(p.Value, golden, spread);
      } else if (node is JArray array)
        foreach (JToken item in array)
          Visit(item, golden, spread);
    }

    foreach (IExDef def in defs) {
      JToken json = def is ExBlockDef block
        ? DefinitionLayouts.Resolved(block)
        : def.ToJson();
      string golden = DefinitionGoldens.RelativePath(def);
      Visit(
        json,
        golden,
        json is JObject { } root && root["shapebytype"] is JObject
      );
      var bases = new List<string?>();
      if ((json as JObject)?["shape"] is JObject own)
        bases.Add((string?)own["base"]);
      if ((json as JObject)?["shapebytype"] is JObject byType)
        bases.AddRange(
          byType
            .Properties()
            .Select(p => (string?)(p.Value as JObject)?["base"])
        );
      bases = [.. bases.Where(b => b != null).Distinct()];
      foreach (JArray stages in json.SelectTokens("$..stages").OfType<JArray>()) {
        bool counted = false;
        foreach (JObject stage in stages.OfType<JObject>())
          foreach (string field in new[] { "addElements", "removeElements" })
            if (stage[field] is JArray names)
              foreach (string name in names.Select(n => (string)n!)) {
                if (!counted) {
                  lists++;
                  counted = true;
                }
                paths++;
                foreach (string? shape in (bases.Count == 0 ? [null] : bases))
                  if (
                    Verdict(
                      shape,
                      name + "/*",
                      domain,
                      shapes,
                      shapesDirectory
                    ) is { } finding
                  )
                    findings.Add($"{golden}: {name}/*: {finding}");
              }
      }
    }
    return new Result(
      lists,
      paths,
      [
        .. findings
          .Distinct(StringComparer.Ordinal)
          .Order(StringComparer.Ordinal),
      ]
    );
  }

  /// <summary>Judges the element paths a block entity composes at run time, in order, as the game matches
  /// them: each is run through the game's selective matching over the shape's elements, and a path whose
  /// element, or any element below it, is not drawn is a finding. A bare group name written before its
  /// <c>/*</c> draws the group without its children, so the list <c>Vessel/Shell</c>, <c>Vessel/Shell/*</c>
  /// is judged as the game takes it, bare first.</summary>
  /// <param name="paths">The composed list, in the order the game reads it.</param>
  /// <param name="shapeFile">The shape file the list is drawn from, a JSON object with an
  /// <c>elements</c> array.</param>
  /// <returns>One finding per path that names no element or leaves part of its subtree undrawn; empty when
  /// every named subtree is drawn whole.</returns>
  /// <exception cref="IOException">The shape file cannot be read.</exception>
  /// <exception cref="Newtonsoft.Json.JsonReaderException">The shape file is not a JSON object.</exception>
  public static IReadOnlyList<string> Composed(
    IReadOnlyList<string> paths,
    string shapeFile
  ) {
    JArray roots =
      JObject.Parse(File.ReadAllText(shapeFile))["elements"] as JArray ?? [];
    var drawn = new HashSet<string>(StringComparer.Ordinal);
    string[] keep = [.. paths];
    Draw(roots, keep, "", drawn);
    var findings = new List<string>();
    foreach (string path in paths) {
      string[] core = path.Split('/');
      if (core[^1] == "*")
        core = core[..^1];
      if (core.Length == 0)
        continue;
      var named = new List<string>();
      Named(roots, core, 0, "", named);
      if (named.Count == 0) {
        findings.Add($"{path}: names no element");
        continue;
      }
      string[] dropped =
      [
        .. named
          .SelectMany(n => Subtree(roots, n.Split('/')))
          .Where(n => !drawn.Contains(n))
          .Distinct(StringComparer.Ordinal),
      ];
      if (dropped.Length > 0)
        findings.Add(
          $"{path}: the game does not draw {dropped.Length} of its elements, "
            + $"first {dropped[0]}; write {string.Join('/', core)}/*"
        );
    }
    return findings;
  }

  private static void Draw(
    JArray level,
    string[]? keep,
    string prefix,
    HashSet<string> drawn
  ) {
    foreach (JToken element in level) {
      string name = (string?)element["name"] ?? "";
      string[]? childKeep = null;
      if (
        keep != null
        && !CollectibleViews.SelectiveMatch(name, keep, out childKeep)
      )
        continue;
      string path = prefix + name;
      drawn.Add(path);
      Draw(element["children"] as JArray ?? [], childKeep, path + "/", drawn);
    }
  }

  private static void Named(
    JArray level,
    string[] segments,
    int at,
    string prefix,
    List<string> named
  ) {
    string segment = segments[at];
    bool last = at == segments.Length - 1;
    foreach (JToken element in level) {
      string name = (string?)element["name"] ?? "";
      bool match = segment.EndsWith('*')
        ? name.StartsWith(segment[..^1], StringComparison.Ordinal)
        : name == segment;
      if (!match)
        continue;
      string path = prefix + name;
      if (last)
        named.Add(path);
      else
        Named(
          element["children"] as JArray ?? [],
          segments,
          at + 1,
          path + "/",
          named
        );
    }
  }

  private static IEnumerable<string> Subtree(JArray roots, string[] path) {
    JArray level = roots;
    JToken? element = null;
    foreach (string name in path) {
      element = level.FirstOrDefault(e => (string?)e["name"] == name);
      if (element == null)
        yield break;
      level = element["children"] as JArray ?? [];
    }
    var stack = new Stack<(JToken Element, string Path)>();
    stack.Push((element!, string.Join('/', path)));
    while (stack.Count > 0) {
      (JToken current, string at) = stack.Pop();
      yield return at;
      foreach (JToken child in current["children"] as JArray ?? [])
        stack.Push((child, at + "/" + (string?)child["name"]));
    }
  }

  private static string? Verdict(
    string? shape,
    string path,
    string domain,
    Dictionary<string, JArray?> cache,
    string dir
  ) {
    if (shape == null)
      return "has no shape base to read";
    string rel;
    if (!shape.Contains(':', StringComparison.Ordinal))
      rel = shape;
    else if (shape.StartsWith(domain + ":", StringComparison.Ordinal))
      rel = shape[(domain.Length + 1)..];
    else
      return null;
    return Read(rel, cache, dir) is not { } elements
      ? $"{rel}.json does not exist"
      : Judge(path, elements);
  }

  private static JArray? Read(
    string rel,
    Dictionary<string, JArray?> cache,
    string dir
  ) {
    if (cache.TryGetValue(rel, out JArray? hit))
      return hit;
    string file = Path.Combine(
      dir,
      rel.Replace('/', Path.DirectorySeparatorChar) + ".json"
    );
    return cache[rel] = File.Exists(file)
      ? JObject.Parse(File.ReadAllText(file))["elements"] as JArray ?? []
      : null;
  }

  private static string? Judge(string path, JArray roots) {
    string[] segments = path.Split('/');
    JArray level = roots;
    for (int i = 0; i < segments.Length; i++) {
      string segment = segments[i];
      bool last = i == segments.Length - 1;
      if (segment == "*")
        return last ? null : "* before the last segment";
      if (segment.EndsWith('*')) {
        string prefix = segment[..^1];
        return last
          && level.Any(e =>
            ((string?)e["name"])?.StartsWith(prefix, StringComparison.Ordinal)
            == true
          )
            ? null
          : last ? $"no element starts with {prefix}"
          : "* inside a segment before the last";
      }
      JToken? element = level.FirstOrDefault(e =>
        (string?)e["name"] == segment
      );
      if (element == null)
        return $"no element {segment}"
          + (i == 0 ? "" : $" under {segments[i - 1]}");
      if (last)
        return element["children"] is JArray { Count: > 0 }
          ? $"{segment} has children and an exact name drops them; write {path}/*"
          : null;
      level = element["children"] as JArray ?? [];
    }
    return "is empty";
  }
}
