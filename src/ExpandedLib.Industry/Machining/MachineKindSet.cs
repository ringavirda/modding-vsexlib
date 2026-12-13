using System;
using System.Collections.Generic;
using System.Numerics;
using ExpandedLib.Catalogues;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Machining;

/// <summary>The machine kinds one catalogue file or one C# contribution declares.</summary>
/// <param name="Schema">Schema version of the declaration.</param>
/// <param name="Kinds">The declared kinds, in order.</param>
public sealed record MachineKindSet(
  int Schema,
  IReadOnlyList<MachineKind> Kinds
) {
  /// <summary>Messages for fields the parse read leniently; <see cref="MachineKindRegistry.Contribute"/> returns them.</summary>
  internal IReadOnlyList<string> Notes { get; init; } = [];

  /// <summary>The schema this parser writes and reads up to.</summary>
  public const int CurrentSchema = SpecSchema.First;

  /// <summary>Parses one <c>config/machinekinds</c> file. Returns false with a human-readable
  /// <paramref name="error"/> naming the malformed field; <paramref name="set"/> is then null.</summary>
  internal static bool TryParse(
    JsonObject? node,
    out MachineKindSet? set,
    out string? error
  ) {
    set = null;
    if (node is not { Exists: true }) {
      error = "missing machine kind declaration";
      return false;
    }
    if (!SpecSchema.TryRead(node, CurrentSchema, out int schema, out error))
      return false;

    var kinds = new List<MachineKind>();
    var notes = new List<string>();
    foreach (JsonObject kindNode in node["kinds"].AsArray() ?? []) {
      string code = kindNode["code"].AsString("");
      if (string.IsNullOrWhiteSpace(code) || !code.Contains(':')) {
        error = $"machine kind code '{code}' must be domain-qualified";
        return false;
      }
      float ratedSpeed = kindNode["ratedSpeed"].AsFloat(0f);
      if (ratedSpeed <= 0f) {
        error = $"machine kind '{code}' needs a 'ratedSpeed' above 0";
        return false;
      }
      float standing = kindNode["standing"].AsFloat(0f);
      if (standing < 0f) {
        error = $"machine kind '{code}' declares a negative 'standing'";
        return false;
      }

      var anchors = new List<MachineAnchor>();
      foreach (
        (string name, JsonObject anchorNode) in Members(kindNode["anchors"])
      ) {
        if (
          !TryVector(anchorNode["origin"], 0f, out Vector3 origin)
          || !TryVector(anchorNode["rotation"], 0f, out Vector3 rotation)
        ) {
          error =
            $"machine kind '{code}': anchor '{name}' needs 'origin' and 'rotation' as [x, y, z]";
          return false;
        }
        float scale = anchorNode["scale"].AsFloat(1f);
        if (scale <= 0f) {
          error =
            $"machine kind '{code}': anchor '{name}' has a 'scale' of {scale}";
          return false;
        }
        string parent = anchorNode["parent"].AsString("");
        anchors.Add(
          new MachineAnchor(name, origin, rotation, scale) {
            Parent = string.IsNullOrWhiteSpace(parent) ? null : parent,
          }
        );
      }

      var steps = new List<MachineKindStep>();
      foreach ((string step, JsonObject stepNode) in Members(kindNode["steps"])) {
        string motionName = stepNode["motion"].AsString("");
        CutMotion motion = CutMotion.Rotary;
        if (
          string.Equals(
            motionName,
            "rotary",
            StringComparison.OrdinalIgnoreCase
          )
        )
          motion = CutMotion.Rotary;
        else if (
          string.Equals(
            motionName,
            "reciprocating",
            StringComparison.OrdinalIgnoreCase
          )
        )
          motion = CutMotion.Reciprocating;
        else {
          error =
            $"machine kind '{code}': step '{step}' has 'motion' '{motionName}', which is not rotary or reciprocating";
          return false;
        }
        float power = stepNode["power"].AsFloat(0f);
        if (power <= 0f) {
          error =
            $"machine kind '{code}': step '{step}' needs a 'power' above 0";
          return false;
        }
        string tooling = stepNode["tooling"].AsString("");
        if (string.IsNullOrWhiteSpace(tooling)) {
          error = $"machine kind '{code}': step '{step}' names no 'tooling'";
          return false;
        }
        string? anchor = string.IsNullOrWhiteSpace(
          stepNode["anchor"].AsString("")
        )
          ? null
          : stepNode["anchor"].AsString();
        if (anchor != null && !anchors.Exists(a => a.Name == anchor)) {
          error =
            $"machine kind '{code}': step '{step}' names anchor '{anchor}', which the kind does not declare";
          return false;
        }
        MachineEnvelope? envelope = null;
        if (stepNode["envelope"].Exists) {
          float across = stepNode["envelope"]["across"].AsFloat(0f);
          float length = stepNode["envelope"]["length"].AsFloat(0f);
          if (across <= 0f || length <= 0f) {
            error =
              $"machine kind '{code}': step '{step}' needs an 'envelope' with 'across' and 'length' above 0";
            return false;
          }
          envelope = new MachineEnvelope(across, length);
        }
        steps.Add(
          new MachineKindStep(step, motion, power, tooling, anchor, envelope)
        );
      }

      var mounts = new List<MachineMount>();
      foreach (
        (string item, JsonObject mountNode) in Members(kindNode["mounts"])
      ) {
        string mountAnchor;
        string? carrier = null;
        Cuboidf? box = null;
        Vector3 turn = Vector3.Zero;
        if (mountNode.Token is JObject) {
          if (!TryVector(mountNode["rotation"], 0f, out turn)) {
            error =
              $"machine kind '{code}': mount of '{item}' needs 'rotation' as [x, y, z]";
            return false;
          }
          mountAnchor = mountNode["anchor"].AsString("");
          string named = mountNode["carrier"].AsString("");
          carrier = string.IsNullOrWhiteSpace(named) ? null : named;
          if (mountNode["box"].Exists) {
            JsonObject[]? edges = mountNode["box"].AsArray();
            if (edges is { Length: 6 })
              box = new Cuboidf(
                edges[0].AsFloat(),
                edges[1].AsFloat(),
                edges[2].AsFloat(),
                edges[3].AsFloat(),
                edges[4].AsFloat(),
                edges[5].AsFloat()
              );
            else
              notes.Add(
                $"machine kind '{code}': mount of '{item}' has a 'box' that is not [x1, y1, z1, x2, y2, z2]; the piece's shape is used"
              );
          }
        } else
          mountAnchor = mountNode.AsString("");
        if (!anchors.Exists(a => a.Name == mountAnchor))
          notes.Add(
            $"machine kind '{code}': mount of '{item}' names anchor '{mountAnchor}', which the kind does not declare; it is dropped"
          );
        else
          mounts.Add(
            new MachineMount(item, mountAnchor, carrier) {
              Box = box,
              Rotation = turn,
            }
          );
      }

      string feedName = kindNode["feed"].AsString("held");
      MachineFeed feed = MachineFeed.Held;
      if (string.Equals(feedName, "self", StringComparison.OrdinalIgnoreCase))
        feed = MachineFeed.Self;
      else if (
        !string.Equals(feedName, "held", StringComparison.OrdinalIgnoreCase)
      )
        notes.Add(
          $"machine kind '{code}' has 'feed' '{feedName}', which is not held or self; it is read as held"
        );

      string pieceControl = kindNode["pieceControl"].AsString("");

      MachineSpindle? spindle = null;
      if (kindNode["spindle"].Exists) {
        JsonObject spindleNode = kindNode["spindle"];
        string axisName = spindleNode["axis"].AsString("");
        EnumAxis? axis = axisName.ToLowerInvariant() switch {
          "x" => EnumAxis.X,
          "y" => EnumAxis.Y,
          "z" => EnumAxis.Z,
          _ => null,
        };
        if (axis is null) {
          error =
            $"machine kind '{code}': 'spindle' has 'axis' '{axisName}', which is not x, y or z";
          return false;
        }
        if (
          !spindleNode["through"].Exists
          || !TryVector(spindleNode["through"], 0f, out Vector3 through)
        ) {
          error =
            $"machine kind '{code}': 'spindle' needs 'through' as [x, y, z]";
          return false;
        }
        float rate = spindleNode["degPerSecond"].AsFloat(0f);
        if (rate <= 0f) {
          error =
            $"machine kind '{code}': 'spindle' needs a 'degPerSecond' above 0";
          return false;
        }
        spindle = new MachineSpindle(axis.Value, through, rate);
      }

      kinds.Add(
        new MachineKind(
          code,
          ratedSpeed,
          standing,
          anchors,
          steps,
          feed,
          mounts,
          spindle
        ) {
          PieceControl = string.IsNullOrWhiteSpace(pieceControl)
            ? null
            : pieceControl,
        }
      );
    }

    error = null;
    set = new MachineKindSet(schema, kinds) { Notes = notes };
    return true;
  }

  private static IEnumerable<(string Name, JsonObject Node)> Members(
    JsonObject node
  ) {
    if (node.Token is not JObject obj)
      yield break;
    foreach (JProperty property in obj.Properties())
      yield return (property.Name, node[property.Name]);
  }

  private static bool TryVector(
    JsonObject node,
    float fallback,
    out Vector3 vector
  ) {
    vector = new Vector3(fallback);
    if (!node.Exists)
      return true;
    JsonObject[]? parts = node.AsArray();
    if (parts is not { Length: 3 })
      return false;
    vector = new Vector3(
      parts[0].AsFloat(fallback),
      parts[1].AsFloat(fallback),
      parts[2].AsFloat(fallback)
    );
    return true;
  }
}
