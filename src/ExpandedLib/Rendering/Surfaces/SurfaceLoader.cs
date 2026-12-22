using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Rendering;

/// <summary>Reads a surface file and checks it. The file shape is <c>build/schemas/surfaces.1.json</c>.</summary>
public static class SurfaceLoader {
  internal static readonly string[] RootKeys = ["schema", "regions", "forms"];
  internal static readonly string[] RegionKeys =
  [
    "name",
    "elements",
    "boxes",
    "fill",
    "material",
    "temperature",
    "axis",
    "taper",
  ];
  internal static readonly string[] FillKeys =
  [
    "value",
    "from",
    "rise",
    "travel",
    "levels",
    "lift",
    "steps",
  ];
  internal static readonly string[] AxisKeys = ["x", "z", "pivot", "tilt"];
  internal static readonly string[] TaperKeys = ["radius", "perVoxel"];

  /// <summary>The surface file of a shape: <c>domain:group/name</c> is
  /// <c>domain:surfaces/group/name.json</c>. A leading <c>shapes/</c> and a trailing <c>.json</c> of
  /// <paramref name="shape"/> are dropped.</summary>
  public static AssetLocation Locate(AssetLocation shape) {
    string path = shape.Path;
    if (path.StartsWith("shapes/"))
      path = path["shapes/".Length..];
    if (path.EndsWith(".json"))
      path = path[..^".json".Length];
    return new AssetLocation(shape.Domain, $"surfaces/{path}.json");
  }

  private const string Index = "{n}";

  /// <summary>The elements a path with the index <c>{n}</c> names, by the number the index stands for.</summary>
  /// <param name="path">An element path holding <c>{n}</c> once; a trailing <c>/*</c> is kept.</param>
  /// <param name="elements">The element paths of the shape, <c>Parent/Child</c>.</param>
  /// <returns>Empty when nothing matches, or when the path does not hold the index exactly once.</returns>
  public static IReadOnlyDictionary<int, string> Expand(
    string path,
    IReadOnlyCollection<string> elements
  ) {
    var found = new SortedDictionary<int, string>();
    string tail = path.EndsWith("/*") ? "/*" : "";
    string[] parts = path[..^tail.Length].Split(Index);
    if (parts.Length != 2)
      return found;
    var pattern = new Regex(
      $"^{Regex.Escape(parts[0])}([0-9]{{1,9}}){Regex.Escape(parts[1])}$"
    );
    foreach (string element in elements)
      if (pattern.Match(element) is { Success: true } match)
        found[int.Parse(match.Groups[1].Value)] = element + tail;
    return found;
  }

  /// <summary>Parses the text of a surface file.</summary>
  /// <param name="text">The file's JSON; comments are allowed.</param>
  /// <param name="file">The name the errors give.</param>
  /// <param name="context">What the block's code supplies and the shape draws, or null to check the file's
  /// form alone.</param>
  /// <exception cref="SurfaceException">The text is not a surface file of schema 1, or a name of it or of
  /// <paramref name="context"/> has no counterpart in the other.</exception>
  public static SurfaceAsset Load(
    string text,
    string file,
    SurfaceContext? context = null
  ) {
    JObject root;
    try {
      root = JObject.Parse(text);
    } catch (JsonException e) {
      throw new SurfaceException(file, "", $"is not JSON: {e.Message}");
    }
    var reader = new Reader(file);
    SurfaceAsset asset = reader.Asset(root);
    if (context != null)
      reader.Check(asset, context);
    return asset;
  }

  private sealed class Reader(string file) {
    private SurfaceException Fail(JToken at, string problem) =>
      new(file, at.Path, problem);

    private SurfaceException Fail(string field, string problem) =>
      new(file, field, problem);

    public SurfaceAsset Asset(JObject root) {
      Known(root, RootKeys, "a surface file");
      if (
        root["schema"]?.Type != JTokenType.Integer
        || (int)root["schema"]! != 1
      )
        throw Fail("schema", "must be 1");
      var regions = new List<SurfaceRegion>();
      var names = new HashSet<string>();
      if (root["regions"] is { } rows) {
        if (rows is not JArray array)
          throw Fail(rows, "must be an array");
        foreach (JToken row in array) {
          SurfaceRegion region = Region(Object(row));
          if (!names.Add(region.Name))
            throw Fail(row, $"region '{region.Name}' appears twice");
          regions.Add(region);
        }
      }
      var forms = new Dictionary<string, SurfaceForm>();
      if (root["forms"] is { } table)
        foreach (JProperty form in Object(table).Properties())
          forms[form.Name] = Form(Object(form.Value));
      return new SurfaceAsset(file, regions, forms);
    }

