using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The action lines of a tooltip: their grouping, order, cut and the words of an output.</summary>
public sealed class ProcessTextActionTests {
  private const string Shear = "exlib:processtext-action-job-shear";
  private const string Vice = "exlib:processtext-action-craft-workbench-vice";
  private const string Lathe = "exlib:processtext-action-step-turn-lathe";
  private const string Drill = "exlib:processtext-action-step-drill-drillpress";

  private static readonly Dictionary<string, string> Names = new() {
    ["t:bloom"] = "Wrought iron bloom",
    ["t:bar"] = "Wrought iron square bar",
    ["t:half"] = "Wrought iron half",
    ["t:merchant"] = "Wrought iron merchant bar",
    ["t:small"] = "Small square",
    ["t:key"] = "Shaft Keys",
    ["t:plate"] = "Plate",
    ["t:plate2"] = "Plate",
    ["t:lathe"] = "Engine lathe",
    ["t:press"] = "Drilling machine",
    ["t:diagram"] = "Lathe diagram",
    ["t:saddle"] = "Lathe saddle pattern",
    ["t:poppet"] = "Lathe poppet pattern",
    ["t:chuck"] = "Chuck pattern",
    ["t:bend"] = "Lathe (Bend)",
    ["t:watt"] = "Watt Regulator",
    ["t:wall"] = "Through-Wall Box",
  };

  private static ProcessEdge Edge(
    string output,
    string action,
    string source = "fake",
    int count = 1,
    object[]? args = null,
    bool hand = false,
    System.Func<ItemStack, bool>? takes = null,
    bool handbookOnly = false,
    string input = "t:bloom",
    bool fullName = false
  ) =>
    new(
      input,
      1,
      output,
      count,
      source,
      "exlib:processtext-craft",
      null,
      hand,
      [],
      null,
      action,
      args,
      takes,
      handbookOnly,
      fullName
    );

  private static IReadOnlyList<string> Lines(
    ProcessEdge[] edges,
    Dictionary<string, string>? extra = null,
    string stackCode = "t:bloom",
    ProcessText? into = null,
    Dictionary<string, string>? layouts = null
  ) {
    var text = into ?? new ProcessText();
    text.Register(new FakeTextSource("fake", edges));
    using var world = new TestWorld();
    var item = new Item { Code = new AssetLocation(stackCode), ItemId = 9301 };
    world.Register(item);
    text.Build(world.World);
    return text.Lines(
      new ItemStack(item),
      ProcessTextWords.Of(Names, extra, layouts)
    );
  }

  // Fails when two edges of one action print as two lines, or the list stops naming at two outputs.
  [Fact]
  public void An_action_is_one_line_naming_two_outputs() {
    Assert.Equal(
      ["Cut at the shear: square bar"],
      Lines([Edge("t:bar", Shear)])
    );
    Assert.Equal(
      ["Cut at the shear: square bar and half"],
      Lines([Edge("t:bar", Shear), Edge("t:half", Shear)])
    );
    Assert.Equal(
      ["Cut at the shear: square bar, half and 1 more"],
      Lines([
        Edge("t:bar", Shear),
        Edge("t:half", Shear),
        Edge("t:merchant", Shear),
      ])
    );
  }

  // Fails when the builds line names two outputs and counts the rest from the third, or names three outputs as "and 1
  // more" (mutant: NamedBuilds read as 2).
  [Fact]
  public void The_builds_line_names_three_and_counts_the_rest() {
    const string Built = "exlib:processtext-action-built";

    Assert.Equal(
      ["Built into: engine lathe, drilling machine and through-wall box"],
      Lines([
        Edge("t:lathe", Built),
        Edge("t:press", Built),
        Edge("t:wall", Built),
      ])
    );
    Assert.Equal(
      [
        "Built into: engine lathe, drilling machine, through-wall box and 1 more",
      ],
      Lines([
        Edge("t:lathe", Built),
        Edge("t:press", Built),
        Edge("t:wall", Built),
        Edge("t:bend", Built),
      ])
    );
  }

  // Fails when a diagram's list prints the count of the grid recipe's yield before a name (mutant: the count kept for
  // the diagram action in ProcessText.OutputText), or names two parts and counts the rest from the third.
  [Fact]
  public void A_diagram_line_names_its_parts_without_counts() {
    const string Grid = "exlib:processtext-action-diagram";

    Assert.Equal(
      [
        "In the grid: lathe saddle pattern, lathe poppet pattern and chuck pattern",
      ],
      Lines(
        [
          Edge("t:saddle", Grid, count: 3, fullName: true, input: "t:diagram"),
          Edge("t:poppet", Grid, count: 2, fullName: true, input: "t:diagram"),
          Edge("t:chuck", Grid, count: 4, fullName: true, input: "t:diagram"),
        ],
        stackCode: "t:diagram"
      )
    );
  }

