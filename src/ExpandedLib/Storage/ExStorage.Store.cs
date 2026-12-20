using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Storage;

public static partial class ExStorage {
  /// <summary>Writes what each variant of <paramref name="def"/> stores into the def: when every
  /// variant gets the same, plain keys; otherwise <c>*ByType</c> keys whose wildcards cover each
  /// group of variants with the same outcome and no variant of another. The GroundStorable behaviour
  /// goes first in the def's behaviours, ahead of those it lists.</summary>
  /// <param name="def">The item. Its own <c>behaviors</c> are kept after the new one, in a
  /// <c>behaviorsByType</c> entry too, because the game replaces an array by the matching
  /// entry.</param>
  /// <param name="variants">One entry for each variant the item defines.</param>
  /// <returns><paramref name="def"/>.</returns>
  /// <exception cref="ArgumentException">An entry sets both <see cref="StorageVariant.Props"/> and
  /// <see cref="StorageVariant.Reason"/>, or a blank reason.</exception>
  /// <exception cref="InvalidOperationException"><paramref name="def"/> already lists
  /// GroundStorable or has a <c>behaviorsByType</c> key.</exception>
  public static ExItemDef Store(
    ExItemDef def,
    IReadOnlyList<StorageVariant> variants
  ) {
    foreach (StorageVariant v in variants) {
      if (v.Props != null && v.Reason != null)
        throw new ArgumentException(
          $"{v.Path} has both properties and an exemption",
          nameof(variants)
        );
      if (v.Reason != null && string.IsNullOrWhiteSpace(v.Reason))
        throw new ArgumentException(
          $"{v.Path} is exempt with a blank reason",
          nameof(variants)
        );
    }
    List<IGrouping<string, StorageVariant>> groups =
    [
      .. variants
        .Where(v => v.Props != null || v.Reason != null)
        .GroupBy(Outcome),
    ];
    if (groups.Count == 0)
      return def;

    JObject json = def.ToJson();
    if (groups.Any(g => g.First().Props != null)) {
      if (HasGroundStorable(def))
        throw new InvalidOperationException(
          $"{def.Code} already lists GroundStorable"
        );
      if (json["behaviorsByType"] != null)
        throw new InvalidOperationException(
          $"{def.Code} has behaviorsByType, which Store cannot merge into"
        );
    }

    string[] all = [.. variants.Select(v => v.Path)];
    bool plain = groups.Count == 1 && groups[0].Count() == variants.Count;
    foreach (IGrouping<string, StorageVariant> group in groups) {
      StorageVariant first = group.First();
      JArray? behaviors =
        first.Props == null ? null : Behaviors(json, first.Props);
      if (plain) {
        if (behaviors != null)
          def.RootKey("behaviors", behaviors);
        else
          Exempt(def, first.Reason!);
        continue;
      }
      foreach (string wildcard in Wildcards([.. group.Select(v => v.Path)], all))
        if (behaviors != null)
          def.RootKeyByType("behaviorsByType", wildcard, behaviors);
        else
          def.AttributeByType(ExemptKey + "ByType", wildcard, first.Reason!);
    }
    return def;
  }

  private static string Outcome(StorageVariant v) =>
    v.Props != null
      ? "p" + v.Props.ToString(Formatting.None)
      : "r" + v.Reason;

  private static JArray Behaviors(JObject json, JObject props) {
    var list = new JArray(
      new JObject { ["name"] = "GroundStorable", ["properties"] = props }
    );
    if (json["behaviors"] is JArray existing)
      foreach (JToken b in existing)
        list.Add(b.DeepClone());
    return list;
  }

  // The fewest literal segments of a group member's code path that match no path outside the group;
  // one wildcard for each member, equal ones merged.
  private static IEnumerable<string> Wildcards(
    string[] members,
    string[] all
  ) {
    var found = new List<string>();
    foreach (string member in members) {
      string[] parts = member.Split('-');
      string? best = null;
      int bestStars = -1;
      for (int mask = 0; mask < 1 << parts.Length; mask++) {
        int stars = Enumerable
          .Range(0, parts.Length)
          .Count(i => (mask >> i & 1) == 1);
        if (stars <= bestStars)
          continue;
        string candidate = string.Join(
          '-',
          parts.Select((p, i) => (mask >> i & 1) == 1 ? "*" : p)
        );
        if (
          all.Where(p => ExReleases.Matches(candidate, "", p))
            .All(members.Contains)
        ) {
          best = candidate;
          bestStars = stars;
        }
      }
      if (!found.Contains(best!))
        found.Add(best!);
    }
    return found;
  }
}
