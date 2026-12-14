using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

[assembly: ExReleaseAssets("later", "relasset-attr.json")]

namespace ExpandedLib.Tests;

/// <summary>An asset file of a release the domain does not ship is dropped from the asset
/// manager's assets before the patch loader reads them; a shipped release's, and an unmarked one,
/// stay.</summary>
[Collection("ExDefinitions")]
public class ReleaseAssetTests : IDisposable {
  private const string Domain = "relasset";
  private const string PatchDomain = "fxsource";
  private readonly ReleaseScope _scope = new();

  public void Dispose() {
    ExReleases.MarkAssets(PatchDomain, "later");
    _scope.Dispose();
  }

  private static string Fixture(string name) =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Harness",
      "Fixtures",
      name
    );

  private static Dictionary<AssetLocation, IAsset> Assets(params string[] paths) {
    var all = new Dictionary<AssetLocation, IAsset>();
    foreach (string path in paths)
      all[new AssetLocation(Domain, path)] = null!;
    return all;
  }

  private static bool HasKind(TestWorld world) =>
    world.World.GetBlock(new AssetLocation("fxtarget:thing-c")) != null;

  // Fails when WithheldAssets stops asking IsWithheld (the shipped release's file goes too).
  [Fact]
  public void A_withheld_asset_is_dropped_and_a_shipped_and_an_unmarked_one_stay() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExReleases.MarkAssets(Domain, "later", "patches/vanilla/late.json");
    ExReleases.MarkAssets(Domain, "alpha", "patches/vanilla/early.json");
    var all = Assets(
      "patches/vanilla/late.json",
      "patches/vanilla/early.json",
      "patches/vanilla/free.json"
    );

    int dropped = ExReleaseAssetsModSystem.Drop(all);

    Assert.Equal(1, dropped);
    Assert.Equal(
      ["patches/vanilla/early.json", "patches/vanilla/free.json"],
      all.Keys.Select(k => k.Path).Order()
    );
  }

  // Fails when DeclareFrom stops reading ExReleaseAssetsAttribute.
  [Fact]
  public void The_assembly_attribute_marks_the_assets_of_the_registering_domain() {
    ExReleases.DeclareFrom(typeof(ReleaseAssetTests).Assembly, Domain);
    var all = Assets("relasset-attr.json");

    Assert.Equal(1, ExReleaseAssetsModSystem.Drop(all));
  }

  // Fails when MarkAssets appends a second marking of one release instead of replacing the first.
  [Fact]
  public void A_second_marking_of_a_release_replaces_the_first() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExReleases.MarkAssets(Domain, "later", "a.json");
    ExReleases.MarkAssets(Domain, "later", "b.json");
    var all = Assets("a.json", "b.json");

    Assert.Equal(1, ExReleaseAssetsModSystem.Drop(all));
    Assert.Equal(["a.json"], all.Keys.Select(k => k.Path));
  }

  // Fails when ShippedRelease stops reading the override.
  [Fact]
  public void Nothing_is_dropped_when_the_release_ships_everything() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExReleases.MarkAssets(Domain, "later", "a.json");
    ExReleases.Override = "*";
    var all = Assets("a.json");

    Assert.Equal(0, ExReleaseAssetsModSystem.Drop(all));
    Assert.Single(all);
  }

  // Fails when ExecuteOrder reaches the patch loader's 0.05.
  [Fact]
  public void The_mod_system_runs_before_the_patch_loader_on_both_sides() {
    var system = new ExReleaseAssetsModSystem();

    Assert.True(system.ExecuteOrder() < 0.05);
    Assert.True(system.ShouldLoad(EnumAppSide.Server));
    Assert.True(system.ShouldLoad(EnumAppSide.Client));
  }

  // Fails when AssetsLoaded drops without logging the count.
  [Fact]
  public void AssetsLoaded_logs_one_notification_with_the_count() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExReleases.MarkAssets(Domain, "later", "a.json", "b.json");
    var api = Substitute.For<ICoreAPI>();
    var all = Assets("a.json", "b.json", "c.json");
    api.Assets.AllAssets.Returns(all);

    new ExReleaseAssetsModSystem().AssetsLoaded(api);

    api.Logger.Received(1).Notification(Arg.Any<string>(), 2);
    Assert.Single(all);
  }

  // Fails when the shipped load leaves the patch file in the manager: fxsource's patch applies and
  // fxtarget:thing gains its kind c.
  [Fact]
  public void LoadAsShipped_leaves_out_the_effect_of_a_withheld_patch() {
    ExReleases.Declare(PatchDomain, "alpha", ["alpha", "later"]);
    ExReleases.MarkAssets(PatchDomain, "later", "patches/kinds.json");
    ExReleases.Override = "*";
    string[] mods = [Fixture("PatchTarget"), Fixture("PatchSource")];
    using var shipped = new TestWorld();
    using var all = new TestWorld();

    shipped.LoadAsShipped(mods);
    all.LoadAssets(mods);

    Assert.False(HasKind(shipped));
    Assert.True(HasKind(all));
  }

  // Fails when LoadAsShipped leaves EXLIB_RELEASE in force for the load (the declaration is
  // overridden and the patch applies) or does not restore it after.
  [Fact]
  public void LoadAsShipped_clears_the_environment_release_for_the_load_and_restores_it() {
    ExReleases.Declare(PatchDomain, "alpha", ["alpha", "later"]);
    ExReleases.MarkAssets(PatchDomain, "later", "patches/kinds.json");
    ExReleases.Env = "all";
    using var world = new TestWorld();

    world.LoadAsShipped([Fixture("PatchTarget"), Fixture("PatchSource")]);

    Assert.False(HasKind(world));
    Assert.Equal("all", ExReleases.Env);
  }
}
