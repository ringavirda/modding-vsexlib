using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Blocks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>
/// Reads a layout file and checks it against its block. The file shape is <c>build/schemas/layout.1.json</c>;
/// every box of the file is in sixteenths of its cell.
/// </summary>
public static class LayoutLoader {
  private static readonly ConditionalWeakTable<Block, LayoutAsset> Loaded =
    new();

  internal static readonly string[] RootKeys =
  [
    "schema",
    "controls",
    "stages",
    "moving",
    "cells",
  ];
  internal static readonly string[] CellKeys =
  [
    "at",
    "pinned",
    "emptied",
    "collision",
    "selection",
    "particle",
    "controls",
    "doors",
    "reach",
  ];
  internal static readonly string[] ReachKeys =
  [
    "at",
    "pinned",
    "emptied",
    "collision",
    "selection",
    "particle",
    "controls",
  ];

  /// <summary>The layout the block's <c>attributes.layout</c> names, read once per block and checked against
  /// <paramref name="context"/>.</summary>
  /// <param name="block">The block whose attributes are read.</param>
  /// <param name="api">The api that serves the asset.</param>
  /// <param name="context">What the layout is checked against.</param>
  /// <returns>Null when the block has no <c>layout</c> attribute.</returns>
  /// <exception cref="LayoutException">The attribute is not <c>domain:path</c>, the file is missing, or it fails
  /// <see cref="Parse"/>. Nothing is cached then.</exception>
  public static LayoutAsset? Of(
    Block block,
    ICoreAPI api,
    LayoutContext context
  ) {
    if (Loaded.TryGetValue(block, out LayoutAsset? done))
      return done;
    string? reference = block.Attributes?["layout"].AsString();
    if (reference == null)
      return null;
    AssetLocation location = Locate(reference);
    IAsset asset =
      api.Assets.TryGet(location)
      ?? throw new LayoutException(
        location.ToString(),
        "",
        $"no such file (named by attributes.layout '{reference}' of {block.Code})"
      );
    LayoutAsset layout = Parse(asset.ToText(), location.ToString(), context);
    Loaded.AddOrUpdate(block, layout);
    return layout;
  }

  /// <summary>The asset location of a layout reference: <c>domain:group/name</c> is
  /// <c>domain:layouts/group/name.json</c>.</summary>
  /// <exception cref="LayoutException">The reference has no domain, an empty path, or a path with an empty
  /// or <c>..</c> segment.</exception>
  public static AssetLocation Locate(string reference) {
    int colon = reference.IndexOf(':');
    string path = colon < 0 ? "" : reference[(colon + 1)..];
    if (
      colon <= 0
      || path.Length == 0
      || path.Split('/').Any(s => s.Length == 0 || s == "..")
    )
      throw new LayoutException(
        reference,
        "attributes.layout",
        "is not '<domain>:<path>'"
      );
    return new AssetLocation(reference[..colon], $"layouts/{path}.json");
  }

  /// <summary>Parses a layout file and checks it against <paramref name="context"/>: the shape of every
  /// field, cells inside the footprint, reaches into free cells, control ids declared, stage names equal to
  /// the definition's, elements in the shape.</summary>
  /// <param name="json">The file text; comments are allowed.</param>
  /// <param name="file">The name the failures carry.</param>
  /// <param name="context">What the layout is checked against.</param>
  /// <exception cref="LayoutException">The first check that fails, with its file and field.</exception>
  public static LayoutAsset Parse(
    string json,
    string file,
    LayoutContext context
  ) {
    JObject root;
    try {
      root = JObject.Parse(
        json,
        new JsonLoadSettings {
          CommentHandling = CommentHandling.Ignore,
          DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
        }
      );
    } catch (JsonException ex) {
      throw new LayoutException(file, "", ex.Message);
    }
    var check = new Check(file, context);
    return check.Root(root);
  }

