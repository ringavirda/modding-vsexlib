using System;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Storage;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="ExStorage.Store"/>: plain keys for one outcome, <c>*ByType</c> wildcards for several,
/// read back through the game's own solver.
/// </summary>
public class ExStorageStoreTests {
  private static readonly JObject Big = new() { ["layout"] = "Single" };
  private static readonly JObject Small = new() { ["layout"] = "Quadrants" };

  private static ExItemDef Def() =>
    ExItemDef
      .Create("test", "bar")
      .VariantGroup("metal", "iron", "copper", "tin")
      .Behavior("Other");

  private static StorageVariant V(
    string path,
    JObject? props = null,
    string? reason = null
  ) => new(path, props, reason);

  // The item as the game resolves the variant at path.
  private static JObject Solved(ExItemDef def, string path) {
    var item = def.ToJson();
    return StorageLaw
      .Resolve(item, "bar", "test")!
      .Single(v => v.Path == path)
      .Json;
  }

  private static string[] Names(JObject json) =>
    [.. json["behaviors"]!.Select(b => (string)b["name"]!)];

  // Fails when equal variants still get ByType keys (mutant: plain case written as a ByType map).
  [Fact]
  public void One_outcome_writes_plain_keys_with_the_behaviour_first() {
    ExItemDef def = ExStorage.Store(
      Def(),
      [V("bar-iron", Big), V("bar-copper", Big), V("bar-tin", Big)]
    );
    JObject json = def.ToJson();
    Assert.Null(json["behaviorsByType"]);
    Assert.Equal(["GroundStorable", "Other"], Names(json));
    Assert.Equal(Big, json["behaviors"]![0]!["properties"]);
  }

  // Fails when a ByType entry drops the def's own behaviours (the game replaces the array) or the
  // new one goes last (mutant: append instead of insert first).
  [Fact]
  public void Several_outcomes_each_keep_the_own_behaviours_after_the_new_one() {
    ExItemDef def = ExStorage.Store(
      Def(),
      [V("bar-iron", Big), V("bar-copper", Big), V("bar-tin", Small)]
    );
    Assert.Equal(["Other"], Names(def.ToJson()));
    Assert.Equal(["GroundStorable", "Other"], Names(Solved(def, "bar-tin")));
    Assert.Equal(Small, Solved(def, "bar-tin")["behaviors"]![0]!["properties"]);
    Assert.Equal(
      Big,
      Solved(def, "bar-copper")["behaviors"]![0]!["properties"]
    );
  }

  // Fails when a wildcard spills onto a variant of another outcome or one with none (mutant: the
  // wildcard check ignores variants outside the group).
  [Fact]
  public void Wildcards_match_their_group_only() {
    ExItemDef def = ExItemDef
      .Create("test", "bar")
      .VariantGroup("metal", "iron", "copper", "tin")
      .VariantGroup("form", "thin", "wide");
    ExStorage.Store(
      def,
      [
        V("bar-iron-thin", Big),
        V("bar-iron-wide", Big),
        V("bar-copper-thin", Small),
        V("bar-copper-wide", Big),
        V("bar-tin-thin"),
        V("bar-tin-wide", reason: "too soft"),
      ]
    );
    JObject map = (JObject)def.ToJson()["behaviorsByType"]!;
    Assert.Contains("*-iron-*", map.Properties().Select(p => p.Name));
    foreach (
      var (path, props) in new (string, JObject?)[]
      {
        ("bar-iron-thin", Big),
        ("bar-iron-wide", Big),
        ("bar-copper-thin", Small),
        ("bar-copper-wide", Big),
        ("bar-tin-thin", null),
        ("bar-tin-wide", null),
      }
    ) {
      JObject solved = Solved(def, path);
      Assert.Equal(
        props,
        solved["behaviors"]
          ?.FirstOrDefault(b => (string?)b["name"] == "GroundStorable")
          ?["properties"]
      );
    }
    Assert.Null(
      Solved(def, "bar-tin-thin")["attributes"]?[ExStorage.ExemptKey]
    );
    Assert.Equal(
      "too soft",
      (string?)Solved(def, "bar-tin-wide")["attributes"]![ExStorage.ExemptKey]
    );
  }

  // Fails when one exemption reason for every variant lands as a ByType map (mutant: the plain
  // case taken only for properties).
  [Fact]
  public void One_reason_for_every_variant_is_a_plain_attribute() {
    ExItemDef def = ExStorage.Store(
      Def(),
      [
        V("bar-iron", reason: "a"),
        V("bar-copper", reason: "a"),
        V("bar-tin", reason: "a"),
      ]
    );
    JObject json = def.ToJson();
    Assert.Equal("a", (string?)json["attributes"]![ExStorage.ExemptKey]);
    Assert.Null(json["attributes"]!["exlibStorageExemptByType"]);
    Assert.Null(json["behaviorsByType"]);
  }

  // Fails when a def with a behaviorsByType key of its own is edited (mutant: the guard removed).
  [Fact]
  public void A_def_with_behaviorsByType_is_refused() {
    ExItemDef def = Def()
      .RootKeyByType("behaviorsByType", "*-iron", new JArray());
    Assert.Throws<InvalidOperationException>(() =>
      ExStorage.Store(def, [V("bar-iron", Big)])
    );
  }

  // Fails when a def that lists GroundStorable gets a second (mutant: the guard removed).
  [Fact]
  public void A_def_that_lists_GroundStorable_is_refused() {
    ExItemDef def = Def().Behavior("GroundStorable");
    Assert.Throws<InvalidOperationException>(() =>
      ExStorage.Store(def, [V("bar-iron", Big)])
    );
  }

  // Fails when properties and a reason on one variant are taken (mutant: the check removed) and
  // when a blank reason is taken before the def is edited (mutant: the check tests for empty only).
  [Fact]
  public void Both_or_a_blank_reason_are_refused() {
    Assert.Throws<ArgumentException>(() =>
      ExStorage.Store(Def(), [V("bar-iron", Big, "x")])
    );
    ExItemDef def = Def();
    Assert.Throws<ArgumentException>(() =>
      ExStorage.Store(def, [V("bar-iron", Big), V("bar-tin", reason: " ")])
    );
    Assert.Null(def.ToJson()["behaviorsByType"]);
  }

  // Fails when variants with neither are written to (mutant: they are grouped with the rest).
  [Fact]
  public void Variants_with_nothing_leave_the_def_untouched() {
    ExItemDef def = ExStorage.Store(Def(), [V("bar-iron"), V("bar-tin")]);
    Assert.Equal(["Other"], Names(def.ToJson()));
    Assert.Null(def.ToJson()["behaviorsByType"]);
  }
}
