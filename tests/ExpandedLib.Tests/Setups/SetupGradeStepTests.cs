#if GAME_GE_1_22
using System;
using System.IO;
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
}
#endif
