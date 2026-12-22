#if GAME_GE_1_22
using System;
using System.IO;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests.Setups;

public sealed class SetupLiveTagTests : IDisposable
{
  private readonly string _folder = Directory
    .CreateTempSubdirectory("livetags")
    .FullName;

  public void Dispose() => Directory.Delete(_folder, true);

  private void Write(string name, string keys, string step) =>
    File.WriteAllText(
      Path.Combine(_folder, name + ".json"),
      $$"""
      {
        "setup": "{{name}}", {{keys}}
        "description": "one stone",
        "mods": [],
        "steps": [{ "place": { "code": "game:stone", "at": [0, 0, 0] } }, {{step}}],
        "seconds": 10,
        "record": {}
      }
      """
    );

  // Fails when an untagged live-only file passes, when a tagged one is found, or when one the
  // harness runs is found.
  [Fact]
  public void Only_the_untagged_live_only_file_is_found()
  {
    const string Break = """{ "break": { "at": [0, 0, 0] } }""";
    Write("untagged", "", Break);
    Write("tagged", "\"live\": \"player break\",", Break);
    Write("harness", "", """{ "wait": { "seconds": 1 } }""");

    Assert.Equal(
      "untagged.json: the harness skips it (live only: break); add the key \"live\" with one of "
        + "\"player break\", \"reload\", \"engine order\", \"playthrough\".",
      Assert.Single(SetupLiveTags.Untagged(_folder))
    );
  }

  [Theory]
  [InlineData("setups")]
  [InlineData("setups/parity")]
  public void Every_live_only_setup_says_why_it_runs_live(string folder) =>
    Assert.Empty(
      SetupLiveTags.Untagged(
        Path.Combine(RepoPaths.Root, "tests", "live", folder)
      )
    );
}
#endif
