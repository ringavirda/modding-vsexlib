using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Casting;

/// <summary>What a filling's shape says of its metal: the boxes under its top-level group <see cref="MetalGroup"/>, in voxels of the shape's north frame. The group is never drawn.</summary>
/// <param name="File">The asset the shape was read from; every message names it.</param>
/// <param name="Pieces">The boxes of each casting in pressing order, <c>Metal/Piece1</c> first; empty when the shape has no metal.</param>
/// <param name="Feeds">The cuts the metal runs through, in the order their first boxes stand in the shape.</param>
/// <param name="Textures">Each texture code a drawn face of the shape names, without the <c>#</c>, and the first top-level element that does.</param>
public sealed record FillingShape(
  string File,
  IReadOnlyList<Cuboidf[]> Pieces,
  IReadOnlyList<MoldFeed> Feeds,
  IReadOnlyDictionary<string, string> Textures
) {
  /// <summary>The name of the top-level group that holds the metal.</summary>
  public const string MetalGroup = "Metal";

  private const string Known =
    "Piece<n>, Tap, Tap2, Runner<k>, Gate<k>Into<n>, Sprue and Riser<k>, each with a trailing _b, _c for another box";

  private static readonly Regex PartName = new(
    @"^(?<part>(?<kind>Piece|Runner|Riser)(?<n>[1-9][0-9]{0,8})|(?<kind>Gate)[1-9][0-9]{0,8}Into(?<n>[1-9][0-9]{0,8})|(?<kind>Tap)2?|(?<kind>Sprue))(_[a-z]+)?$"
  );

  /// <summary>The cuts a canal or a ladle pours into, that of the first face first.</summary>
  public IEnumerable<MoldFeed> Taps =>
    Feeds.Where(f => f.Kind == MoldFeedKind.Tap);

  /// <summary>Reads the text of a filling's shape.</summary>
  /// <param name="text">The shape's JSON.</param>
  /// <param name="file">The name the error gives.</param>
  /// <param name="filling">The metal read; null when the call returns false. A shape without the group reads as one with no pieces.</param>
  /// <param name="error">The file, the element and what is wrong with it; null when the call returns true.</param>
  public static bool TryRead(
    string text,
    string file,
    out FillingShape? filling,
    out string? error
  ) {
    filling = null;
    error = null;
    try {
      var textures = new Dictionary<string, string>();
      List<JObject> metal = Scan(text, textures);
      if (metal.Count > 1)
        throw new FormatException(
          $"element '{MetalGroup}' appears {metal.Count} times"
        );
      filling =
        metal.Count == 0
          ? new FillingShape(file, [], [], textures)
          : Read(metal[0], file, textures);
      return true;
    } catch (JsonException e) {
      error = $"{file}: is not a shape: {e.Message}";
    } catch (FormatException e) {
      error = $"{file}: {e.Message}";
    }
    return false;
  }

  // Reads the elements token by token and keeps only the metal group: a filling runs to thousands of faces.
  private static List<JObject> Scan(
    string text,
    Dictionary<string, string> textures
  ) {
    var metal = new List<JObject>();
    using var reader = new JsonTextReader(new StringReader(text));
    if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
      throw new FormatException("is not a shape: no object at its root");
    while (reader.Read() && reader.TokenType == JsonToken.PropertyName) {
      bool elements = (string)reader.Value! == "elements";
      reader.Read();
      if (!elements || reader.TokenType != JsonToken.StartArray) {
        reader.Skip();
        continue;
      }
      while (reader.Read() && reader.TokenType == JsonToken.StartObject)
        Element(reader, metal, textures);
    }
    return metal;
  }

  private static void Element(
    JsonTextReader reader,
    List<JObject> metal,
    Dictionary<string, string> textures
  ) {
    int depth = reader.Depth;
    var whole = new JObject();
    while (reader.Read() && reader.TokenType == JsonToken.PropertyName) {
      string key = (string)reader.Value!;
      reader.Read();
      whole[key] = JToken.ReadFrom(reader);
      if (whole.Count > 1 || key != "name" || (string?)whole[key] == MetalGroup)
        continue;
      Faces(reader, depth, (string?)whole[key] ?? "", textures);
      return;
    }
    if ((string?)whole["name"] == MetalGroup)
      metal.Add(whole);
    else {
      using JsonReader read = whole.CreateReader();
      read.Read();
      Faces(read, read.Depth, (string?)whole["name"] ?? "", textures);
    }
  }

  // Notes the texture of every drawn face up to the end of the element that opened at the depth.
  private static void Faces(
    JsonReader reader,
    int depth,
    string element,
    Dictionary<string, string> textures
  ) {
    string? texture = null;
    bool drawn = true;
    while (reader.Read() && reader.Depth > depth)
      if (reader.TokenType == JsonToken.PropertyName) {
        string key = (string)reader.Value!;
        if (key == "texture")
          texture = reader.ReadAsString();
        else if (key == "enabled")
          drawn = reader.ReadAsBoolean() ?? true;
      } else if (reader.TokenType == JsonToken.EndObject) {
        if (texture != null && drawn)
          textures.TryAdd(texture.TrimStart('#'), element);
        texture = null;
        drawn = true;
      }
  }

  private static FillingShape Read(
    JObject group,
    string file,
    IReadOnlyDictionary<string, string> textures
  ) {
    Unturned(group, MetalGroup);
    double[] origin = Corner(group, "from", MetalGroup);
    var parts = new List<(Match Name, List<Cuboidf> Boxes)>();
    var names = new HashSet<string>();
    foreach (JToken child in group["children"] as JArray ?? []) {
      string name = (string?)child["name"] ?? "";
      string path = $"{MetalGroup}/{name}";
      Match match = PartName.Match(name);
      if (!match.Success)
        throw new FormatException($"element '{path}' is not one of {Known}");
      if (!names.Add(name))
        throw new FormatException($"element '{path}' appears twice");
      if (child["children"] is JArray { Count: > 0 })
        throw new FormatException(
          $"element '{path}' has children: another box of the part is an element of its own, '{name}_b'"
        );
      Unturned(child, path);
      Cuboidf box = Box(child, origin, path);
      int at = parts.FindIndex(p => Part(p.Name) == Part(match));
      if (at < 0)
        parts.Add((match, [box]));
      else
        parts[at].Boxes.Add(box);
    }

    int second = parts.FindIndex(p => Part(p.Name) == "Tap2");
    int first = parts.FindIndex(p => Part(p.Name) == "Tap");
    if (second >= 0 && first < 0)
      throw new FormatException(
        $"element '{MetalGroup}/Tap2' stands without '{MetalGroup}/Tap'"
      );
    if (second >= 0 && second < first)
      (parts[first], parts[second]) = (parts[second], parts[first]);

    Cuboidf[][] pieces = InOrder(parts);
    var feeds = new List<MoldFeed>();
    foreach ((Match name, List<Cuboidf> boxes) in parts) {
      if (name.Groups["kind"].Value == "Piece")
        continue;
      var kind = Enum.Parse<MoldFeedKind>(name.Groups["kind"].Value);
      int into =
        kind == MoldFeedKind.Gate ? int.Parse(name.Groups["n"].Value) : 0;
      if (into > pieces.Length)
        throw new FormatException(
          $"element '{MetalGroup}/{name.Value}' enters piece {into} of {pieces.Length}"
        );
      feeds.Add(new MoldFeed(kind, [.. boxes], into));
    }
    return new FillingShape(file, pieces, feeds, textures);
  }

  private static string Part(Match name) => name.Groups["part"].Value;

  private static Cuboidf[][] InOrder(
    List<(Match Name, List<Cuboidf> Boxes)> parts
  ) {
    var byNumber = parts
      .Where(p => p.Name.Groups["kind"].Value == "Piece")
      .ToDictionary(
        p => int.Parse(p.Name.Groups["n"].Value),
        p => p.Boxes.ToArray()
      );
    int count = byNumber.Count == 0 ? 1 : byNumber.Keys.Max();
    for (int n = 1; n <= count; n++)
      if (!byNumber.ContainsKey(n))
        throw new FormatException(
          $"element '{MetalGroup}/Piece{n}' is missing"
            + (byNumber.Count == 0 ? "" : $" under '{MetalGroup}/Piece{count}'")
        );
    float floor = byNumber[1].Min(b => b.Y1);
    float top = byNumber[1].Max(b => b.Y2);
    foreach ((int n, Cuboidf[] boxes) in byNumber.OrderBy(p => p.Key))
      if (boxes.Min(b => b.Y1) != floor || boxes.Max(b => b.Y2) != top)
        throw new FormatException(
          FormattableString.Invariant(
            $"element '{MetalGroup}/Piece{n}' stands from {boxes.Min(b => b.Y1)} to {boxes.Max(b => b.Y2)} and 'Piece1' from {floor} to {top}: all pieces have one floor and one top"
          )
        );
    return [.. byNumber.OrderBy(p => p.Key).Select(p => p.Value)];
  }

  private static void Unturned(JToken element, string path) {
    foreach (string turn in new[] { "rotationX", "rotationY", "rotationZ" })
      if (element[turn] is { } angle && (double)angle != 0)
        throw new FormatException(
          $"element '{path}' is turned by {turn}: a box of metal stands unturned"
        );
  }

  private static double[] Corner(JToken element, string key, string path) =>
    element[key] is JArray { Count: 3 } corner
    && corner.All(v => v.Type is JTokenType.Integer or JTokenType.Float)
      ? [.. corner.Select(v => (double)v)]
      : throw new FormatException(
        $"element '{path}' has no '{key}' of three numbers"
      );

  // A child's corners are counted from its parent's lower corner.
  private static Cuboidf Box(JToken element, double[] origin, string path) {
    double[] from = Corner(element, "from", path);
    double[] to = Corner(element, "to", path);
    if (from.Zip(to).Any(v => v.First >= v.Second))
      throw new FormatException(
        $"element '{path}' has no volume: 'from' lies below 'to' on each axis"
      );
    return new Cuboidf(
      (float)(origin[0] + from[0]),
      (float)(origin[1] + from[1]),
      (float)(origin[2] + from[2]),
      (float)(origin[0] + to[0]),
      (float)(origin[1] + to[1]),
      (float)(origin[2] + to[2])
    );
  }
}