  // Fails when a diagram's list names a variant of its part (mutant: ProcessText.OutputText takes ItemName for the
  // diagram action), counts one shape once per variant, or counts the rest from a count of items not of names.
  [Fact]
  public void A_diagram_line_names_each_shape_once_and_counts_the_rest() {
    const string Grid = "exlib:processtext-action-diagram";
    var layouts = new Dictionary<string, string> {
      ["t:saddle"] = "Lathe (Saddle)",
      ["t:poppet"] = "Lathe (Saddle)",
      ["t:chuck"] = "Lathe (Chuck)",
      ["t:bend"] = "Lathe (Bend)",
      ["t:watt"] = "Lathe (Regulator)",
      ["t:wall"] = "Lathe (Wall)",
    };

    Assert.Equal(
      ["In the grid: lathe (saddle), lathe (chuck), lathe (bend) and 2 more"],
      Lines(
        [
          Edge("t:saddle", Grid, fullName: true, input: "t:diagram"),
          Edge("t:poppet", Grid, fullName: true, input: "t:diagram"),
          Edge("t:chuck", Grid, fullName: true, input: "t:diagram"),
          Edge("t:bend", Grid, fullName: true, input: "t:diagram"),
          Edge("t:watt", Grid, fullName: true, input: "t:diagram"),
          Edge("t:wall", Grid, fullName: true, input: "t:diagram"),
        ],
        stackCode: "t:diagram",
        layouts: layouts
      )
    );
  }

  // Fails when outputs are counted by code: two codes that print the same name show twice.
  [Fact]
  public void Outputs_that_print_one_name_count_once() =>
    Assert.Equal(
      ["Cut at the shear: plate and half"],
      Lines([
        Edge("t:plate", Shear),
        Edge("t:plate2", Shear),
        Edge("t:half", Shear),
      ])
    );

  // Fails when the fourth use stays a line, or the count of the rest is missing from the third.
  [Fact]
  public void Past_three_lines_the_third_counts_the_rest() =>
    Assert.Equal(
      [
        "Cut at the shear: plate",
        "Turn at the lathe: half",
        "And 2 more: see the handbook",
      ],
      Lines([
        Edge("t:plate", Shear),
        Edge("t:half", Lathe),
        Edge("t:bar", Drill),
        Edge("t:small", Vice, args: [3]),
      ])
    );

  // Fails when the cut drops a note (mutant: the first two lines kept whatever they are) or counts the rest wrong.
  [Fact]
  public void A_note_survives_the_cut_and_an_ordinary_line_goes() =>
    Assert.Equal(
      [
        "Cut at the shear: plate",
        "Joins no pile",
        "And 3 more: see the handbook",
      ],
      Lines(
        [
          Edge("t:plate", Shear),
          Edge("t:half", Lathe),
          Edge("t:bar", Drill),
          Edge("t:small", Vice, args: [3]),
          Edge("", "t:note", "iiex:notes"),
        ],
        new() { ["t:note"] = "Joins no pile" }
      )
    );

  // Fails when a gate is not asked, or hides an edge of another pair (mutants: the gate ignored; the output not compared).
  [Fact]
  public void A_gate_hides_the_edge_of_its_pair_only() {
    var text = new ProcessText();
    text.Gate("t:bloom", "t:plate", _ => false);

    Assert.Equal(
      ["Turn at the lathe: half"],
      Lines([Edge("t:plate", Shear), Edge("t:half", Lathe)], into: text)
    );
  }

  // Fails when lines follow the order of the edges, not a mod's source, the shear, then the craft sequence.
  [Fact]
  public void Lines_follow_the_source_order() =>
    Assert.Equal(
      [
        "Turn at the lathe: half",
        "Cut at the shear: plate",
        "Work at the vice bench, 3 steps: small square",
      ],
      Lines([
        Edge("t:small", Vice, CraftSequenceTextSource.SourceId, args: [3]),
        Edge("t:plate", Shear, ProcessJobTextSource.SourceId),
        Edge("t:half", Lathe, "iiex:routes"),
      ])
    );