    private SurfaceRegion Region(JObject obj) {
      Known(obj, RegionKeys, "a region");
      List<string> elements = Words(obj, "elements");
      var boxes = new List<Cuboidf>();
      if (obj["boxes"] is { } rows) {
        if (rows is not JArray array)
          throw Fail(rows, "must be an array");
        boxes.AddRange(array.Select(Box));
      }
      SurfaceFill? fill = obj["fill"] is { } node ? Fill(Object(node)) : null;
      int covers =
        (elements.Count > 0 ? 1 : 0)
        + (boxes.Count > 0 ? 1 : 0)
        + (fill?.Steps.Count > 0 ? 1 : 0);
      if (covers != 1)
        throw Fail(obj, "a region takes one of elements, boxes and fill.steps");
      SurfaceAxis? axis = null;
      if (obj["axis"] is { } a) {
        JObject at = Object(a);
        Known(at, AxisKeys, "an axis");
        axis = new SurfaceAxis(
          Number(at, "x"),
          Number(at, "z"),
          Number(at, "pivot"),
          Number(at, "tilt")
        );
      }
      SurfaceTaper? taper = null;
      if (obj["taper"] is { } t) {
        JObject at = Object(t);
        Known(at, TaperKeys, "a taper");
        taper = new SurfaceTaper(Number(at, "radius"), Number(at, "perVoxel"));
      }
      return new SurfaceRegion(
        Text(obj, "name"),
        elements,
        boxes,
        fill,
        obj["material"] == null ? null : Text(obj, "material"),
        obj["temperature"] == null ? null : Text(obj, "temperature"),
        axis,
        taper
      );
    }

    private SurfaceFill Fill(JObject obj) {
      Known(obj, FillKeys, "a fill");
      var levels = new List<float>();
      if (obj["levels"] is { } rows) {
        if (rows is not JArray array || array.Count < 2)
          throw Fail(rows, "must be an array of at least two heights");
        levels.AddRange(array.Select(Float));
      }
      List<string> steps = Words(obj, "steps");
      int kinds =
        (obj["rise"] != null ? 1 : 0)
        + (obj["travel"] != null ? 1 : 0)
        + (levels.Count > 0 ? 1 : 0)
        + (steps.Count > 0 ? 1 : 0);
      if (kinds != 1)
        throw Fail(obj, "a fill takes one of rise, travel, levels and steps");
      if (obj["from"] != null && obj["rise"] == null)
        throw Fail(obj, "from goes with rise");
      if (obj["lift"] != null && levels.Count == 0)
        throw Fail(obj, "lift goes with levels");
      return new SurfaceFill(
        Text(obj, "value"),
        obj["from"] == null ? 0f : Number(obj, "from"),
        obj["rise"] == null ? 0f : Number(obj, "rise"),
        obj["travel"] == null ? 0f : Number(obj, "travel"),
        levels,
        obj["lift"] == null ? 0f : Number(obj, "lift"),
        steps
      );
    }

    private SurfaceForm Form(JObject obj) {
      var numbers = new Dictionary<string, IReadOnlyList<double>>();
      var words = new Dictionary<string, IReadOnlyList<string>>();
      foreach (JProperty field in obj.Properties()) {
        JToken[] items = field.Value is JArray array
          ? [.. array]
          : [field.Value];
        if (items.Length == 0)
          throw Fail(field.Value, "is empty");
        if (items.All(i => i.Type is JTokenType.Integer or JTokenType.Float))
          numbers[field.Name] = [.. items.Select(i => (double)i)];
        else if (items.All(i => i.Type == JTokenType.String))
          words[field.Name] = [.. items.Select(i => (string)i!)];
        else
          throw Fail(field.Value, "must be numbers or strings, not both");
      }
      return new SurfaceForm(numbers, words);
    }

