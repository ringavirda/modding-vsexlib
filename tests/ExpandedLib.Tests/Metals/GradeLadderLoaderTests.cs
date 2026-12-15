using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.Metals;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The grade ladder catalogue: JSON declarations, malformed files and how member patterns resolve against items.</summary>
public class GradeLadderLoaderTests {
  private static GradeLadders Load(params string[] jsons) {
    var registry = new GradeLadders();
    GradeLadderLoader.Load(
      jsons.Select((j, i) => ($"test:config/gradeladders/{i}.json", j)),
      registry
    );
    return registry;
  }

  private static Item ItemOf(string code) =>
    new() { Code = new AssetLocation(code) };

  [Fact]
  public void A_ladder_declared_in_json_is_registered_with_its_steps_and_members() {
    GradeLadders registry = Load(GradeFixture.IronJson);

    GradeLadder ladder = Assert.Single(registry.All);
    Assert.Equal("iron", ladder.Code);
    Assert.Equal(3, ladder.Top);
    Assert.Equal(1.15f, ladder.Step(2).Durability);
    Assert.Equal(1.1f, ladder.Step(3).Speed);
    Assert.Equal("test:grade-iron-2", ladder.Step(2).Name);
    Assert.Equal(["test:*-iron"], ladder.Members);
  }

  // Fails when the anchor or a step's toward is not read from the file.
  [Fact]
  public void A_ladder_anchor_and_the_steps_toward_are_read() {
    GradeLadders registry = Load(
      """{ "code": "iron", "anchor": "meteoriciron", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1 }, { "grade": 2, "name": "m", "durability": 1.1, "speed": 1, "attack": 1, "toward": 0.5 } ], "members": [ "a:b" ] }"""
    );

    GradeLadder ladder = Assert.Single(registry.All);
    Assert.Equal("meteoriciron", ladder.Anchor);
    Assert.Equal(0f, ladder.Step(1).Toward);
    Assert.Equal(0.5f, ladder.Step(2).Toward);
  }

  // Fails when Resolve matches blocks too: a block coded like a member joins the ladder.
  [Fact]
  public void Members_resolve_items_only() {
    GradeLadders registry = Load(GradeFixture.IronJson);
    Item item = ItemOf("test:ingot-iron");
    var block = new Block { Code = new AssetLocation("test:plate-iron") };

    List<string> errors = registry.Resolve([item, block, null]);

    Assert.Empty(errors);
    Assert.Equal("iron", registry.For(item)?.Code);
    Assert.Null(registry.For(block));
  }

  // Fails when a later ladder takes an item an earlier one holds, or the clash goes unreported.
  [Fact]
  public void Code_in_two_ladders_fails_the_load() {
    GradeLadders registry = Load(
      GradeFixture.IronJson,
      GradeFixture.SteelJson.Replace("test:*-steel", "test:ingot-*")
    );
    Item item = ItemOf("test:ingot-iron");

    string error = Assert.Single(registry.Resolve([item]));

    Assert.Contains("test:ingot-iron", error);
    Assert.Contains("'iron'", error);
    Assert.Contains("'steel'", error);
    Assert.Equal("iron", registry.For(item)?.Code);
  }

  // Fails when a re-declared code replaces the first declaration or goes unreported.
  [Fact]
  public void A_ladder_redeclared_keeps_the_first() {
    GradeLadders registry = Load(GradeFixture.IronJson);
    GradeLadder other = registry.All.Single() with { Members = ["other:*"] };

    Assert.Contains("'iron'", Assert.Single(registry.Register(other)));

    Assert.Equal(["test:*-iron"], registry.All.Single().Members);
  }

  // Fails when Resolve keeps the membership of an earlier pass.
  [Fact]
  public void Resolve_replaces_the_membership() {
    GradeLadders registry = Load(GradeFixture.IronJson);
    Item item = ItemOf("test:ingot-iron");
    registry.Resolve([item]);

    registry.Resolve([]);

    Assert.Null(registry.For(item));
  }

  [Theory]
  [InlineData(
    "extra key",
    """{ "code": "x", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1 } ], "members": [ "a:b" ], "extra": 1 }""",
    "extra"
  )]
  [InlineData(
    "step key",
    """{ "code": "x", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1, "colour": 1 } ], "members": [ "a:b" ] }""",
    "colour"
  )]
  [InlineData(
    "code",
    """{ "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1 } ], "members": [ "a:b" ] }""",
    "code"
  )]
  [InlineData(
    "numbering",
    """{ "code": "x", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1 }, { "grade": 3, "name": "n", "durability": 1, "speed": 1, "attack": 1 } ], "members": [ "a:b" ] }""",
    "numbered"
  )]
  [InlineData(
    "name",
    """{ "code": "x", "grades": [ { "grade": 1, "durability": 1, "speed": 1, "attack": 1 } ], "members": [ "a:b" ] }""",
    "name"
  )]
  [InlineData(
    "factor",
    """{ "code": "x", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 0, "attack": 1 } ], "members": [ "a:b" ] }""",
    "above 0"
  )]
  [InlineData(
    "no grades",
    """{ "code": "x", "grades": [], "members": [ "a:b" ] }""",
    "no grades"
  )]
  [InlineData(
    "members",
    """{ "code": "x", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1 } ], "members": [] }""",
    "members"
  )]
  [InlineData(
    "toward range",
    """{ "code": "x", "anchor": "y", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1, "toward": 1.5 } ], "members": [ "a:b" ] }""",
    "'toward' from 0 to 1"
  )]
  [InlineData(
    "toward without anchor",
    """{ "code": "x", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1, "toward": 0.5 } ], "members": [ "a:b" ] }""",
    "names no 'anchor'"
  )]
  [InlineData(
    "empty anchor",
    """{ "code": "x", "anchor": " ", "grades": [ { "grade": 1, "name": "n", "durability": 1, "speed": 1, "attack": 1 } ], "members": [ "a:b" ] }""",
    "empty 'anchor'"
  )]
  [InlineData("syntax", "not json", "not readable as JSON")]
  // Fails when its guard is removed: each row is rejected by one guard only and leaves the registry empty.
  public void A_malformed_ladder_is_reported_and_skipped(
    string guard,
    string json,
    string fragment
  ) {
    var registry = new GradeLadders();

    List<string> errors = GradeLadderLoader.Load(
      [("test:config/gradeladders/bad.json", json)],
      registry
    );

    Assert.True(errors.Count == 1, guard);
    Assert.Contains(fragment, errors[0]);
    Assert.Empty(registry.All);
  }
}
