using System.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="DescriptionText"/> over planted values and lang files.</summary>
public class DescriptionTextTests {
  // Fails when the sentence cap is 3.
  [Fact]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Rows))]
  public void Third_sentence_is_a_finding() {
    Assert.Empty(DescriptionText.Rows("A saddle. It carries the tool."));
    Assert.Equal(
      ["over 2 sentences"],
      DescriptionText.Rows("A saddle. It carries the tool. It slides.")
    );
  }

  // Fails when the length cap is raised above 200.
  [Fact]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Rows))]
  public void Over_two_hundred_characters_is_a_finding() {
    Assert.Empty(DescriptionText.Rows(new string('a', 200)));
    Assert.Equal(
      ["over 200 characters"],
      DescriptionText.Rows(new string('a', 201))
    );
  }

  // Fails when the person row is dropped.
  [Fact]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Rows))]
  public void You_is_a_finding() =>
    Assert.Equal(["person word"], DescriptionText.Rows("Something you carry"));

  // Fails when the lint word list is empty.
  [Theory]
  [InlineData("Cut to a 1.5 gauge")]
  [InlineData("Rolled in four passes")]
  [InlineData("Feeds the mill")]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Rows))]
  public void Gauge_in_a_description_is_a_finding(string value) =>
    Assert.Contains("names a gauge, pass or feed", DescriptionText.Rows(value));

  // Fails when the count rows are dropped, or a count not before those words is read.
  [Theory]
  [InlineData("Takes 12 steps", true)]
  [InlineData("Takes three strokes", true)]
  [InlineData("Takes a few steps", false)]
  [InlineData("A pair of 4 x 8 plates", false)]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Rows))]
  public void A_count_before_steps_is_a_finding(string value, bool named) =>
    Assert.Equal(
      named,
      DescriptionText.Rows(value).Contains("counts steps, strokes or passes")
    );

  // Fails when the names a caller passes are ignored, or are read as part of a longer word.
  [Fact]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Rows))]
  public void Passed_station_name_is_a_finding() {
    Assert.Equal(
      ["names station lathe"],
      DescriptionText.Rows("Turned on the Lathe", ["lathe"])
    );
    Assert.Empty(DescriptionText.Rows("Turned on the lathe"));
    Assert.Empty(DescriptionText.Rows("Slathered", ["lathe"]));
  }

  // Fails when Check reads keys other than itemdesc and blockdesc, or names no key.
  [Fact]
  [PlantedDefect(typeof(DescriptionText), nameof(DescriptionText.Check))]
  public void Check_reads_item_and_block_descriptions() {
    using var files = new PlantedFiles();
    files.Write(
      "lang/en.json",
      """
      {
        "itemdesc-a": "One. Two. Three.",
        "game:blockdesc-b": "Fine",
        "item-c": "One. Two. Three."
      }
      """
    );

    Assert.Equal(
      ["en: itemdesc-a: over 2 sentences"],
      DescriptionText.Check(files.Path("lang")).ToArray()
    );
  }
}