  // Fails when the builds line is not last, or the note does not come before it.
  [Fact]
  public void Builds_stand_last_and_a_note_before_them() =>
    Assert.Equal(
      [
        "Cut at the shear: plate",
        "Joins no pile",
        "Built into: engine lathe and drilling machine",
      ],
      Lines(
        [
          Edge(
            "t:lathe",
            "exlib:processtext-action-built",
            ConstructionTextSource.SourceId
          ),
          Edge(
            "t:press",
            "exlib:processtext-action-built",
            ConstructionTextSource.SourceId
          ),
          Edge("", "t:note", "iiex:notes"),
          Edge("t:plate", Shear, ProcessJobTextSource.SourceId),
        ],
        new() { ["t:note"] = "Joins no pile" }
      )
    );

  // Fails when a built line of another source than the construction one is ranked among the ordinary lines (mutant: the
  // action test removed from ProcessText.Rank).
  [Fact]
  public void A_built_line_of_any_source_stands_last() =>
    Assert.Equal(
      ["Cut at the shear: plate", "Built into: engine lathe"],
      Lines([
        Edge("t:lathe", "exlib:processtext-action-built", "iiex:gridbuilds"),
        Edge("t:plate", Shear, ProcessJobTextSource.SourceId),
      ])
    );

  // Fails when an edge marked FullName drops the words its output shares with the stack (mutant: FullName ignored).
  [Fact]
  public void A_full_name_edge_keeps_the_shared_words() {
    Assert.Equal(
      ["Cut at the shear: wrought iron square bar"],
      Lines([Edge("t:bar", Shear, fullName: true)])
    );
    Assert.Equal(
      ["Cut at the shear: square bar"],
      Lines([Edge("t:bar", Shear)])
    );
  }

  // Fails when an item built into a product that an action of its own already gives says the build again (mutant: the
  // removal of the built edge beside an action edge of the same output).
  [Fact]
  public void A_build_an_action_already_gives_is_not_said_twice() =>
    Assert.Equal(
      ["Work at the vice bench, 2 steps: square bar"],
      Lines([
        Edge("t:bar", "exlib:processtext-action-built", "iiex:gridbuilds"),
        Edge("t:bar", Vice, args: [2]),
      ])
    );

  // Fails when a name left with only its variant in brackets prints bare, or the variant keeps its capital (mutants: the
  // reset of the shared head removed; the bracket skipped when lowering).
  [Fact]
  public void A_bracketed_variant_keeps_the_name_it_varies() =>
    Assert.Equal(
      ["Cut at the shear: lathe (bend)"],
      Lines([Edge("t:bend", Shear, input: "t:diagram")], stackCode: "t:diagram")
    );

  // Fails when two machines giving the same outputs print two lines with the outputs twice (mutant: the merge of
  // equal output lists removed from ProcessText.Actions).
  [Fact]
  public void Two_actions_with_the_same_outputs_are_one_line_and_an_or() =>
    Assert.Equal(
      [
        "Turn at the lathe: square bar",
        "Or drill at the drilling machine",
        "Cut at the shear: half",
      ],
      Lines([Edge("t:bar", Lathe), Edge("t:bar", Drill), Edge("t:half", Shear)])
    );

  // Fails when a hand edge beside a machine edge of the same output is a line of its own with the output again.
  [Fact]
  public void A_hand_route_follows_its_machine_as_an_or_line() =>
    Assert.Equal(
      [
        "Drill at the drilling machine: square bar",
        "Or work at the vice bench, 3 steps",
      ],
      Lines([Edge("t:bar", Drill), Edge("t:bar", Vice, args: [3], hand: true)])
    );

  // Fails when a hand edge with no machine edge beside it is dropped.
  [Fact]
  public void A_hand_route_alone_is_an_action() =>
    Assert.Equal(
      ["Work at the vice bench, 1 step: square bar"],
      Lines([Edge("t:bar", Vice, args: [1], hand: true)])
    );

  // Fails when Takes is not asked, or an edge marked handbook-only prints.
  [Fact]
  public void Takes_and_handbook_only_hide_an_edge() =>
    Assert.Equal(
      ["Cut at the shear: plate"],
      Lines([
        Edge("t:plate", Shear),
        Edge("t:half", Lathe, takes: _ => false),
        Edge("t:bar", Drill, handbookOnly: true),
      ])
    );

  // Fails when Takes is asked about another stack than the one the tooltip is of.
  [Fact]
  public void Takes_reads_the_stack_printed() {
    ItemStack? seen = null;
    var text = new ProcessText();
    text.Register(
      new FakeTextSource(
        "fake",
        Edge(
          "t:plate",
          Shear,
          takes: s => {
            seen = s;
            return true;
          }
        )
      )
    );
    using var world = new TestWorld();
    var item = new Item { Code = new AssetLocation("t:bloom"), ItemId = 9303 };
    world.Register(item);
    text.Build(world.World);
    var stack = new ItemStack(item);

    text.Lines(stack, ProcessTextWords.Of(Names));

    Assert.Same(stack, seen);
  }

