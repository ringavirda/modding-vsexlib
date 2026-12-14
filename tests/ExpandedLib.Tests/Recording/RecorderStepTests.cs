#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Recording;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins <see cref="RecorderSteps"/>: one case per step kind and the keys each writes. Fails when
/// <c>hit</c> is written without <c>control</c>.</summary>
public sealed class RecorderStepTests
{
  private static readonly RecorderPos Origin = new(100, 64, 200);
  private static readonly RecorderPos At = new(102, 63, 201);
  private static readonly string[] None = [];

  [Fact]
  public void Place_is_code_and_relative_at_without_by()
  {
    JObject step = RecorderSteps.Place(At, Origin, "iiex:anvil-iron");

    Assert.Equal(
      """{"place":{"code":"iiex:anvil-iron","at":[2,-1,1]}}""",
      step.ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Break_writes_with_and_sneak_only_when_present()
  {
    JObject plain = RecorderSteps.Break(At, Origin, null, false);
    JObject full = RecorderSteps.Break(
      At,
      Origin,
      new RecorderStack("game:axe-iron", 1, 20),
      true
    );

    Assert.Equal(
      """{"break":{"at":[2,-1,1]}}""",
      plain.ToString(Newtonsoft.Json.Formatting.None)
    );
    Assert.Equal(
      """{"break":{"at":[2,-1,1],"with":{"stack":"game:axe-iron"},"sneak":true}}""",
      full.ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Interact_writes_keys_face_seconds_control_and_hit_in_block_units()
  {
    JObject step = RecorderSteps.Interact(
      At,
      Origin,
      new RecorderStack("game:ingot-iron", 3, 20),
      ["sneak", "ctrl"],
      "n",
      1.23456,
      "lever",
      new RecorderHit(0.12345, 0.5, 0.9999)
    );

    Assert.Equal(
      """{"interact":{"at":[2,-1,1],"with":{"stack":"game:ingot-iron","count":3},"keys":["sneak","ctrl"],"face":"n","seconds":1.23,"control":"lever","hit":[0.123,0.5,1.0]}}""",
      step.ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Interact_hit_is_left_out_without_control()
  {
    JObject step = RecorderSteps.Interact(
      At,
      Origin,
      null,
      None,
      null,
      0,
      null,
      new RecorderHit(0.1, 0.2, 0.3)
    );

    Assert.Null(step["interact"]!["hit"]);
    Assert.Null(step["interact"]!["control"]);
  }

  [Fact]
  public void Interact_seconds_are_left_out_under_a_quarter_second()
  {
    JObject quick = RecorderSteps.Interact(
      At,
      Origin,
      null,
      None,
      null,
      0.24,
      null,
      null
    );
    JObject edge = RecorderSteps.Interact(
      At,
      Origin,
      null,
      None,
      null,
      0.25,
      null,
      null
    );

    Assert.Null(quick["interact"]!["seconds"]);
    Assert.Equal(0.25, (double)edge["interact"]!["seconds"]!);
  }

  [Fact]
  public void Use_writes_seconds_always_and_hit_in_sixteenths_with_control()
  {
    JObject step = RecorderSteps.Use(
      At,
      Origin,
      new RecorderStack("game:hammer-iron", 1, 0),
      ["ctrl"],
      "u",
      0.1,
      "box",
      new RecorderHit(0.5, 0.25, 1)
    );

    Assert.Equal(
      """{"use":{"at":[2,-1,1],"with":{"stack":"game:hammer-iron"},"keys":["ctrl"],"face":"u","seconds":0.1,"hit":[8,4,16]}}""",
      step.ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Use_hit_is_left_out_without_control()
  {
    JObject step = RecorderSteps.Use(
      At,
      Origin,
      null,
      None,
      null,
      2,
      null,
      new RecorderHit(0.5, 0.5, 0.5)
    );

    Assert.Null(step["use"]!["hit"]);
    Assert.Equal(2, (double)step["use"]!["seconds"]!);
  }

  [Fact]
  public void Held_temperature_is_cut_below_thirty_and_rounded_from_thirty()
  {
    JToken? Temperature(double degrees) =>
      RecorderSteps.Break(
        At,
        Origin,
        new RecorderStack("game:ingot-iron", 1, degrees),
        false
      )["break"]!["with"]!["temperature"]!;

    Assert.Null(Temperature(29.9));
    Assert.Equal(30, (int)Temperature(30)!);
    Assert.Equal(901, (int)Temperature(900.6)!);
  }

  [Fact]
  public void Select_writes_the_slot()
  {
    Assert.Equal(
      """{"select":{"slot":4}}""",
      RecorderSteps.Select(4).ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Face_letters_cover_the_six_facings_and_unknown_gives_null()
  {
    string?[] letters = new[]
    {
      "north",
      "east",
      "south",
      "west",
      "up",
      "down",
      "nowhere",
    }
      .Select(RecorderSteps.FaceLetter)
      .ToArray();

    Assert.Equal<string?>(["n", "e", "s", "w", "u", "d", null], letters);
  }
}
#endif
