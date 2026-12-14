using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The process text generator: which edges a line names, in what order, and how a hand route folds.</summary>
public sealed class ProcessTextTests {
  private static readonly Dictionary<string, string> Names = new() {
    ["t:blank"] = "Blank",
    ["t:plate"] = "Plate",
    ["t:bar"] = "Bar",
    ["t:rod"] = "Rod",
    ["t:nail"] = "Nail",
  };

  private static ProcessText Built(params IProcessTextSource[] sources) {
    var text = new ProcessText();
    foreach (IProcessTextSource source in sources)
      text.Register(source);
    using var world = new TestWorld();
    text.Build(world.World);
    return text;
  }

  private static ProcessEdge Rolled(string output) =>
    FakeTextSource.Edge(
      "t:blank",
      output,
      "exlib:processtext-craft",
      "exlib:processtext-machine-lathe"
    );

  // Fails when the line names every route instead of two and a count of the rest.
  [Fact]
  public void Two_routes_then_n_more() {
    ProcessText text = Built(
      new FakeTextSource(
        "a",
        Rolled("t:plate"),
        Rolled("t:bar"),
        Rolled("t:rod")
      )
    );

    string line = text.UsedFor("t:blank", ProcessTextWords.Of(Names))!;

    Assert.Equal(
      "Used for: worked at the lathe, into a plate, or worked at the lathe, into a bar, and 1 more",
      line
    );
  }

  // Fails when a hand edge with a machine edge's input and output counts as a route of its own:
  // the line then names the hand route beside the machine's, and the third edge falls into "and 1 more".
  [Fact]
  public void Hand_route_folds_into_its_machine_route() {
    ProcessText text = Built(
      new FakeTextSource(
        "a",
        Rolled("t:plate"),
        FakeTextSource.Edge(
          "t:blank",
          "t:plate",
          station: "exlib:processtext-machine-workbench-vice",
          hand: true
        ),
        Rolled("t:bar")
      )
    );

    string line = text.UsedFor("t:blank", ProcessTextWords.Of(Names))!;

    Assert.Equal(
      "Used for: worked at the lathe or worked at the vice bench, into a plate, or worked at the lathe, into a bar",
      line
    );
  }

  // Fails when a hand edge with no machine edge beside it is dropped.
  [Fact]
  public void A_hand_route_alone_is_a_route() {
    ProcessText text = Built(
      new FakeTextSource(
        "a",
        FakeTextSource.Edge(
          "t:blank",
          "t:plate",
          station: "exlib:processtext-machine-workbench-vice",
          hand: true
        )
      )
    );

    Assert.Equal(
      "Used for: worked at the vice bench, into a plate",
      text.UsedFor("t:blank", ProcessTextWords.Of(Names))
    );
  }

  // Fails when edges are ordered by output code instead of registration then declaration.
  [Fact]
  public void Order_is_registration_then_declaration() {
    ProcessText text = Built(
      new FakeTextSource("late", Rolled("t:rod"), Rolled("t:bar")),
      new FakeTextSource("later", Rolled("t:nail"))
    );
    text.Register(new FakeTextSource("late", Rolled("t:plate")));

    Assert.Equal(
      ["t:rod", "t:bar", "t:nail"],
      text.EdgesFor("t:blank").Select(e => e.Output)
    );
  }

  // Fails when every query rebuilds the edges from the sources.
  [Fact]
  public void Edges_build_once() {
    var source = new FakeTextSource("a", Rolled("t:plate"));
    ProcessText text = Built(source);

    _ = text.EdgesFor("t:blank");
    _ = text.UsedFor("t:blank", ProcessTextWords.Of(Names));
    _ = text.MadeFrom("t:plate", ProcessTextWords.Of(Names));

    Assert.Equal(1, source.Reads);
  }

  // Fails when a line is made for a code no edge names, or the Made from side prints the input's own routes.
  [Fact]
  public void An_edge_prints_on_the_input_and_output_side_only() {
    ProcessText text = Built(new FakeTextSource("a", Rolled("t:plate")));
    ProcessWords words = ProcessTextWords.Of(Names);

    Assert.Equal(
      "Made from: a blank, worked at the lathe",
      text.MadeFrom("t:plate", words)
    );
    Assert.Null(text.MadeFrom("t:blank", words));
    Assert.Null(text.UsedFor("t:plate", words));
    Assert.Null(text.UsedFor("t:rod", words));
  }

  // Fails when the count of an output above one is printed as a bare name.
  [Fact]
  public void An_output_count_above_one_leads_the_name() {
    ProcessText text = Built(
      new FakeTextSource(
        "a",
        FakeTextSource.Edge(
          "t:plate",
          "t:nail",
          "exlib:processtext-job-shear",
          "exlib:processtext-machine-shear",
          outputCount: 2
        )
      )
    );

    Assert.Equal(
      "Used for: cut at the shear, into 2x nail",
      text.UsedFor("t:plate", ProcessTextWords.Of(Names))
    );
  }
}