  private sealed class Check(string file, LayoutContext context) {
    private readonly HashSet<string> controlIds = [];

    private LayoutException Fail(JToken at, string problem) =>
      new(file, at.Path, problem);

    private LayoutException Fail(JToken at, string key, string problem) =>
      new(file, at.Path.Length == 0 ? key : $"{at.Path}.{key}", problem);

    public LayoutAsset Root(JObject root) {
      Known(root, RootKeys, "root");
      if (
        root["schema"] is not JValue { Type: JTokenType.Integer } schema
        || (long)schema != 1
      )
        throw Fail(root, "schema", "must be 1");
      if (root["moving"] is { } moving && !(moving is JObject { Count: 0 }))
        throw Fail(root, "moving", "is reserved and must be an empty object");

      var controls = Controls(root["controls"]);
      foreach (LayoutControl control in controls)
        controlIds.Add(control.Id);
      var stages = Stages(root["stages"]);

      if (root["cells"] is not JArray cellRows)
        throw Fail(root, "cells", "must be an array");
      var cells = new Dictionary<(int X, int Y, int Z), LayoutAssetCell>();
      foreach (JToken row in cellRows) {
        var at = Cell(row, out LayoutAssetCell cell);
        if (!cells.TryAdd(at, cell))
          throw Fail(row, "at", $"cell {at} is listed twice");
      }
      return new LayoutAsset(
        file,
        [.. context.StageNames],
        cells,
        controls,
        stages
      );
    }

    private void Known(JObject node, string[] keys, string what) {
      foreach (JProperty property in node.Properties())
        if (!keys.Contains(property.Name))
          throw Fail(property, $"'{property.Name}' is not a key of {what}");
    }

    private (int X, int Y, int Z) Cell(JToken row, out LayoutAssetCell cell) {
      if (row is not JObject obj)
        throw Fail(row, "must be an object");
      Known(obj, CellKeys, "a cell");
      (int X, int Y, int Z) at = Triple(obj, "at");
      if (!context.Footprint.Contains(at))
        throw Fail(obj, "at", $"cell {at} is not in the footprint");
      cell = Body(obj, at);
      return at;
    }

    private LayoutAssetCell Body(JObject obj, (int X, int Y, int Z) at) {
      bool pinned = Flag(obj, "pinned");
      bool emptied = Flag(obj, "emptied");
      var collision = BoxList(obj, "collision");
      var selection = BoxList(obj, "selection");
      var particle = BoxList(obj, "particle");
      if (emptied && (collision?.Count > 0 || selection?.Count > 0))
        throw Fail(obj, "emptied", "cell has collision or selection boxes");

      var controls = new List<LayoutCellControl>();
      foreach (JToken node in Rows(obj, "controls")) {
        JObject c = Object(node);
        Known(c, ["id", "box"], "a cell control");
        string id = Text(c, "id");
        if (!controlIds.Contains(id))
          throw Fail(c, "id", $"control '{id}' is not declared in controls");
        controls.Add(
          new LayoutCellControl(
            id,
            Box(c["box"] ?? throw Fail(c, "box", "is missing"))
          )
        );
      }

      var doors = new List<LayoutDoor>();
      foreach (JToken node in Rows(obj, "doors")) {
        JObject d = Object(node);
        Known(
          d,
          [
            "control",
            "shut",
            "open",
            "opening",
            "openCollides",
            "within",
            "pinned",
          ],
          "a door"
        );
        string control = Text(d, "control");
        if (!controlIds.Contains(control))
          throw Fail(
            d,
            "control",
            $"control '{control}' is not declared in controls"
          );
        string? within = d["within"] == null ? null : Text(d, "within");
        if (within != null && !controlIds.Contains(within))
          throw Fail(
            d,
            "within",
            $"control '{within}' is not declared in controls"
          );
        doors.Add(
          new LayoutDoor(
            control,
            Plain(d, "shut"),
            Plain(d, "open"),
            Plain(d, "opening"),
            Flag(d, "openCollides"),
            within,
            Flag(d, "pinned")
          )
        );
      }

      var reaches = new List<LayoutReach>();
      foreach (JToken node in Rows(obj, "reach")) {
        JObject r = Object(node);
        Known(r, ReachKeys, "a reach");
        var offset = Triple(r, "at");
        if (offset == (0, 0, 0))
          throw Fail(r, "at", "reaches the cell itself");
        if (
          context.Footprint.Contains(
            (at.X + offset.X, at.Y + offset.Y, at.Z + offset.Z)
          )
        )
          throw Fail(
            r,
            "at",
            $"reaches {offset} from {at}, a cell of the footprint"
          );
        reaches.Add(
          new LayoutReach(new Vec3i(offset.X, offset.Y, offset.Z), Body(r, at))
        );
      }

      return new LayoutAssetCell(
        pinned,
        emptied,
        collision,
        selection,
        particle,
        controls,
        doors,
        reaches
      );
    }

