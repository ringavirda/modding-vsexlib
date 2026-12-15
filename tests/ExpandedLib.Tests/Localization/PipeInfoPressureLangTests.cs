using System.IO;
using System.Text.Json;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The live pressure readout is absolute (1 atm = ambient), so its line carries no gauge mark.</summary>
public class PipeInfoPressureLangTests {
  // Fails when a language re-adds a gauge mark such as "(g)" after the figure.
  [Theory]
  [InlineData("en")]
  [InlineData("ru")]
  [InlineData("uk")]
  public void The_pressure_line_carries_no_gauge_mark(string language) {
    string path = Path.Combine(
      RepoPaths.Assets("exlib"),
      "lang",
      language + ".json"
    );
    using var doc = JsonDocument.Parse(File.ReadAllText(path));
    string line = doc
      .RootElement.GetProperty("pipe-info-pressure")
      .GetString()!;

    Assert.EndsWith("{0}", line);
  }
}
