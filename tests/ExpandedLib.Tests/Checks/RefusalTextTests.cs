using System.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="RefusalText"/> over planted values and lang files.</summary>
public class RefusalTextTests {
  private static string Padded(int length) => new('a', length);

  // Fails when the cap is 81 instead of 80: a value of 81 characters passes.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Over_eighty_is_a_finding() {
    Assert.Empty(RefusalText.Rows("en", Padded(80)));
    Assert.Equal(["over 80 characters"], RefusalText.Rows("en", Padded(81)));
  }

  // Fails when a placeholder counts for fewer than 8 characters or tags are counted.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void A_placeholder_counts_eight_and_a_tag_none() {
    Assert.Empty(RefusalText.Rows("en", Padded(72) + "{0}"));
    Assert.Equal(
      ["over 80 characters"],
      RefusalText.Rows("en", Padded(73) + "{0}")
    );
    Assert.Empty(RefusalText.Rows("en", "<i>" + Padded(80) + "</i>"));
  }

  // Fails when the sentence row is dropped.
  [Theory]
  [InlineData("Too cold. Reheat it")]
  [InlineData("Too cold.")]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Two_sentences_are_a_finding(string value) =>
    Assert.Equal(["not one sentence"], RefusalText.Rows("en", value));

  // Fails when the colon count is allowed to reach 2.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Second_colon_is_a_finding() {
    Assert.Empty(RefusalText.Rows("en", "Too deep a pass: set the gap to {0}"));
    Assert.Equal(
      ["second colon"],
      RefusalText.Rows("en", "Too deep: a pass: set the gap")
    );
  }

  // Fails when a placeholder's format colon is counted.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void A_format_colon_in_a_placeholder_is_not_a_colon() =>
    Assert.Empty(RefusalText.Rows("en", "Too deep: set the gap to {0:F1}"));

  // Fails when the hyphen row is dropped.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Hyphen_chain_is_a_finding() =>
    Assert.Equal(
      ["hyphen chain"],
      RefusalText.Rows("en", "Cannot connect - no valid orientation")
    );

  // Fails when the person row is dropped.
  [Theory]
  [InlineData("The part is no longer in your hand")]
  [InlineData("Not what you need")]
  [InlineData("I cannot fit it")]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Second_person_is_a_finding(string value) =>
    Assert.Equal(["person word"], RefusalText.Rows("en", value));

  // Fails when a word merely containing the person word is read as it.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void A_word_that_contains_you_is_clean() =>
    Assert.Empty(RefusalText.Rows("en", "Layout is young"));

  // Fails when the exclamation row is dropped.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Exclamation_is_a_finding() =>
    Assert.Equal(["exclamation mark"], RefusalText.Rows("en", "Too cold!"));

  // Fails when a key word outside <hk> is no longer found.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Key_word_outside_hk_is_a_finding() =>
    Assert.Equal(
      ["key word"],
      RefusalText.Rows("en", "Hold sneak to break it")
    );

  // Fails when the <hk> span is not stripped before the key words are read.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Key_word_inside_hk_is_clean() =>
    Assert.Empty(
      RefusalText.Rows("en", "Too hard: <hk>sneak</hk> to break it")
    );

  // Fails when the length cap is applied to ru.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Ru_has_no_length_cap() {
    Assert.Empty(RefusalText.Rows("ru", Padded(120)));
    Assert.Empty(RefusalText.Rows("uk", Padded(120)));
  }

  // Fails when ru and uk are not read for the stems and rows other than length.
  [Theory]
  [InlineData("ru", "Щёлкните по грани", "key word")]
  [InlineData("uk", "Утримуйте кнопку", "key word")]
  [InlineData("ru", "Слишком холодно. Нагрейте", "not one sentence")]
  [InlineData("uk", "Ваша заготовка зависла", "person word")]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Rows))]
  public void Ru_and_uk_take_every_row_but_length(
    string locale,
    string value,
    string row
  ) => Assert.Equal([row], RefusalText.Rows(locale, value));

  // Fails when Check reads keys other than ingameerror and placefailure, skips a locale, or
  // names the finding without its locale and key.
  [Fact]
  [PlantedDefect(typeof(RefusalText), nameof(RefusalText.Check))]
  public void Check_reads_refusal_keys_of_every_locale() {
    using var files = new PlantedFiles();
    files.Write(
      "lang/en.json",
      """
      {
        "ingameerror-a-ok": "Too cold",
        "game:placefailure-a-long": "Cannot connect - no valid orientation",
        "blockdesc-a": "Not one. Sentence!"
      }
      """
    );
    files.Write(
      "lang/ru.json",
      """{ "ingameerror-a-ok": "Слишком. Холодно" }"""
    );

    Assert.Equal(
      [
        "en: game:placefailure-a-long: hyphen chain",
        "ru: ingameerror-a-ok: not one sentence",
      ],
      RefusalText.Check(files.Path("lang")).ToArray()
    );
  }
}
