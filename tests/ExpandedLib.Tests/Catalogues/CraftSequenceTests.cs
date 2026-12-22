#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Machines;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The craft-sequence catalogue: loading, merging by machine and the grid gate that turns a
/// sequenced recipe away from every grid but its machine's.</summary>
public sealed class CraftSequenceTests
{
  private const string ShaftHand = """
    {
      "schema": 1,
      "machine": "workbench",
      "sequences": [
        {
          "recipe": "iiex:shaft hand",
          "steps": [
            { "tool": "game:chisel-*", "offhand": "game:hammer-*", "seconds": 3, "help": "iiex:craftstep-shaft-hand-1" },
            { "tool": "iiex:file-*", "seconds": 2, "help": "iiex:craftstep-shaft-hand-2" },
            { "tool": null, "seconds": 1, "animation": "fitting", "at": "vice" },
            { "tool": "game:chisel-*", "offhand": "game:hammer-*", "seconds": 3 }
          ],
          "byproducts": [ { "type": "item", "code": "iiex:metalbit-castiron", "quantity": 1 } ]
        }
      ]
    }
    """;

  private static List<CraftSequenceSet> Parse(
    out List<string> errors,
    string json
  ) =>
    CraftSequenceLoader.Parse(
      [("iiex:config/craftsequences/workbench.json", json)],
      out errors
    );

  // Fails when the loader keeps one step or drops the off-hand tool.
  [Fact]
  public void A_four_step_sequence_with_an_offhand_tool_loads_whole()
  {
    List<CraftSequenceSet> sets = Parse(out List<string> errors, ShaftHand);

    Assert.Empty(errors);
    CraftSequence sequence = Assert.Single(Assert.Single(sets).Sequences);
    Assert.Equal(
      ["game:chisel-*", "iiex:file-*", null, "game:chisel-*"],
      sequence.Steps.Select(s => s.Tool)
    );
    Assert.Equal(
      ["game:hammer-*", null, null, "game:hammer-*"],
      sequence.Steps.Select(s => s.Offhand)
    );
    Assert.Equal([3f, 2f, 1f, 3f], sequence.Steps.Select(s => s.Seconds));
    Assert.Equal(CraftStep.Vice, sequence.Steps[2].At);
    Assert.Equal("fitting", sequence.Steps[2].Animation);
    Assert.Equal("iiex:craftstep-shaft-hand-1", sequence.Steps[0].Help);
    CraftByproduct byproduct = Assert.Single(sequence.Byproducts);
    Assert.Equal("iiex:metalbit-castiron", byproduct.Code);
  }