  // Fails when the count of an output is dropped or the form is not asked for the output's own key.
  [Fact]
  public void An_output_says_its_count_by_its_itemcount_key() {
    var extra = new Dictionary<string, string> {
      ["t:itemcount-small"] =
        "{p0:no small squares|small square|# small squares}",
    };

    Assert.Equal(
      ["Cut at the shear: 4 small squares"],
      Lines([Edge("t:small", Shear, count: 4)], extra)
    );
    Assert.Equal(
      ["Cut at the shear: small square"],
      Lines([Edge("t:small", Shear)], extra)
    );
  }

  // Fails when a count above one with no itemcount key loses the number or keeps the material words.
  [Fact]
  public void An_output_with_no_key_says_x_and_its_short_name() {
    Assert.Equal(
      ["Cut at the shear: 4 x square bar"],
      Lines([Edge("t:bar", Shear, count: 4)])
    );
    Assert.Equal(["Cut at the shear: half"], Lines([Edge("t:half", Shear)]));
  }

  // Fails when the shared material words are taken off the front of a name only where the stack's name begins alike.
  [Fact]
  public void The_short_name_keeps_the_words_the_stack_does_not_share() =>
    Assert.Equal(
      ["Cut at the shear: small square"],
      Lines([Edge("t:small", Shear)], stackCode: "t:bloom")
    );

  // Fails when Lower drops only the first letter of a name in Title Case.
  [Fact]
  public void Every_title_case_word_is_lowered_but_a_proper_noun() {
    var text = new ProcessText();
    text.ProperNouns.Add("Watt");

    Assert.Equal(
      ["Cut at the shear: shaft keys and Watt regulator"],
      Lines([Edge("t:key", Shear), Edge("t:watt", Shear)], into: text)
    );
  }

  // Fails when the part of a hyphenated name after the hyphen keeps its capital (mutant: LowerName splitting at spaces
  // only).
  [Fact]
  public void The_parts_of_a_hyphenated_name_are_lowered() =>
    Assert.Equal(
      ["Cut at the shear: through-wall box"],
      Lines([Edge("t:wall", Shear)])
    );

  // Fails when a state with its own lines prints the unfinished and next lines.
  [Fact]
  public void A_state_with_lines_prints_them() {
    var text = new ProcessText();
    text.RegisterReader(new Reader(["Unfinished bar", "2 more passes"]));
    text.Register(new FakeTextSource("fake"));
    using var world = new TestWorld();
    var item = new Item { Code = new AssetLocation("t:bloom"), ItemId = 9302 };
    world.Register(item);
    text.Build(world.World);

    Assert.Equal(
      ["Unfinished bar", "2 more passes"],
      text.Lines(new ItemStack(item), ProcessTextWords.Of(Names))
    );
  }

  // Fails when an edge with no process text enters the handbook list or the wiki export.
  [Fact]
  public void An_action_only_edge_is_not_in_the_handbook_list() {
    var text = new ProcessText();
    text.Register(
      new FakeTextSource(
        "fake",
        new ProcessEdge(
          "t:diagram",
          1,
          "t:saddle",
          1,
          "fake",
          "",
          null,
          false,
          [],
          Action: "exlib:processtext-action-diagram"
        )
      )
    );
    using var world = new TestWorld();
    text.Build(world.World);
    ProcessWords words = ProcessTextWords.Of(Names);

    Assert.Empty(text.IngredientFor("t:diagram", words));
    Assert.Empty(text.CreatedBy("t:saddle", words));
    Assert.Null(text.UsedFor("t:diagram", words));
    Assert.Null(text.MadeFrom("t:saddle", words));
    Assert.Empty(
      ProcessTextExport.Build(text, words, "t")[
        "items"
      ]!.Children<Newtonsoft.Json.Linq.JProperty>()
    );
  }

  private sealed class Reader(IReadOnlyList<string> lines) : IProgressReader {
    public bool Claims(CollectibleObject collectible) => true;

    public bool TryRead(
      ItemStack stack,
      [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
        out ProgressState? state
    ) {
      state = new ProgressState(
        "t:bar",
        1,
        2,
        "exlib:progress-unit-passes",
        "",
        null,
        lines
      );
      return true;
    }
  }
}
