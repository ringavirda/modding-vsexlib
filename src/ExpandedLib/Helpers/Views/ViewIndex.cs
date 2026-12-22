using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Helpers;

/// <summary>What one run over a world's collectibles looks up for each of them: the game's items and blocks by the
/// shape they draw, and the drawn elements of the shapes read so far. Each part is read from the world at its first use
/// and does not follow a later change, so an index lives no longer than the run it is made for. Not thread-safe.</summary>
/// <param name="api">The api of the side whose world is loaded.</param>
internal sealed class ViewIndex(ICoreAPI api) {
  /// <summary>The drawn elements of each shape <see cref="CollectibleViews"/> has read, before the composite shape's
  /// own turn, by its base and selective elements; a shape that did not load is absent.</summary>
  internal Dictionary<string, List<CollectibleViews.Element>> Drawn { get; } =
  [];

  private Dictionary<AssetLocation, List<Item>>? _items;
  private Dictionary<AssetLocation, List<Block>>? _blocks;

  // The bases of _blocks that end in *.
  private List<AssetLocation> _starred = [];

  /// <summary>The game item drawn from exactly <paramref name="shape"/>'s base and selective elements, the first by
  /// ordinal code; null when there is none.</summary>
  internal Item? GameItem(CompositeShape shape) {
    _items ??= ByBase(api.World.Items);
    return Find(_items, shape.Base, shape);
  }

  /// <summary>The game block drawn from <paramref name="shape"/>'s base and selective elements: one of the exact base
  /// before one whose base ends in * and covers it, then the first by ordinal code; null when there is none.</summary>
  internal Block? GameBlock(CompositeShape shape) {
    if (_blocks == null) {
      _blocks = ByBase(api.World.Blocks);
      _starred = [.. _blocks.Keys.Where(b => b.Path.EndsWith('*'))];
    }
    return Find(_blocks, shape.Base, shape)
      ?? _starred
        .Where(b => Covers(b, shape.Base))
        .Select(b => Find(_blocks, b, shape))
        .OfType<Block>()
        .MinBy(b => b.Code.ToString(), StringComparer.Ordinal);
  }

  // The game's collectibles by shape base, one for each selection of elements: the first by ordinal code.
  private static Dictionary<AssetLocation, List<T>> ByBase<T>(
    IEnumerable<T> all
  )
    where T : CollectibleObject {
    Dictionary<AssetLocation, List<T>> byBase = [];
    foreach (T c in all) {
      if (
        c?.Code?.Domain != "game"
        || ShapeOf(c) is not { Base: { } shapeBase } shape
      )
        continue;
      if (!byBase.TryGetValue(shapeBase, out List<T>? drawing))
        byBase[shapeBase] = drawing = [];
      int same = drawing.FindIndex(d => SameElements(ShapeOf(d)!, shape));
      if (same < 0)
        drawing.Add(c);
      else if (
        string.CompareOrdinal(c.Code.ToString(), drawing[same].Code.ToString())
        < 0
      )
        drawing[same] = c;
    }
    return byBase;
  }

  private static T? Find<T>(
    Dictionary<AssetLocation, List<T>> byBase,
    AssetLocation shapeBase,
    CompositeShape shape
  )
    where T : CollectibleObject =>
    byBase.TryGetValue(shapeBase, out List<T>? drawing)
      ? drawing.Find(d => SameElements(ShapeOf(d)!, shape))
      : null;

  private static CompositeShape? ShapeOf(CollectibleObject c) =>
    c is Block block ? block.Shape : ((Item)c).Shape;

  private static bool SameElements(CompositeShape a, CompositeShape b) =>
    (a.SelectiveElements ?? []).SequenceEqual(b.SelectiveElements ?? []);

  // A game base ending in * covers a mod base in its directory that starts with the text before the star.
  private static bool Covers(AssetLocation starred, AssetLocation mod) {
    if (starred.Domain != mod.Domain)
      return false;
    string prefix = starred.Path[..^1];
    return mod.Path.StartsWith(prefix, StringComparison.Ordinal)
      && mod.Path.IndexOf('/', prefix.Length) < 0;
  }
}
