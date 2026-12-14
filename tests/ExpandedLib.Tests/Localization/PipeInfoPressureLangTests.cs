using System.IO;
using System.Text.Json;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The live pressure readout is gauge (0 = ambient), so its line carries the gauge mark.</summary>
public class PipeInfoPressureLangTests {
  // Fails when a language drops the gauge mark after the figure.
  [Theory]
  [InlineData("en", "(g)")]
  [InlineData("ru", "(изб)")]
  [InlineData("uk", "(н)")]
  public void The_pressure_line_carries_the_gauge_mark(
    string language,
    string mark
  ) {
    string path = Path.Combine(
      RepoPaths.Assets("exlib"),
      "lang",
      language + ".json"
    );
    using var doc = JsonDocument.Parse(File.ReadAllText(path));
    string line = doc
      .RootElement.GetProperty("pipe-info-pressure")
      .GetString()!;

    Assert.EndsWith("{0}" + mark, line);
  }
}
