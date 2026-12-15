using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>What <see cref="RawText.In"/> calls a raw code in text the player reads.</summary>
public class RawTextTests {
  // Fails when a wildcard, a domain code, an unfilled argument or a lang key reads clean, or a
  // sentence that holds a hyphenated word and a plain colon reads raw.
  [Theory]
  [InlineData("Rolled by iiex:forming-shear-*", "a wildcard")]
  [InlineData("Made at iiex:forming-shear", "a code with a domain")]
  [InlineData("Iron plate, hand, 3 s at rated speed", "a bare station word")]
  [InlineData("Needs {0} bars", "an unfilled argument")]
  [InlineData("Built with item-ingot-iron", "a lang key")]
  [InlineData("blockhelp-shear-use", "a lang key")]
  [PlantedDefect(typeof(RawText), nameof(RawText.In))]
  public void A_raw_code_is_found(string text, string why) {
    Assert.Contains(RawText.In(text), f => f.StartsWith(why));
  }

  // Fails when ordinary text is reported, or a second line hides behind a clean first one.
  [Fact]
  [PlantedDefect(typeof(RawText), nameof(RawText.In))]
  public void Plain_text_is_clean_and_each_line_is_judged() {
    Assert.Empty(RawText.In("Iron ingot, 2 x well-made: a cold-forged bar"));
    Assert.Empty(RawText.In(null));
    Assert.All(
      RawText.In("Iron ingot\nitemdesc-ingot-iron"),
      f => Assert.Contains("itemdesc-ingot-iron", f)
    );
    Assert.NotEmpty(RawText.In("Iron ingot\nitemdesc-ingot-iron"));
  }
}
