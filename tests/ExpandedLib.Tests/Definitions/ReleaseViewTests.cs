using System;
using System.Linq;
using ExpandedLib.Definitions;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A withheld block or item leaves <see cref="ExDefinitions.Blocks"/>,
/// <see cref="ExDefinitions.Items"/> and the injected assets, and is listed in
/// <see cref="ExDefinitions.Withheld"/>.</summary>
[Collection("ExDefinitions")]
public class ReleaseViewTests : IDisposable {
  private const string Domain = "relview";
  private readonly ReleaseScope _scope = new();

  public void Dispose() => _scope.Dispose();

  private static void Declare() =>
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);

  [Fact]
  public void A_withheld_block_and_item_leave_the_views_and_the_assets() {
    Declare();
    ExDefinitions.RegisterBlock(ExBlockDef.Create(Domain, "kept"));
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create(Domain, "held").Release("later")
    );
    ExDefinitions.RegisterItem(ExItemDef.Create(Domain, "keptitem"));
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "helditem").Release("later")
    );

    Assert.Equal(["kept"], ExDefinitions.Blocks.Select(d => d.Code));
    Assert.Equal(["keptitem"], ExDefinitions.Items.Select(d => d.Code));
    Assert.Equal(
      ["relview:blocktypes/held.json", "relview:itemtypes/helditem.json"],
      ExDefinitions.Withheld.Select(d => d.Location.ToString()).Order()
    );
    var origin = new ExDefinitionOrigin();
    Assert.Equal(
      ["relview:blocktypes/kept.json"],
      ExDefinitions.BuildBlockAssets(origin).Select(a => a.location.ToString())
    );
    Assert.Equal(
      ["relview:itemtypes/keptitem.json"],
      ExDefinitions.BuildItemAssets(origin).Select(a => a.location.ToString())
    );
  }

  [Fact]
  public void The_shipped_release_ships_a_def_of_that_release_and_one_with_none() {
    Declare();
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create(Domain, "early").Release("alpha")
    );
    ExDefinitions.RegisterBlock(ExBlockDef.Create(Domain, "bare"));

    Assert.Equal(2, ExDefinitions.Blocks.Count);
    Assert.Empty(ExDefinitions.Withheld);
  }

  [Fact]
  public void A_def_marked_after_it_registered_leaves_the_view() {
    Declare();
    ExBlockDef def = ExBlockDef.Create(Domain, "late");
    ExDefinitions.RegisterBlock(def);
    Assert.Single(ExDefinitions.Blocks);

    def.Release("later");

    Assert.Empty(ExDefinitions.Blocks);
    Assert.Single(ExDefinitions.Withheld);
  }

  [Fact]
  public void Declaring_after_registering_changes_the_view() {
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create(Domain, "held").Release("later")
    );
    Assert.Single(ExDefinitions.Blocks);

    Declare();

    Assert.Empty(ExDefinitions.Blocks);
  }
}
