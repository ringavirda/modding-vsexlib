#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>The <c>grade</c> key of a setup's stack and the <c>grade</c> of an <c>expect</c> slot reading, in
/// the harness (setups.md, Steps).</summary>
[Collection("Setups")]
public class SetupGradeStepTests
{
  private const string Rock =
    "{\"fill\": {\"code\": \"game:rock-granite\", \"from\": [0, 0, 0], \"to\": [0, 0, 0]}},";

  private static string Hold(string stack) =>
    "{\"interact\": {\"at\": [0, 0, 0], \"with\": "
    + stack
    + ", \"keep\": true, \"returns\": false}},";

  private static SetupScene Build(string steps) =>
    SetupScene.Build(
      SetupFile.Parse(
        "{\"setup\": \"t\", \"description\": \"d\", \"mods\": [\"setupgrade\"], \"steps\": ["
          + steps.TrimEnd(',')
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
          "SetupGrade"
        ),
      ],
      null,
      _ => { }
    );

  private static string Refused(string steps) =>
    Assert.Throws<InvalidOperationException>(() => Build(steps)).Message;

  // Fails when the stack spec ignores its grade key: the held ingot reads as grade 1.
  [Fact]
  public void Given_stack_carries_its_grade()
  {
    using SetupScene scene = Build(
      Rock
        + Hold("{\"stack\": \"game:ingot-iron\", \"grade\": 3}")
        + "{\"expect\": {\"slot\": 0, \"grade\": 3}}"
    );

    Assert.Equal(3, Grades.Of(scene.Player.StackInSlot(0)));
  }

  // Fails when an absent grade is read as any grade: a plain ingot passes an expect of grade 2.
  [Fact]
  public void Grade_expect_fails_on_a_plain_stack()
  {
    string message = Refused(
      Rock
        + Hold("{\"stack\": \"game:ingot-iron\"}")
        + "{\"expect\": {\"slot\": 0, \"grade\": 2}}"
    );

    Assert.Contains("reads grade 1, expected 2", message);
  }

  // Fails when a grade on an item off every ladder is dropped silently: the step then builds a plain stack.
  [Fact]
  public void A_grade_on_a_non_member_fails_the_step()
  {
    string message = Refused(
      Rock + Hold("{\"stack\": \"game:ingot-copper\", \"grade\": 2}")
    );

    Assert.Contains("has no grade 2 on its ladder", message);
  }

  private static string Craft(string with) =>
    "{\"craft\": {\"output\": \"setupgrade:plug\", \"with\": " + with + "}},";

  private static int PlugGrade(SetupScene scene) =>
    Grades.Of(
      Enumerable
        .Range(0, TestPlayer.HotbarSlots)
        .Select(scene.Player.StackInSlot)
        .Single(s => s?.Collectible.Code.ToString() == "setupgrade:plug")
    );

  // Fails when the craft step lays plain stacks for a graded pick: the plug comes out at grade 1.
  [Fact]
  public void Graded_inputs_give_the_lowest_grade()
  {
    using SetupScene scene = Build(
      Craft(
        "{\"A\": {\"code\": \"game:ingot-iron\", \"grade\": 3}, \"B\": {\"code\": \"game:ingot-iron\", \"grade\": 2}}"
      )
    );

    Assert.Equal(2, PlugGrade(scene));
  }

  // Fails when a pick with no grade is laid at another input's grade: the plug reads 3 instead of 1.
  [Fact]
  public void A_plain_pick_keeps_the_craft_at_grade_one()
  {
    using SetupScene scene = Build(
      Craft(
        "{\"A\": {\"code\": \"game:ingot-iron\", \"grade\": 3}, \"B\": \"game:ingot-iron\"}"
      )
    );

    Assert.Equal(1, PlugGrade(scene));
  }

  // Fails when a grade above the ladder's top is dropped silently: the craft then lays a plain stack.
  [Fact]
  public void A_craft_grade_off_the_ladder_fails_the_step()
  {
    string message = Refused(
      Craft("{\"A\": {\"code\": \"game:ingot-iron\", \"grade\": 4}}")
    );

    Assert.Contains("has no grade 4 on its ladder", message);
  }

  // Fails when the pick object takes a key it does not read: a misspelt "grad" lays a plain stack unseen.
  [Fact]
  public void A_pick_object_refuses_an_unknown_key()
  {
    Exception e = Assert.ThrowsAny<Exception>(() =>
      Build(Craft("{\"A\": {\"code\": \"game:ingot-iron\", \"grad\": 3}}"))
    );

    Assert.Contains("unknown key \"grad\"", e.Message);
  }

  // Fails when a grade below 1 is taken: grade 0 would clear the attribute as grade 1 does.
  [Fact]
  public void A_craft_grade_below_one_is_refused()
  {
    Exception e = Assert.ThrowsAny<Exception>(() =>
      Build(Craft("{\"A\": {\"code\": \"game:ingot-iron\", \"grade\": 0}}"))
    );

    Assert.Contains("at least 1", e.Message);
  }
}
#endif