    private IReadOnlyList<LayoutBox>? BoxList(JObject owner, string key) {
      if (owner[key] == null)
        return null;
      if (owner[key] is not JArray rows)
        throw Fail(owner, key, "must be an array");
      return [.. rows.Select(Box)];
    }

    private LayoutBox Box(JToken node) {
      JObject obj = Object(node);
      Known(obj, ["box", "stage", "until", "pinned"], "a box");
      Cuboidf box = Sixteenths(
        obj["box"] ?? throw Fail(obj, "box", "is missing")
      );
      string? stage = obj["stage"] == null ? null : StageName(obj, "stage");
      string? until = obj["until"] == null ? null : StageName(obj, "until");
      if (stage != null && until != null && IndexOf(until) <= IndexOf(stage))
        throw Fail(obj, "until", $"stage '{until}' is not after '{stage}'");
      return new LayoutBox(box, stage, until, Flag(obj, "pinned"));
    }

    private string StageName(JObject obj, string key) {
      string name = Text(obj, key);
      if (IndexOf(name) < 0)
        throw Fail(
          obj,
          key,
          $"stage '{name}' is not a stage of the definition"
        );
      return name;
    }

    private int IndexOf(string stage) {
      for (int i = 0; i < context.StageNames.Count; i++)
        if (context.StageNames[i] == stage)
          return i;
      return -1;
    }

    private Cuboidf[] Plain(JObject owner, string key) {
      if (owner[key] == null)
        return [];
      if (owner[key] is not JArray rows)
        throw Fail(owner, key, "must be an array");
      return [.. rows.Select(Sixteenths)];
    }

