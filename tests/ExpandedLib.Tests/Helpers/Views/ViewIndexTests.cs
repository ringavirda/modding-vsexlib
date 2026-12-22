using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="ViewIndex"/> against the search over every game collectible that it stands for, on hand-made
/// blocks and on the whole vanilla game.</summary>
[Collection("ItemViews")]
public class ViewIndexTests {
  private static string Fixture =>
    Path.Combine(
      RepoPaths.Root,
      "tests",
      "ExpandedLib.Tests",
      "Helpers",
      "Views",
      "Fixtures",
      "viewsfixture"
    );

  private static TestWorld World => GameWorlds.Get([Fixture]);

  private static bool SameShape(AssetLocation game, AssetLocation mod) {
    if (game.Equals(mod))
      return true;
    if (game.Domain != mod.Domain || !game.Path.EndsWith('*'))
      return false;
    string prefix = game.Path[..^1];
    return mod.Path.StartsWith(prefix, StringComparison.Ordinal)
      && mod.Path.IndexOf('/', prefix.Length) < 0;
  }

  private static Block? Searched(IEnumerable<Block> blocks, CompositeShape s) =>
    blocks
      .Where(b =>
        b?.Code?.Domain == "game"
        && b.Shape?.Base != null
        && SameShape(b.Shape.Base, s.Base)
        && (s.SelectiveElements ?? []).SequenceEqual(
          b.Shape.SelectiveElements ?? []
        )
      )
      .OrderBy(b => b.Shape.Base.Equals(s.Base) ? 0 : 1)
      .ThenBy(b => b.Code.ToString(), StringComparer.Ordinal)
      .FirstOrDefault();

  private static Item? Searched(IEnumerable<Item> items, CompositeShape s) =>
    items
      .Where(i =>
        i?.Code?.Domain == "game"
        && i.Shape?.Base != null
        && i.Shape.Base.Equals(s.Base)
        && (s.SelectiveElements ?? []).SequenceEqual(
          i.Shape.SelectiveElements ?? []
        )
      )
      .OrderBy(i => i.Code.ToString(), StringComparer.Ordinal)
      .FirstOrDefault();

  private static CompositeShape Drawn(string at, params string[] keep) =>
    new() {
      Base = new AssetLocation(at),
      SelectiveElements = keep.Length == 0 ? null : keep,
    };

  private static Block Made(string code, string at, params string[] keep) =>
    new() { Code = new AssetLocation(code), Shape = Drawn(at, keep) };

  // Fails when a starred base outranks an exact one, when the star crosses a slash, when the lower code does not
  // replace the first seen, when a selection is ignored, and when a mod's own block is indexed.
  [Theory]
  [InlineData("game:block/stone/loose1", "", "game:exact")]
  [InlineData("game:block/stone/loose2", "", "game:a-star")]
  [InlineData("game:block/stone/loose/2", "", null)]
  [InlineData("other:block/stone/loose2", "", null)]
  [InlineData("game:block/stone/loose1", "top", "game:b-top")]
  [InlineData("game:block/stone/loose1", "top,base", null)]
  [InlineData("game:block/wood/plank", "", "game:plank-a")]
  [InlineData("game:block/wood/own", "", null)]
  public void The_index_picks_the_block_the_search_picks(
    string at,
    string keep,
    string? expected
  ) {
    List<Block> blocks =
    [
      null!,
      Made("game:z-star", "game:block/stone/lo*"),
      Made("game:a-star", "game:block/stone/loose*"),
      Made("game:exact", "game:block/stone/loose1"),
      Made("game:c-top", "game:block/stone/loose1", "top"),
      Made("game:b-top", "game:block/stone/loose1", "top"),
      Made("game:plank-b", "game:block/wood/plank"),
      Made("game:plank-a", "game:block/wood/plank"),
      Made("mod:own", "game:block/wood/own"),
    ];
    var api = Substitute.For<ICoreAPI>();
    api.World.Blocks.Returns(blocks);
    CompositeShape shape = Drawn(
      at,
      keep.Split(',', StringSplitOptions.RemoveEmptyEntries)
    );

    Block? found = new ViewIndex(api).GameBlock(shape);

    Assert.Equal(expected, found?.Code.ToString());
    Assert.Same(Searched(blocks, shape), found);
  }

  // Fails when the index leaves out a block or item, or keeps another of those that draw one shape. A shape of the
  // game that several draw is asked for as a mod's would be, and each numbered one of a starred base once.
  [Fact]
  public void Every_shape_of_the_game_and_the_mod_finds_what_the_search_finds() {
    var index = new ViewIndex(World.Api);
    List<Block> blocks = [.. World.World.Blocks.Where(b => b?.Code != null)];
    List<Item> items = [.. World.World.Items.Where(i => i?.Code != null)];
    static string Key(CompositeShape s) =>
      $"{s.Base}|{string.Join(',', s.SelectiveElements ?? [])}";
    List<CompositeShape> ofBlocks =
    [
      .. blocks
        .Where(b => b.Shape?.Base != null)
        .Select(b => b.Shape)
        .DistinctBy(Key),
    ];
    ofBlocks.AddRange([
      .. ofBlocks
        .Where(s => s.Base.Path.EndsWith('*'))
        .Select(s => Drawn($"{s.Base.Domain}:{s.Base.Path[..^1]}1")),
    ]);

    int found = 0;
    foreach (CompositeShape shape in ofBlocks) {
      Block? searched = Searched(blocks, shape);
      Assert.Same(searched, index.GameBlock(shape));
      found += searched == null ? 0 : 1;
    }
    foreach (
      CompositeShape shape in items
        .Where(i => i.Shape?.Base != null)
        .Select(i => i.Shape)
        .DistinctBy(Key)
    ) {
      Item? searched = Searched(items, shape);
      Assert.Same(searched, index.GameItem(shape));
      found += searched == null ? 0 : 1;
    }
    Assert.True(found > 500, $"only {found} shapes have a game collectible");
  }

  // Fails when a shape's drawn elements are kept without the selection, and when they are kept after the turn.
  [Fact]
  public void A_shape_read_once_boxes_each_selection_and_turn_as_one_read_each_time() {
    Item Turned(string code, float turn, params string[] keep) {
      CompositeShape shape = Drawn("game:item/nugget", keep);
      shape.rotateY = turn;
      return new Item { Code = new AssetLocation(code), Shape = shape };
    }
    Item[] items =
    [
      Turned("viewsfixture:whole", 0),
      Turned("viewsfixture:turned", 90),
      Turned("viewsfixture:part", 0, "origin/native2"),
      Turned("viewsfixture:partturned", 90, "origin/native2"),
    ];
    List<(Vec3d From, Vec3d To)> Boxes(ViewIndex? index) {
      CollectibleViews.ResetForWorld();
      return
      [
        .. items.Select(i =>
        {
          CollectibleViews.ViewBox box = CollectibleViews.BoxOf(
            World.Api,
            i,
            index
          )!;
          return (box.From, box.To);
        }),
      ];
    }
    var index = new ViewIndex(World.Api);

    List<(Vec3d From, Vec3d To)> kept = Boxes(index);

    Assert.Equal(Boxes(null), kept);
    Assert.Equal(4, kept.Distinct().Count());
    Assert.Equal(2, index.Drawn.Count);
  }
}
