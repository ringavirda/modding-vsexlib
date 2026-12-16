using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The handbook list: every route of a collectible with each detail on a line of its own.</summary>
public sealed class ProcessTextListTests {
  private static readonly Dictionary<string, string> Names = new() {
    ["t:blank"] = "Blank",
    ["t:plate"] = "Plate",
    ["t:bar"] = "Bar",
    ["t:rod"] = "Rod",
    ["t:file"] = "File",
  };

  private static ProcessText Built(params ProcessEdge[] edges) {
    var text = new ProcessText();
    text.Register(new FakeTextSource("a", edges));
    using var world = new TestWorld();
    text.Build(world.World);
    return text;
  }

  private static ProcessEdge With(
    string input,
    string output,
    string? station = null,
    bool hand = false,
    params ProcessDetail[] details
  ) =>
    new(
      input,
      1,
      output,
      1,
      "fake",
      "exlib:processtext-craft",
      station,
      hand,
      details
    );

  // Fails when the list drops the details, or keeps their separator.
  [Fact]
  public void Lists_every_detail() {
    ProcessText text = Built(
      With(
        "t:blank",
        "t:plate",
        null,
        false,
        new ProcessDetail("exlib:processtext-steps", "3"),
        new ProcessDetail("exlib:processtext-with", "item:t:file")
      )
    );

    ProcessListEntry entry = Assert.Single(
      text.CreatedBy("t:plate", ProcessTextWords.Of(Names))
    );

    Assert.Equal("a blank, worked", entry.Head);
    Assert.Equal(["in 3 steps", "with file"], entry.Details);
  }

  // Fails when a folded hand route's details are left out, or come before the machine's.
  [Fact]
  public void A_hand_route_adds_its_details_after_the_machines() {
    ProcessText text = Built(
      With(
        "t:blank",
        "t:plate",
        "exlib:processtext-machine-lathe",
        false,
        new ProcessDetail("exlib:processtext-steps", "2")
      ),
      With(
        "t:blank",
        "t:plate",
        "exlib:processtext-machine-workbench-vice",
        true,
        new ProcessDetail("exlib:processtext-steps", "5")
      )
    );

    ProcessListEntry entry = Assert.Single(
      text.CreatedBy("t:plate", ProcessTextWords.Of(Names))
    );

    Assert.Equal(["in 2 steps", "in 5 steps"], entry.Details);
    Assert.Equal(
      "a blank, worked at the lathe or worked at the vice bench",
      entry.Head
    );
  }

  // Fails when the list stops at the two routes a summary line names.
  [Fact]
  public void Every_route_is_listed() {
    ProcessText text = Built(
      With("t:blank", "t:plate"),
      With("t:blank", "t:bar"),
      With("t:blank", "t:rod")
    );

    IReadOnlyList<ProcessListEntry> entries = text.IngredientFor(
      "t:blank",
      ProcessTextWords.Of(Names)
    );

    Assert.Equal(
      ["worked, into a plate", "worked, into a bar", "worked, into a rod"],
      entries.Select(e => e.Head)
    );
  }

  // Fails when an entry names the collectible the list is of for its icon instead of the other end of the route.
  [Fact]
  public void An_entry_names_the_other_end_of_the_route() {
    ProcessText text = Built(With("t:blank", "t:plate"));
    ProcessWords words = ProcessTextWords.Of(Names);

    Assert.Equal(["t:blank"], text.CreatedBy("t:plate", words).Single().Codes);
    Assert.Equal(
      ["t:plate"],
      text.IngredientFor("t:blank", words).Single().Codes
    );
  }
}
