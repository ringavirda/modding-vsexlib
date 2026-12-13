#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>The <c>expect</c> forms that read help rows, the last refusal and a held item's info by lang
/// key (setups.md, Steps the setups add).</summary>
[Collection("Setups")]
public class SetupTextExpectTests : IDisposable
{
  public void Dispose() => SetupPlacers.Clear();

  private const string Place =
    "{\"place\": {\"id\": \"s\", \"code\": \"setuptext:speaker\", \"at\": [0, 0, 0]}}";

  private const string Click = "{\"interact\": {\"at\": [0, 0, 0]}}";

  private const string ClickWithNote =
    "{\"interact\": {\"at\": [0, 0, 0], \"with\": {\"stack\": \"setuptext:note\"}, \"keep\": true}}";

  private static SetupScene Build(string steps) =>
    SetupScene.Build(
      SetupFile.Parse(
        "{\"setup\": \"t\", \"description\": \"d\", \"mods\": [\"setuptext\"], \"steps\": ["
          + Place
          + ", "
          + steps
          + "], \"seconds\": 10, \"record\": {}}",
        "t.json"
      ),
      [
        Path.Combine(
          RepoPaths.Root,
          "tests",
          "ExpandedLib.Tests",
          "Setups",
          "Fixtures",
          "SetupText"
        ),
      ],
      null,
      w =>
        SetupTickOrderTests
          .RegisterTick(w, [])
          .RegisterClass("SetupTextBlock", typeof(SetupTextBlock))
          .RegisterClass("SetupTextItem", typeof(SetupTextItem))
    );

  private static string Refused(string steps) =>
    Assert.Throws<InvalidOperationException>(() => Build(steps)).Message;

  private static string Help(params string[] keys) =>
    "{\"expect\": {\"at\": [0, 0, 0], \"help\": ["
    + string.Join(", ", keys.Select(k => "{\"lang\": \"" + k + "\"}"))
    + "]}}";

  // Fails when rows are compared out of order or a hidden row counts (mutant: lists sorted before comparing).
  [Fact]
  public void Help_rows_match_in_order()
  {
    using SetupScene scene = Build(
      Help("setuptext:help-first", "setuptext:help-second")
    );

    string swapped = Refused(
      Help("setuptext:help-second", "setuptext:help-first")
    );
    string hidden = Refused(
      Help(
        "setuptext:help-first",
        "setuptext:help-second",
        "setuptext:help-hidden"
      )
    );

    Assert.NotNull(scene);
    Assert.Contains(
      "offers [setuptext:help-first, setuptext:help-second]",
      swapped
    );
    Assert.Contains("help-hidden", hidden);
  }

  // Fails when a refusal outlives the next step (mutant: the mark not taken before a step).
  [Fact]
  public void Refusal_from_the_last_step_only()
  {
    const string Refusal =
      "{\"expect\": {\"refusal\": {\"lang\": \"game:ingameerror-setuptext-emptyhand\"}}}";
    using SetupScene scene = Build(Click + ", " + Refusal + ", " + Refusal);

    string stale = Refused(Click + ", " + ClickWithNote + ", " + Refusal);
    string wrong = Refused(
      Click
        + ", {\"expect\": {\"refusal\": {\"lang\": \"game:ingameerror-setuptext-other\"}}}"
    );

    Assert.NotNull(scene);
    Assert.Contains("was not refused", stale);
    Assert.Contains("code setuptext-emptyhand", wrong);
  }

  // Fails when entries match out of order or the slot read is not the one named (mutants: order ignored, slot + 1).
  [Fact]
  public void Item_info_reads_the_held_stack()
  {
    const string Info =
      "{\"expect\": {\"slot\": 0, \"iteminfo\": [{\"lang\": \"setuptext:note-first\"}, {\"lang\": \"setuptext:note-second\"}]}}";
    using SetupScene scene = Build(ClickWithNote + ", " + Info);

    string order = Refused(
      ClickWithNote
        + ", {\"expect\": {\"held\": true, \"iteminfo\": [{\"lang\": \"setuptext:note-second\"}, {\"lang\": \"setuptext:note-first\"}]}}"
    );
    string other = Refused(Info.Replace("\"slot\": 0", "\"slot\": 1"));

    Assert.NotNull(scene);
    Assert.Contains("note-first", order);
    Assert.Contains("hotbar slot 1 is empty", other);
  }

  // Fails when a form takes both or neither of slot and held, or an entry besides lang.
  [Fact]
  public void The_text_forms_refuse_a_malformed_reading()
  {
    Assert.Contains(
      "takes one of \"slot\" and \"held\"",
      Refused("{\"expect\": {\"iteminfo\": [{\"lang\": \"a\"}]}}")
    );
    Assert.Contains(
      "unknown key",
      Refused("{\"expect\": {\"refusal\": {\"lang\": \"a\", \"args\": []}}}")
    );
    Assert.Contains("takes \"at\"", Refused("{\"expect\": {\"help\": []}}"));
  }
}
#endif
