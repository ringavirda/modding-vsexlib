#if GAME_GE_1_22
using System;
using ExpandedLib.Bills;
using ExpandedLib.Checks;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The handbook bill names a station by the first collectible its code or pattern matches,
/// and leaves out a line that matches none.</summary>
[Collection("WorldState")]
public class HandbookBillTests : IDisposable
{
  private readonly TestWorld _world = new();

  public HandbookBillTests()
  {
    TestLang.Init();
    BillSources.ResetForWorld();
    BillSources.Register("exlib:grid", new GridBillSource());
    BillSources.Register("exlib:construction", new ConstructionBillSource());
    BillSources.Register("exlib:process", new ProcessBillSource());
    ExlibChecks.Produces("t", "t:burden", "the floor", "t:floor", "game:stick");
    _world.RegisterItem("t:burden");
    _world.RegisterItem("game:stick");
  }

  public void Dispose()
  {
    BillSources.ResetForWorld();
    ExlibChecks.ClearDeclarations();
  }

  private CollectibleObject Burden() =>
    _world.World.GetItem(new AssetLocation("t:burden"));

  // Fails when a station code that names no block is not reported as left out.
  [Fact]
  public void A_station_matching_nothing_is_dropped()
  {
    Assert.Equal(["t:floor"], HandbookBill.Dropped(_world.World, Burden()));
  }

  // Fails when a station text with no domain is looked up as a block and reported as left out.
  [Fact]
  public void A_source_text_with_no_block_is_not_dropped()
  {
    ExlibChecks.ClearDeclarations();
    ExlibChecks.Produces("t", "t:burden", "the floor");

    Assert.Empty(HandbookBill.Dropped(_world.World, Burden()));
  }

  // Fails when a station written as a wildcard is looked up as one block code, so a block it
  // matches is reported as left out.
  [Fact]
  public void A_station_wildcard_matching_a_block_is_kept()
  {
    _world.Register(TestBlocks.Configure(new Block(), "t:floor-oak", 6101));
    ExlibChecks.ClearDeclarations();
    ExlibChecks.Produces(
      "t",
      "t:burden",
      "the floor",
      "t:floor-*",
      "game:stick"
    );

    Assert.Empty(HandbookBill.Dropped(_world.World, Burden()));
  }

  // Fails when a station written as the game's @(...) form matches nothing, or is read as a code.
  [Fact]
  public void A_station_in_the_alternation_form_is_kept()
  {
    _world.Register(TestBlocks.Configure(new Block(), "t:floor-oak", 6101));
    ExlibChecks.ClearDeclarations();
    ExlibChecks.Produces(
      "t",
      "t:burden",
      "the floor",
      "t:@(floor-oak|floor-birch)",
      "game:stick"
    );

    Assert.Empty(HandbookBill.Dropped(_world.World, Burden()));
  }

  // Fails when a station written as an alternation of whole codes is read as one code.
  [Fact]
  public void A_station_in_the_whole_code_alternation_form_is_kept()
  {
    _world.Register(TestBlocks.Configure(new Block(), "t:floor-oak", 6101));
    ExlibChecks.ClearDeclarations();
    ExlibChecks.Produces(
      "t",
      "t:burden",
      "the floor",
      "@(t:floor-oak|t:floor-birch)",
      "game:stick"
    );

    Assert.Empty(HandbookBill.Dropped(_world.World, Burden()));
  }

  // Fails when a station whose alternation names no block of the world is kept.
  [Fact]
  public void An_alternation_matching_no_block_is_dropped()
  {
    _world.Register(TestBlocks.Configure(new Block(), "t:floor-oak", 6101));
    ExlibChecks.ClearDeclarations();
    ExlibChecks.Produces(
      "t",
      "t:burden",
      "the floor",
      "t:@(floor-pine|floor-birch)",
      "game:stick"
    );

    Assert.Equal(
      ["t:@(floor-pine|floor-birch)"],
      HandbookBill.Dropped(_world.World, Burden())
    );
  }
}
#endif
