using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="TooltipWidth"/> against the rows of the reference measurement (Pillow on arial.ttf at 16 px, the column of
/// the game's info box) for ten tooltips in en, ru and uk, four of them the kind whose row count changes without kerning.</summary>
public class TooltipWidthTests {
  public static IEnumerable<object[]> Cases() =>
    JArray
      .Parse(
        File.ReadAllText(
          Path.Combine(
            AppContext.BaseDirectory,
            "Checks",
            "Fixtures",
            "tooltip-rows.json"
          )
        )
      )
      .Select(c => new object[] { (string)c["locale"]!, (string)c["code"]! });

  private static JToken Case(string locale, string code) =>
    JArray
      .Parse(
        File.ReadAllText(
          Path.Combine(
            AppContext.BaseDirectory,
            "Checks",
            "Fixtures",
            "tooltip-rows.json"
          )
        )
      )
      .Single(c =>
        (string)c["locale"]! == locale && (string)c["code"]! == code
      );

  // Fails when a letter's advance, a pair's kerning or the column's formula is off by enough to move a break.
  [Theory]
  [MemberData(nameof(Cases))]
  [PlantedDefect(typeof(TooltipWidth), nameof(TooltipWidth.Rows))]
  public void Rows_match_the_reference_measurement(string locale, string code) {
    JToken fixture = Case(locale, code);
    foreach (string scale in new[] { "1", "1.5", "2" }) {
      string[] expected = [.. fixture["rows"]![scale]!.Select(r => (string)r!)];

      IReadOnlyList<string> rows = TooltipWidth.Rows(
        (string)fixture["info"]!,
        TooltipWidth.Column(
          double.Parse(scale, System.Globalization.CultureInfo.InvariantCulture)
        )
      );

      Assert.Equal(expected, rows);
    }
  }

  // Fails when tags count toward the width or a word wider than the column is split.
  [Fact]
  [PlantedDefect(typeof(TooltipWidth), nameof(TooltipWidth.Advance))]
  public void Tags_have_no_width() {
    Assert.Equal(
      TooltipWidth.Advance("Used for"),
      TooltipWidth.Advance("<i>Used</i> for")
    );
    Assert.Equal(["Unbreakable"], TooltipWidth.Rows("Unbreakable", 10));
  }

  // Fails when the column stops narrowing with the scale.
  [Fact]
  public void The_column_narrows_as_the_scale_rises() {
    Assert.Equal(288.2, TooltipWidth.Column(1), 1);
    Assert.Equal(249.8, TooltipWidth.Column(1.5), 1);
    Assert.Equal(211.4, TooltipWidth.Column(2), 1);
  }
}