    private Cuboidf Sixteenths(JToken node) {
      if (
        node is not JArray { Count: 6 } six
        || six.Any(v =>
          v is not JValue { Type: JTokenType.Integer or JTokenType.Float }
        )
      )
        throw Fail(node, "must be six numbers");
      float[] v = [.. six.Select(n => (float)n / 16f)];
      if (v[0] >= v[3] || v[1] >= v[4] || v[2] >= v[5])
        throw Fail(node, "has a corner that is not below its opposite");
      return new Cuboidf(v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    private (int X, int Y, int Z) Triple(JObject owner, string key) {
      if (
        owner[key] is not JArray { Count: 3 } three
        || three.Any(v => v is not JValue { Type: JTokenType.Integer })
      )
        throw Fail(owner, key, "must be three integers");
      return ((int)three[0], (int)three[1], (int)three[2]);
    }

    private IEnumerable<JToken> Rows(JObject owner, string key) =>
      owner[key] == null ? []
      : owner[key] is JArray rows ? rows
      : throw Fail(owner, key, "must be an array");

    private JObject Object(JToken node) =>
      node as JObject ?? throw Fail(node, "must be an object");

    private string Text(JObject owner, string key) =>
      owner[key] is JValue { Type: JTokenType.String } v
      && (string?)v is { Length: > 0 } s
        ? s
        : throw Fail(owner, key, "must be a non-empty string");

    private bool Flag(JObject owner, string key) =>
      owner[key] == null ? false
      : owner[key] is JValue { Type: JTokenType.Boolean } v ? (bool)v
      : throw Fail(owner, key, "must be true or false");

    private IReadOnlyList<LayoutControl> Controls(JToken? node) {
      var list = new List<LayoutControl>();
      var seen = new HashSet<string>();
      if (node == null)
        return list;
      if (node is not JArray rows)
        throw Fail(node, "must be an array");
      foreach (JToken row in rows) {
        JObject c = Object(row);
        Known(c, ["id", "track"], "a control");
        string id = Text(c, "id");
        if (!seen.Add(id))
          throw Fail(c, "id", $"control '{id}' is declared twice");
        list.Add(
          new LayoutControl(id, c["track"] == null ? null : Track(c, "track"))
        );
      }
      return list;
    }

    private ControlTrack Track(JObject owner, string key) {
      JObject track =
        owner[key] as JObject ?? throw Fail(owner, key, "must be an object");
      Known(track, ["rest", "clips"], "a track");
      Cuboidf rest = Sixteenths(
        track["rest"] ?? throw Fail(track, "rest", "is missing")
      );
      var clips = new Dictionary<string, ControlTrackKey[]>();
      if (track["clips"] is { } clipNode) {
        if (clipNode is not JObject clipRows)
          throw Fail(clipNode, "must be an object");
        foreach (JProperty clip in clipRows.Properties()) {
          if (clip.Value is not JArray keys)
            throw Fail(clip.Value, "must be an array");
          float last = -1f;
          var list = new List<ControlTrackKey>();
          foreach (JToken k in keys) {
            JObject key2 = Object(k);
            Known(key2, ["frame", "box"], "a track key");
            if (
              key2["frame"]
              is not JValue { Type: JTokenType.Integer or JTokenType.Float } f
            )
              throw Fail(key2, "frame", "must be a number");
            float frame = (float)f;
            if (frame < 0f || frame <= last)
              throw Fail(
                key2,
                "frame",
                "must be 0 or more and above the key before it"
              );
            last = frame;
            list.Add(
              new ControlTrackKey(
                frame,
                Sixteenths(key2["box"] ?? throw Fail(key2, "box", "is missing"))
              )
            );
          }
          clips[clip.Name] = [.. list];
        }
      }
      return new ControlTrack(rest, clips);
    }

    private IReadOnlyList<LayoutStage> Stages(JToken? node) {
      var list = new List<LayoutStage>();
      if (node != null) {
        if (node is not JArray rows)
          throw Fail(node, "must be an array");
        foreach (JToken row in rows) {
          JObject s = Object(row);
          Known(s, ["name", "elements"], "a stage");
          string name = Text(s, "name");
          if (list.Any(x => x.Name == name))
            throw Fail(s, "name", $"stage '{name}' is listed twice");
          if (IndexOf(name) < 0)
            throw Fail(
              s,
              "name",
              $"stage '{name}' is not a stage of the definition"
            );
          var elements = new List<string>();
          if (s["elements"] is not JArray names)
            throw Fail(s, "elements", "must be an array");
          foreach (JToken e in names) {
            if (
              e is not JValue { Type: JTokenType.String } v
              || (string?)v is not { Length: > 0 } element
            )
              throw Fail(e, "must be a non-empty string");
            if (!context.Elements.Contains(element))
              throw Fail(e, $"element '{element}' is not in the shape");
            elements.Add(element);
          }
          list.Add(new LayoutStage(name, elements));
        }
      }
      foreach (string name in context.StageNames)
        if (!list.Any(s => s.Name == name))
          throw new LayoutException(
            file,
            "stages",
            $"stage '{name}' of the definition has no entry"
          );
      return list;
    }
  }
}