    private Cuboidf Box(JToken node) {
      if (node is not JArray { Count: 6 } array)
        throw Fail(node, "a box is [x1, y1, z1, x2, y2, z2]");
      float[] v = [.. array.Select(Float)];
      if (v[0] >= v[3] || v[1] >= v[4] || v[2] >= v[5])
        throw Fail(node, "a box runs from the lower corner to the higher");
      return new Cuboidf(v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    private float Float(JToken node) =>
      node.Type is JTokenType.Integer or JTokenType.Float
        ? (float)(double)node
        : throw Fail(node, "must be a number");

    private float Number(JObject obj, string key) =>
      Float(obj[key] ?? throw Fail(obj, $"{key} is missing"));

    private string Text(JObject obj, string key) =>
      obj[key] is { Type: JTokenType.String } value
      && ((string)value!).Length > 0
        ? (string)value!
        : throw Fail(obj, $"{key} must be a non-empty string");

    private List<string> Words(JObject obj, string key) {
      if (obj[key] is not { } node)
        return [];
      if (
        node is not JArray { Count: > 0 } array
        || array.Any(i => i.Type != JTokenType.String)
      )
        throw Fail(node, "must be an array of strings");
      return [.. array.Select(i => (string)i!)];
    }

    private JObject Object(JToken node) =>
      node as JObject ?? throw Fail(node, "must be an object");

    private void Known(JObject node, string[] keys, string what) {
      foreach (JProperty property in node.Properties())
        if (!keys.Contains(property.Name))
          throw Fail(property, $"'{property.Name}' is not a key of {what}");
    }

    public void Check(SurfaceAsset asset, SurfaceContext context) {
      var used = new HashSet<string>();
      for (int i = 0; i < asset.Regions.Count; i++) {
        SurfaceRegion region = asset.Regions[i];
        string at = $"regions[{i}]";
        if (!context.Regions.Contains(region.Name))
          throw Fail(
            $"{at}.name",
            $"the code asks for no region '{region.Name}'"
          );
        foreach (
          (string? value, string field) in new[]
          {
            (region.Fill?.Value, "fill.value"),
            (region.Material, "material"),
            (region.Temperature, "temperature"),
          }
        ) {
          if (value == null)
            continue;
          if (!context.Values.Contains(value))
            throw Fail(
              $"{at}.{field}",
              $"the code supplies no value '{value}'"
            );
          used.Add(value);
        }
        if (context.Elements == null)
          continue;
        foreach (string path in region.Elements)
          Element(context.Elements, path, $"{at}.elements");
        foreach (string path in region.Fill?.Steps ?? [])
          Element(context.Elements, path, $"{at}.fill.steps");
      }
      foreach (string name in context.Regions)
        if (asset.Regions.All(r => r.Name != name))
          throw Fail("regions", $"the region '{name}' is missing");
      foreach (string value in context.Values)
        if (!used.Contains(value))
          throw Fail("regions", $"no region uses the value '{value}'");
      Forms(asset, context);
    }

    private void Element(
      IReadOnlyCollection<string> elements,
      string path,
      string field
    ) {
      string name = path.EndsWith("/*") ? path[..^2] : path;
      if (
        name.Contains(Index)
          ? Expand(name, elements).Count == 0
          : !elements.Contains(name)
      )
        throw Fail(field, $"the shape has no element '{name}'");
    }

    private void Forms(SurfaceAsset asset, SurfaceContext context) {
      var wanted = context.Forms ?? new Dictionary<string, SurfaceFormFields>();
      foreach (string name in asset.Forms.Keys)
        if (!wanted.ContainsKey(name))
          throw Fail($"forms.{name}", "the code reads no such form");
      foreach ((string name, SurfaceFormFields fields) in wanted) {
        if (!asset.Forms.TryGetValue(name, out SurfaceForm? form))
          throw Fail("forms", $"the form '{name}' is missing");
        Fields(name, "number", form.Numbers.Keys, fields.Numbers);
        Fields(name, "text", form.Words.Keys, fields.Words);
      }
    }

    private void Fields(
      string form,
      string kind,
      IEnumerable<string> held,
      IReadOnlyCollection<string> read
    ) {
      var names = held.ToHashSet();
      foreach (string name in names)
        if (!read.Contains(name))
          throw Fail(
            $"forms.{form}.{name}",
            $"the code reads no {kind} field of this name"
          );
      foreach (string name in read)
        if (!names.Contains(name))
          throw Fail($"forms.{form}", $"the {kind} field '{name}' is missing");
    }
  }
}