  // Fails when the loader drops a step's sound or a file's tool defaults.
  [Fact]
  public void A_step_sound_and_the_tool_defaults_load()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """
      {
        "machine": "workbench",
        "tools": [ { "tool": "iiex:file-*", "animation": "filing", "sound": "sounds/effect/file", "stroke": 1.5, "strike": 0.5 } ],
        "sequences": [ { "recipe": "iiex:r", "steps": [ { "tool": "game:hammer-*", "sound": "sounds/effect/rivet" } ] } ]
      }
      """
    );

    Assert.Empty(errors);
    CraftSequenceSet set = Assert.Single(sets);
    Assert.Equal("sounds/effect/rivet", set.Sequences[0].Steps[0].Sound);
    Assert.Equal(
      new CraftToolDefault(
        "iiex:file-*",
        "filing",
        "sounds/effect/file",
        1.5f,
        0.5f
      ),
      Assert.Single(set.Tools!)
    );
  }

  // Fails when the loader accepts a tool default that names nothing to play or strikes outside its stroke.
  [Theory]
  [InlineData("""{ "tool": "x" }""", "no animation or sound")]
  [InlineData("""{ "animation": "a" }""", "no 'tool'")]
  [InlineData(
    """{ "tool": "x", "animation": "a", "stroke": 1, "strike": 1 }""",
    "strikes at"
  )]
  [InlineData("""{ "tool": "x", "animation": "a", "sped": 1 }""", "sped")]
  public void A_malformed_tool_default_is_reported_and_skipped(
    string tool,
    string message
  )
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      $$"""{ "machine": "workbench", "tools": [ {{tool}} ], "sequences": [] }"""
    );

    Assert.Empty(sets);
    Assert.Contains(message, Assert.Single(errors));
  }

  // Fails when a declared default does not replace the hammer's or the latest pattern does not win,
  // or Clear drops the built-in hammer.
  [Fact]
  public void The_registry_starts_with_the_hammer_and_a_declaration_overrides_it()
  {
    var registry = new CraftSequenceRegistry();
    Assert.Equal(
      "hammerhit",
      registry.ToolDefault("game:hammer-steel")?.Animation
    );
    Assert.Null(registry.ToolDefault("game:saw-iron"));
    Assert.Null(registry.ToolDefault(null));

    registry.DefineTool(new CraftToolDefault("game:hammer-*", "slam", null));
    Assert.Equal("slam", registry.ToolDefault("game:hammer-steel")?.Animation);
    Assert.Single(registry.Tools);

    registry.DefineTool(new CraftToolDefault("game:*", "swing", null));
    Assert.Equal("swing", registry.ToolDefault("game:hammer-steel")?.Animation);

    registry.Clear();
    Assert.Equal(
      "hammerhit",
      registry.ToolDefault("game:hammer-steel")?.Animation
    );
  }

  // Fails when the loader drops a file's place sounds or the registry does not take them in.
  [Fact]
  public void A_files_place_sounds_load_into_the_registry()
  {
    var registry = new CraftSequenceRegistry();

    List<string> errors = CraftSequenceLoader.Load(
      [
        (
          "iiex:config/craftsequences/workbench.json",
          """
          {
            "machine": "workbench",
            "places": [ { "material": "game:rod-*", "sound": "game:sounds/block/anvil" } ],
            "sequences": []
          }
          """
        ),
      ],
      registry
    );

    Assert.Empty(errors);
    Assert.Equal(
      new CraftPlaceDefault("game:rod-*", "game:sounds/block/anvil"),
      registry.PlaceDefault("game:rod-iron")
    );
  }

  // Fails when the loader accepts a place sound that names no material or no sound, or an unknown key.
  [Theory]
  [InlineData("""{ "sound": "s" }""", "no 'material'")]
  [InlineData("""{ "material": "m" }""", "no 'sound'")]
  [InlineData("""{ "material": "m", "sound": "s", "volume": 1 }""", "volume")]
  public void A_malformed_place_sound_is_reported_and_skipped(
    string place,
    string message
  )
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      $$"""{ "machine": "workbench", "places": [ {{place}} ], "sequences": [] }"""
    );

    Assert.Empty(sets);
    Assert.Contains(message, Assert.Single(errors));
  }

  // Fails when the registry starts with a place sound, the latest matching pattern does not win, a
  // pattern declared again is kept twice, or Clear keeps a place sound.
  [Fact]
  public void The_registry_starts_with_no_place_sound_and_the_latest_pattern_wins()
  {
    var registry = new CraftSequenceRegistry();
    Assert.Null(registry.PlaceDefault("game:rod-iron"));
    Assert.Null(registry.PlaceDefault(null));

    registry.DefinePlace(new CraftPlaceDefault("game:*", "sounds/a"));
    registry.DefinePlace(new CraftPlaceDefault("game:rod-*", "sounds/b"));
    Assert.Equal("sounds/b", registry.PlaceDefault("game:rod-iron")?.Sound);
    Assert.Equal("sounds/a", registry.PlaceDefault("game:plate-iron")?.Sound);
    Assert.Null(registry.PlaceDefault("iiex:pinion"));

    registry.DefinePlace(new CraftPlaceDefault("game:*", "sounds/c"));
    Assert.Equal(2, registry.Places.Count);
    Assert.Equal("sounds/c", registry.PlaceDefault("game:plate-iron")?.Sound);

    registry.Clear();
    Assert.Empty(registry.Places);
  }

  // Fails when a tool default of stroke 0 or less is accepted, which hangs the run at its first hold.
  [Theory]
  [InlineData(0f)]
  [InlineData(-1f)]
  public void A_tool_default_with_no_stroke_is_refused(float stroke)
  {
    var tools = new CraftSequenceRegistry();

    Assert.Throws<ArgumentOutOfRangeException>(() =>
      tools.DefineTool(new CraftToolDefault("x", "a", null, stroke, 0f))
    );
  }

  // Fails when a tool default that strikes before its stroke starts, or at or after it ends, is accepted.
  [Theory]
  [InlineData(-0.1f)]
  [InlineData(1f)]
  public void A_tool_default_that_strikes_outside_its_stroke_is_refused(
    float strike
  )
  {
    var tools = new CraftSequenceRegistry();

    Assert.Throws<ArgumentOutOfRangeException>(() =>
      tools.DefineTool(new CraftToolDefault("x", "a", null, 1f, strike))
    );
  }

  // Fails when a step's hits are not read, or a step naming both hits and seconds is accepted.
  [Fact]
  public void A_step_takes_hits_or_seconds_and_not_both()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [ { "tool": "x", "hits": 2 } ] } ] }"""
    );
    Assert.Empty(errors);
    CraftStep step = Assert.Single(Assert.Single(sets).Sequences[0].Steps);
    Assert.Equal(2, step.Hits);
    Assert.Equal(0f, step.Seconds);

    sets = Parse(
      out errors,
      """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [ { "hits": 2, "seconds": 1 } ] } ] }"""
    );
    Assert.Empty(sets);
    Assert.Contains("both", Assert.Single(errors));

    sets = Parse(
      out errors,
      """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [ { "hits": 0 } ] } ] }"""
    );
    Assert.Empty(sets);
    Assert.Contains("not a count", Assert.Single(errors));
  }

  // Fails when the loader accepts a sequence with no steps.
  [Fact]
  public void A_sequence_with_no_steps_is_reported_and_skipped()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [] } ] }"""
    );

    Assert.Empty(sets);
    Assert.Contains("no steps", Assert.Single(errors));
  }

  // Fails when the loader stops auditing a step's keys.
  [Fact]
  public void A_step_naming_an_unknown_key_is_reported_and_skipped()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [ { "tol": "x" } ] } ] }"""
    );

    Assert.Empty(sets);
    Assert.Contains("tol", Assert.Single(errors));
  }

  // Fails when the loader reads an unknown step position.
  [Fact]
  public void A_step_at_an_unknown_place_is_reported_and_skipped()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [ { "at": "floor" } ] } ] }"""
    );

    Assert.Empty(sets);
    Assert.Contains("floor", Assert.Single(errors));
  }

  // Fails when a later declaration replaces the first or goes unreported.
  [Fact]
  public void A_second_declaration_for_one_recipe_loses_and_is_reported()
  {
    var registry = new CraftSequenceRegistry();

    List<string> errors = CraftSequenceLoader.Load(
      [
        ("iiex:config/craftsequences/workbench.json", ShaftHand),
        (
          "othermod:config/craftsequences/workbench.json",
          """{ "machine": "workbench", "sequences": [ { "recipe": "iiex:shaft hand", "steps": [ { "tool": "othermod:saw-*" } ] } ] }"""
        ),
      ],
      registry
    );

    string clash = Assert.Single(errors);
    Assert.StartsWith("othermod:config/craftsequences/workbench.json:", clash);
    CraftSequence held = registry.Sequence("workbench", "iiex:shaft hand")!;
    Assert.Equal(4, held.Steps.Length);
  }

  // Fails when a cleared registry still answers by recipe or keeps the name taken (mutant: Clear leaves the names).
  [Fact]
  public void A_cleared_registry_takes_the_same_recipe_again()
  {
    var registry = new CraftSequenceRegistry();
    (string, string)[] file =
    [
      ("iiex:config/craftsequences/workbench.json", ShaftHand),
    ];
    CraftSequenceLoader.Load(file, registry);

    registry.Clear();

    Assert.Null(registry.Sequence("workbench", "iiex:shaft hand"));
    Assert.Empty(CraftSequenceLoader.Load(file, registry));
    Assert.NotNull(registry.Sequence("WORKBENCH", "iiex:Shaft Hand"));
  }

  // Fails when the registry files a sequence under the wrong machine.
  [Fact]
  public void Another_machine_may_declare_the_same_recipe()
  {
    var registry = new CraftSequenceRegistry();

    List<string> errors = CraftSequenceLoader.Load(
      [
        ("a:config/craftsequences/a.json", ShaftHand),
        (
          "b:config/craftsequences/b.json",
          ShaftHand.Replace("workbench", "lathe")
        ),
      ],
      registry
    );

    Assert.Empty(errors);
    Assert.NotNull(registry.Sequence("lathe", "iiex:shaft hand"));
    Assert.Equal(2, registry.Machines.Count);
  }

  private const string Marked = """
    {
      "machine": "workbench",
      "sequences": [
        {
          "recipe": "iiex:r",
          "chips": "iiex:metalbit-iron",
          "steps": [
            { "tool": "x", "uses": ["iiex:plate-*", "iiex:rod"] },
            { "tool": "x", "cuts": true, "draws": "iiex:blank-turned" },
            { "tool": "x", "cuts": true },
            { "tool": "x", "uses": ["iiex:bolt"], "draws": "iiex:blank-bevel" }
          ]
        }
      ]
    }
    """;

  private static CraftSequence MarkedSequence()
  {
    List<CraftSequenceSet> sets = Parse(out List<string> errors, Marked);
    Assert.Empty(errors);
    return Assert.Single(Assert.Single(sets).Sequences);
  }

  // Fails when a step's uses, draws or cuts, or a sequence's chips, is not read.
  [Fact]
  public void A_step_reads_its_uses_draws_and_cuts_and_a_sequence_its_chips()
  {
    CraftSequence sequence = MarkedSequence();

    Assert.Equal(["iiex:plate-*", "iiex:rod"], sequence.Steps[0].Uses);
    Assert.Equal("iiex:blank-turned", sequence.Steps[1].Draws);
    Assert.Equal(
      [false, true, true, false],
      sequence.Steps.Select(s => s.Cuts)
    );
    Assert.Equal("iiex:metalbit-iron", sequence.Chips);
  }

  // Fails when an absent field is read as anything but empty, null, false and null.
  [Fact]
  public void Absent_fields_give_empty_null_false_and_null()
  {
    CraftSequenceSet set = Assert.Single(Parse(out _, ShaftHand));
    CraftSequence sequence = set.Sequences[0];

    Assert.All(sequence.Steps, s => Assert.Empty(s.Uses));
    Assert.All(sequence.Steps, s => Assert.Null(s.Draws));
    Assert.All(sequence.Steps, s => Assert.False(s.Cuts));
    Assert.Null(sequence.Chips);
  }

  // Fails when ChipsCode ignores the first byproduct, prefers it to a named chips code, or invents a code.
  [Fact]
  public void The_chips_code_falls_back_to_the_first_byproduct()
  {
    CraftSequence shed = Assert.Single(
      Assert.Single(Parse(out _, ShaftHand)).Sequences
    );
    Assert.Equal("iiex:metalbit-castiron", shed.ChipsCode);
    Assert.Equal("iiex:own", (shed with { Chips = "iiex:own" }).ChipsCode);
    Assert.Null((shed with { Byproducts = [] }).ChipsCode);
  }

  // Fails when a malformed field is accepted. Each input trips only its own check.
  [Theory]
  [InlineData(
    """{ "tool": "x", "uses": "iiex:plate" }""",
    "",
    "names a 'uses' that is not a list"
  )]
  [InlineData(
    """{ "tool": "x", "uses": ["iiex:plate", " "] }""",
    "",
    "names a blank 'uses' entry"
  )]
  [InlineData(
    """{ "tool": "x", "uses": ["iiex:plate", 3] }""",
    "",
    "names a 'uses' entry that is not a string"
  )]
  [InlineData(
    """{ "tool": "x", "cuts": "yes" }""",
    "",
    "names a 'cuts' that is not true or false"
  )]
  [InlineData("""{ "tool": "x", "draws": " " }""", "", "names a blank 'draws'")]
  [InlineData("""{ "tool": "x", "shape": " " }""", "", "names a blank 'shape'")]
  [InlineData(
    """{ "tool": "x" }""",
    """, "chips": " " """,
    "names a blank 'chips'"
  )]
  [InlineData(
    """{ "tool": "x", "cuts": true }""",
    "",
    "cuts, but the sequence names no 'chips' and sheds no byproduct"
  )]
  public void A_malformed_step_field_is_reported_and_skipped(
    string step,
    string sequence,
    string message
  )
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      $$"""{ "machine": "workbench", "sequences": [ { "recipe": "iiex:r", "steps": [ {{step}} ]{{sequence}} } ] }"""
    );

    Assert.Empty(sets);
    string error = Assert.Single(errors);
    Assert.Contains("workbench: ", error);
    Assert.Contains(message, error);
  }

  // Fails when a cutting step is refused although the sequence sheds a byproduct or names chips.
  [Fact]
  public void A_cutting_step_is_accepted_with_a_byproduct_or_chips()
  {
    CraftSequence shed = Assert.Single(
      Assert
        .Single(
          Parse(
            out List<string> errors,
            ShaftHand.Replace(
              "\"seconds\": 2,",
              "\"seconds\": 2, \"cuts\": true,"
            )
          )
        )
        .Sequences
    );

    Assert.Empty(errors);
    Assert.Contains(shed.Steps, s => s.Cuts);
    Assert.Equal("iiex:metalbit-castiron", shed.ChipsCode);
    Assert.Equal("iiex:metalbit-iron", MarkedSequence().ChipsCode);
  }

  // Fails when the loader reports an unknown key for a file that uses uses, draws, cuts and chips.
  [Fact]
  public void A_file_using_every_field_reports_no_unknown_key()
  {
    List<string> errors = CraftSequenceLoader.Load(
      [("iiex:config/craftsequences/w.json", Marked)],
      new CraftSequenceRegistry()
    );

    Assert.Empty(errors);
  }

  // Fails when a helper counts the wrong steps, does not clamp, or lets a drawing step add a cut.
  [Fact]
  public void The_helpers_answer_at_the_start_mid_route_and_past_the_end()
  {
    CraftSequence sequence = MarkedSequence();

    Assert.Empty(sequence.UsedBefore(0));
    Assert.Null(sequence.DrawnBefore(0));
    Assert.Equal(0, sequence.CutsBefore(0));

    Assert.Equal(["iiex:plate-*", "iiex:rod"], sequence.UsedBefore(2));
    Assert.Equal("iiex:blank-turned", sequence.DrawnBefore(2));
    Assert.Equal(0, sequence.CutsBefore(2));
    Assert.Equal(1, sequence.CutsBefore(3));

    Assert.Equal(
      ["iiex:plate-*", "iiex:rod", "iiex:bolt"],
      sequence.UsedBefore(99)
    );
    Assert.Equal("iiex:blank-bevel", sequence.DrawnBefore(99));
    Assert.Equal(1, sequence.CutsBefore(99));
    Assert.Empty(sequence.UsedBefore(-3));
    Assert.Null(sequence.DrawnBefore(-3));
    Assert.Equal(0, sequence.CutsBefore(-3));
  }

  // Fails when a step that draws is counted as a cut.
  [Fact]
  public void A_step_that_draws_adds_no_cut()
  {
    CraftSequence sequence = MarkedSequence();

    Assert.Equal(0, sequence.CutsBefore(2));
  }

  private static CraftSequence Shaped(params string?[] shapes) =>
    new(
      "iiex:r",
      [
        .. shapes.Select(shape => new CraftStep(
          "x",
          null,
          1f,
          null,
          null,
          null,
          Shape: shape
        )),
      ],
      []
    );

  // Fails when the shape shows before its step ends (mutant: Take(reached - 1)).
  [Fact]
  public void Shape_shows_from_its_step_on()
  {
    CraftSequence sequence = Shaped(null, "iiex:item/a-1", null);

    Assert.Null(sequence.ShapeBefore(0));
    Assert.Null(sequence.ShapeBefore(1));
    Assert.Equal("iiex:item/a-1", sequence.ShapeBefore(2));
    Assert.Equal("iiex:item/a-1", sequence.ShapeBefore(3));
  }

  // Fails when the earliest shape wins over a later one (mutant: FirstOrDefault).
  [Fact]
  public void A_later_shape_replaces_an_earlier()
  {
    CraftSequence sequence = Shaped("iiex:item/a-1", "iiex:item/a-2");

    Assert.Equal("iiex:item/a-1", sequence.ShapeBefore(1));
    Assert.Equal("iiex:item/a-2", sequence.ShapeBefore(2));
  }

  // Fails when only the last completed step is read, not the last one with a shape (mutant: last step only).
  [Fact]
  public void Calipers_after_a_shape_keep_it()
  {
    CraftSequence sequence = Shaped("iiex:item/a-1", null, null);

    Assert.Equal("iiex:item/a-1", sequence.ShapeBefore(3));
    Assert.Equal("iiex:item/a-1", sequence.ShapeBefore(99));
    Assert.Null(sequence.ShapeBefore(-3));
  }

  // Fails when a sequence naming both draws and shape loads (mutant: the refusal dropped).
  [Fact]
  public void Draws_and_shape_in_one_sequence_are_refused()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """
      {
        "machine": "workbench",
        "sequences": [
          {
            "recipe": "iiex:r",
            "steps": [
              { "tool": "x", "draws": "iiex:blank-turned" },
              { "tool": "x", "shape": "iiex:item/a-1" }
            ]
          }
        ]
      }
      """
    );

    Assert.Contains("names both 'draws' and 'shape'", Assert.Single(errors));
    Assert.Empty(sets);
  }

  // Fails when a shape is not read from its step (mutant: the field read from 'draws').
  [Fact]
  public void A_step_reads_its_shape()
  {
    List<CraftSequenceSet> sets = Parse(
      out List<string> errors,
      """
      {
        "machine": "workbench",
        "sequences": [
          { "recipe": "iiex:r", "steps": [ { "tool": "x", "shape": "iiex:item/a-1" } ] }
        ]
      }
      """
    );

    Assert.Empty(errors);
    Assert.Equal(
      "iiex:item/a-1",
      Assert.Single(Assert.Single(sets).Sequences).Steps[0].Shape
    );
  }

  private static GridRecipe Recipe(string name) =>
    new()
    {
      Name = new AssetLocation(name),
      Width = 2,
      Height = 2,
    };

  private static bool Matches(TestWorld world, GridRecipe recipe) =>
    world.Api.Event.TriggerMatchesRecipe(null!, recipe, [], 3);

  // Fails when the handler checks width only: the 2 x 2 sequenced recipe would match unmarked.
  [Fact]
  public void A_sequenced_recipe_is_refused_in_the_hand_grid_and_matched_at_its_machine()
  {
    CraftSequenceRegistry.Shared.Clear();
    try
    {
      CraftSequenceLoader.Load([
        ("iiex:config/craftsequences/w.json", ShaftHand),
      ]);
      using var world = new TestWorld();
      CraftSequenceGate.Register(world.Api.Event);
      GridRecipe sequenced = Recipe("iiex:shaft hand");
      GridRecipe plain = Recipe("iiex:plain");

      Assert.False(Matches(world, sequenced));
      Assert.True(Matches(world, plain));
      using (CraftSequenceGate.At("workbench"))
        Assert.True(Matches(world, sequenced));
      using (CraftSequenceGate.At("lathe"))
        Assert.False(Matches(world, sequenced));
      Assert.False(Matches(world, sequenced));
    }
    finally
    {
      CraftSequenceRegistry.Shared.Clear();
    }
  }

  // Fails when the harness asks every handler for a yes, which the game does not: it answers with the last one
  // subscribed, so a later handler's true overrides the gate.
  [Fact]
  public void The_last_subscribed_handler_answers_the_match()
  {
    CraftSequenceRegistry.Shared.Clear();
    try
    {
      CraftSequenceLoader.Load([
        ("iiex:config/craftsequences/w.json", ShaftHand),
      ]);
      using var world = new TestWorld();
      CraftSequenceGate.Register(world.Api.Event);
      GridRecipe sequenced = Recipe("iiex:shaft hand");

      world.Api.Event.MatchesGridRecipe += (_, _, _, _) => true;

      Assert.True(Matches(world, sequenced));
    }
    finally
    {
      CraftSequenceRegistry.Shared.Clear();
    }
  }
}
#endif
