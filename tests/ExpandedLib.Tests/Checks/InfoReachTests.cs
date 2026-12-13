using System.Collections.Generic;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="InfoReach"/> over planted goldens.</summary>
public class InfoReachTests {
  private static IReadOnlyList<string> Run(
    IReadOnlyDictionary<string, IReadOnlyList<string>> declared
  ) {
    using var files = new PlantedFiles();
    files.Write(
      "g/a.json",
      """{ "test:lathe-north": ["test:cutting"], "test:shear": ["test:idle"] }"""
    );
    files.Write("g/b.json", """{ "test:lathe-east": ["test:stalled"] }""");
    return InfoReach.Check(files.Path("g"), declared);
  }

  // Fails when the keys are unioned over every block code, or a key held by none is passed.
  [Fact]
  [PlantedDefect(typeof(InfoReach), nameof(InfoReach.Check))]
  public void Declared_key_no_golden_shows_is_a_finding() {
    Assert.Equal(
      ["test:shear declares test:cutting: no setup shows it"],
      Run(
        new Dictionary<string, IReadOnlyList<string>> {
          ["test:shear"] = ["test:idle", "test:cutting"],
        }
      )
    );
  }

  // Fails when a wildcard code stops matching its variants, or goldens of several setups are not joined.
  [Fact]
  [PlantedDefect(typeof(InfoReach), nameof(InfoReach.Check))]
  public void A_wildcard_code_is_held_by_the_keys_of_every_variant_in_every_golden() =>
    Assert.Empty(
      Run(
        new Dictionary<string, IReadOnlyList<string>> {
          ["test:lathe-*"] = ["test:cutting", "test:stalled"],
        }
      )
    );
}
