using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The game series this repository builds and tests are 1.22 and 1.21: <c>exmod.json</c>
/// lists no other, no target framework or CI row names 1.20's net7.0.</summary>
public class GameSeriesTests {
  private static string Read(params string[] path) =>
    File.ReadAllText(Path.Combine([RepoPaths.Root, .. path]));

  // Fails when exmod.json's series names 1.20 or drops 1.21.
  [Fact]
  public void The_manifest_lists_series_1_22_and_1_21_only() {
    using JsonDocument doc = JsonDocument.Parse(Read("exmod.json"));
    var series = doc
      .RootElement.GetProperty("series")
      .EnumerateArray()
      .Select(s => s.GetString())
      .ToArray();
    Assert.Equal(["1.22", "1.21"], series);
  }

  // Fails when a target-framework list or the legacy CI matrix names net7.0 or 1.20.
  [Theory]
  [InlineData("Directory.Build.props")]
  [InlineData("build/ExpandedLib.props")]
  [InlineData(".github/workflows/tests-legacy.yml")]
  public void No_build_or_ci_file_names_the_1_20_target(string file) {
    string text = Read(file.Split('/'));
    Assert.DoesNotMatch(new Regex(@"net7\.0|\b7\.0\.x|""1\.20(\.0)?"""), text);
  }
}
