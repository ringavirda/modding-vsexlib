using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using Vintagestory.API.Common;
using Xunit;

[assembly: ExReleasePages("later", "relpage-attr")]

namespace ExpandedLib.Tests;

/// <summary>A handbook descriptor of a release the domain does not ship is dropped from the asset
/// manager's assets; a shipped release's, and an unmarked one, stay.</summary>
[Collection("ExDefinitions")]
public class ReleasePageTests : IDisposable {
  private const string Domain = "relpage";
  private readonly ReleaseScope _scope = new();

  public void Dispose() => _scope.Dispose();

  private static Dictionary<AssetLocation, IAsset> Assets(params string[] names) {
    var all = new Dictionary<AssetLocation, IAsset>();
    foreach (string name in names)
      all[new AssetLocation(Domain, "config/handbook/" + name + ".json")] =
        null!;
    return all;
  }

  [Fact]
  public void A_withheld_descriptor_is_dropped_and_a_shipped_and_an_unmarked_one_stay() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExReleases.MarkPages(Domain, "later", ["steam"]);
    ExReleases.MarkPages(Domain, "alpha", ["early"]);
    var all = Assets("steam", "early", "free");

    int dropped = ExReleaseAssetsModSystem.Drop(all);

    Assert.Equal(1, dropped);
    Assert.Equal(
      ["config/handbook/early.json", "config/handbook/free.json"],
      all.Keys.Select(k => k.Path).Order()
    );
  }

  [Fact]
  public void The_assembly_attribute_marks_the_pages_of_the_registering_domain() {
    ExReleases.DeclareFrom(typeof(ReleasePageTests).Assembly, Domain);
    var all = Assets("relpage-attr");

    Assert.Equal(1, ExReleaseAssetsModSystem.Drop(all));
  }

  [Fact]
  public void Nothing_is_dropped_when_the_release_ships_everything() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExReleases.MarkPages(Domain, "later", ["steam"]);
    ExReleases.Override = "*";
    var all = Assets("steam");

    Assert.Equal(0, ExReleaseAssetsModSystem.Drop(all));
    Assert.Single(all);
  }
}
