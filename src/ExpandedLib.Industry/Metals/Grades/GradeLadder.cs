using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Industry.Metals;

/// <summary>One rung of a <see cref="GradeLadder"/>: its number, the lang key of its name and the factors it puts on a member's durability, mining speed and attack power.</summary>
/// <param name="Grade">The grade number, 1 for the lowest.</param>
/// <param name="Name">The lang key the item info names the grade by.</param>
/// <param name="Durability">Factor on the member's maximum durability; above 0.</param>
/// <param name="Speed">Factor on the member's mining speed; above 0.</param>
/// <param name="Attack">Factor on the member's attack power; above 0.</param>
/// <param name="Toward">How far toward the ladder's anchor twin the member's durability, attack power and mining speeds
/// move, 0 (the member's own value) to 1 (the twin's). Where a member has no twin, or the twin is lower for a stat,
/// the factors apply instead.</param>
public sealed record GradeStep(
  int Grade,
  string Name,
  float Durability,
  float Speed,
  float Attack,
  float Toward = 0f
);

/// <summary>A numbered ladder of grades and the item codes it covers. A collectible belongs to at most one ladder.</summary>
/// <param name="Code">The ladder's own code.</param>
/// <param name="Steps">The rungs, numbered 1 to <see cref="Top"/> in order.</param>
/// <param name="Members">Item codes or wildcards the ladder covers, as <c>domain:path</c> with <c>*</c> allowed.</param>
/// <param name="Anchor">The metal whose items the steps move toward, or null. A member's twin is the item whose code has
/// the ladder's <paramref name="Code"/> as a dash-separated path segment replaced by the anchor
/// (<c>game:pickaxe-iron</c> to <c>game:pickaxe-meteoriciron</c>).</param>
public sealed record GradeLadder(
  string Code,
  IReadOnlyList<GradeStep> Steps,
  IReadOnlyList<string> Members,
  string? Anchor = null
) {
  /// <summary>The highest grade number.</summary>
  public int Top => Steps.Count;

  /// <summary>The rung numbered <paramref name="grade"/>, clamped to 1 to <see cref="Top"/>.</summary>
  public GradeStep Step(int grade) =>
    Steps[System.Math.Clamp(grade, 1, Top) - 1];

  /// <summary>Parses one <c>config/gradeladders</c> file. Returns false with a human-readable
  /// <paramref name="error"/> naming the malformed field; <paramref name="ladder"/> is then null.</summary>
  internal static bool TryParse(
    JsonObject? node,
    out GradeLadder? ladder,
    out string? error
  ) {
    ladder = null;
    if (node is not { Exists: true }) {
      error = "missing grade ladder declaration";
      return false;
    }
    string code = node["code"].AsString("");
    if (string.IsNullOrWhiteSpace(code)) {
      error = "the ladder names no 'code'";
      return false;
    }

    var steps = new List<GradeStep>();
    foreach (JsonObject step in node["grades"].AsArray() ?? []) {
      int grade = step["grade"].AsInt(0);
      string name = step["name"].AsString("");
      float durability = step["durability"].AsFloat(0f);
      float speed = step["speed"].AsFloat(0f);
      float attack = step["attack"].AsFloat(0f);
      float toward = step["toward"].AsFloat(0f);
      if (grade != steps.Count + 1) {
        error =
          $"ladder '{code}': grades must be numbered 1, 2, 3 ... in order, found {grade} at position {steps.Count + 1}";
        return false;
      }
      if (string.IsNullOrWhiteSpace(name)) {
        error = $"ladder '{code}': grade {grade} names no 'name'";
        return false;
      }
      if (durability <= 0f || speed <= 0f || attack <= 0f) {
        error =
          $"ladder '{code}': grade {grade} needs 'durability', 'speed' and 'attack', all above 0";
        return false;
      }
      if (toward is < 0f or > 1f) {
        error = $"ladder '{code}': grade {grade} needs 'toward' from 0 to 1";
        return false;
      }
      steps.Add(new GradeStep(grade, name, durability, speed, attack, toward));
    }
    if (steps.Count == 0) {
      error = $"ladder '{code}' declares no grades";
      return false;
    }

    List<string> members =
    [
      .. (node["members"].AsArray() ?? []).Select(m => m.AsString("")),
    ];
    if (members.Count == 0 || members.Any(string.IsNullOrWhiteSpace)) {
      error = $"ladder '{code}' needs 'members', each a non-empty item code";
      return false;
    }

    string? anchor = node["anchor"].AsString(null);
    if (anchor != null && string.IsNullOrWhiteSpace(anchor)) {
      error = $"ladder '{code}' names an empty 'anchor'";
      return false;
    }
    if (anchor == null && steps.Any(s => s.Toward > 0f)) {
      error = $"ladder '{code}' gives a 'toward' and names no 'anchor'";
      return false;
    }

    error = null;
    ladder = new GradeLadder(code, steps, members, anchor);
    return true;
  }
}
