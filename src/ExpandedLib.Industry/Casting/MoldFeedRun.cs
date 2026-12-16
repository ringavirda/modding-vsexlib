using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Casting;

/// <summary>Where the metal of a pour stands in the cuts of its spec and in its pieces, as pure functions of the units poured.</summary>
internal static class MoldFeedRun {
  /// <summary>Depth in voxels the metal runs at over the floor of a cut before it backs up, at most half the cut's own.</summary>
  internal const float StreamDepth = 0.25f;

  /// <summary>Depth in voxels under the rim at which the metal of a full cut stands, so the sand's edge still shows round around the surface.</summary>
  internal const float Freeboard = 0.25f;

  private const float Contact = 0.01f;

  /// <summary>The height the metal of a full cut stands at: <see cref="Freeboard"/> under <paramref name="top"/>, or half the cut's depth where that is less.</summary>
  internal static float Brim(float floor, float top) =>
    top - Math.Min(Freeboard, (top - floor) / 2f);

  /// <summary>The height the metal runs at over <paramref name="cut"/> before it backs up.</summary>
  internal static float StreamLevel(Cuboidf cut) =>
    cut.Y1 + Math.Min(StreamDepth, (cut.Y2 - cut.Y1) / 2f);

  /// <summary>The height of the metal in the fullest piece, in voxels: the cavity's floor with no metal, its brim once a piece is full, and from there up to the brim of the feeds' top while the pour's head fills.</summary>
  /// <param name="spec">The impressed pattern's spec.</param>
  /// <param name="pressed">Pieces bedded.</param>
  /// <param name="amount">Units of metal in the cavity.</param>
  /// <param name="fills">Units each pressed piece holds.</param>
  internal static float Level(
    MoldSpec spec,
    int pressed,
    int amount,
    IReadOnlyList<int> fills
  ) {
    Cuboidf cavity = spec.Cavity[0];
    int head = amount - pressed * spec.UnitsPerPiece;
    if (head > 0 && spec.Share > 0)
      return GameMath.Lerp(
        Brim(cavity.Y1, cavity.Y2),
        Brim(cavity.Y1, Top(spec)),
        Math.Min(1f, head / (float)spec.Share)
      );
    return PieceLevel(spec, fills.Count == 0 ? 0 : fills.Max());
  }

  /// <summary>The height of the metal in a piece holding <paramref name="units"/>, in voxels; a full piece stands at its brim.</summary>
  internal static float PieceLevel(MoldSpec spec, int units) {
    Cuboidf cavity = spec.Cavity[0];
    return GameMath.Lerp(
      cavity.Y1,
      Brim(cavity.Y1, cavity.Y2),
      GameMath.Clamp(units / (float)spec.UnitsPerPiece, 0f, 1f)
    );
  }

  /// <summary>The height a full pour stands at: the top of the highest feed, or of the cavity where that is higher or the spec has no feeds.</summary>
  internal static float Top(MoldSpec spec) =>
    spec
      .Feeds.SelectMany(f => f.Boxes)
      .Select(b => b.Y2)
      .Append(spec.Cavity[0].Y2)
      .Max();

  /// <summary>The height of the metal in each feed of <paramref name="spec"/>, in voxels.</summary>
  /// <param name="spec">The impressed pattern's spec.</param>
  /// <param name="pressed">Pieces bedded.</param>
  /// <param name="amount">Units of metal in the cavity.</param>
  /// <param name="tap">Which of the spec's taps the metal comes in at, from 0; one the spec has not is its first.</param>
  /// <returns>One height per feed in the spec's order, null for a dry one. The feeds on the way to a piece and its gates are
  /// wet once it holds metal, the others in turn from the tap while the first batch fills, a riser once the metal reaches
  /// its foot. All but the risers stand at one height, at least the highest stream between them, each held to the brim of its own top; a tap over a sprue does not lift the metal under it.</returns>
  internal static float?[] Levels(
    MoldSpec spec,
    int pressed,
    int amount,
    int tap
  ) {
    IReadOnlyList<MoldFeed> feeds = spec.Feeds;
    var levels = new float?[feeds.Count];
    if (amount <= 0 || pressed <= 0)
      return levels;

    IReadOnlyList<int[]> batches = SandStationLogic.FillBatches(
      spec.Fill,
      spec.Pieces,
      pressed
    );
    int[] fills = SandStationLogic.PieceFills(
      amount,
      spec.UnitsPerPiece,
      batches
    );
    float level = Level(spec, pressed, amount, fills);

    (int[] order, int[] from) = Run(feeds, tap);
    var wet = new HashSet<int>();
    foreach (int piece in batches.SelectMany(b => b).Where(p => fills[p] > 0))
      wet.UnionWith(PathTo(feeds, from, piece));

    HashSet<int> first =
    [
      .. batches[0].SelectMany(piece => PathTo(feeds, from, piece)),
    ];
    int[] rest =
    [
      .. order.Where(i =>
        !first.Contains(i)
        && feeds[i].Kind is not (MoldFeedKind.Gate or MoldFeedKind.Riser)
      ),
    ];
    float run =
      batches[0].Sum(p => fills[p])
      / (float)(batches[0].Length * spec.UnitsPerPiece);
    wet.UnionWith(rest.Where((_, k) => run * rest.Length >= k + 1));

    bool falls = feeds.Any(f => f.Kind == MoldFeedKind.Sprue);
    float Standing(bool tap) =>
      wet.Where(i => tap || !falls || feeds[i].Kind != MoldFeedKind.Tap)
        .SelectMany(i => feeds[i].Boxes)
        .Select(StreamLevel)
        .Append(level)
        .Max();
    for (int i = 0; i < feeds.Count; i++) {
      float top = feeds[i].Boxes.Max(b => b.Y2);
      if (wet.Contains(i))
        levels[i] = Math.Min(
          Standing(feeds[i].Kind == MoldFeedKind.Tap),
          Brim(feeds[i].Boxes.Min(b => b.Y1), top)
        );
      else if (
        feeds[i].Kind == MoldFeedKind.Riser
        && level > feeds[i].Boxes.Min(b => b.Y1)
      )
        levels[i] = Math.Min(level, Brim(feeds[i].Boxes.Min(b => b.Y1), top));
    }
    return levels;
  }

  /// <summary>The order the metal reaches the feeds from a tap, or from a sprue where the spec has no tap, and the feed each is reached from (-1 for the first and for one nothing leads to). Metal does not run on through a gate. A feed nothing leads to comes last; a riser is in neither.</summary>
  internal static (int[] Order, int[] From) Run(
    IReadOnlyList<MoldFeed> feeds,
    int tap
  ) {
    int[] from = [.. Enumerable.Repeat(-1, feeds.Count)];
    int[] inlets = Of(MoldFeedKind.Tap);
    if (inlets.Length == 0)
      inlets = Of(MoldFeedKind.Sprue);
    var order = new List<int>();
    if (inlets.Length > 0)
      order.Add(inlets[tap < inlets.Length ? tap : 0]);
    for (int k = 0; k < order.Count; k++) {
      if (feeds[order[k]].Kind == MoldFeedKind.Gate)
        continue;
      for (int i = 0; i < feeds.Count; i++) {
        if (
          feeds[i].Kind == MoldFeedKind.Riser
          || order.Contains(i)
          || !Touch(feeds[order[k]], feeds[i])
        )
          continue;
        from[i] = order[k];
        order.Add(i);
      }
    }
    order.AddRange(
      Enumerable
        .Range(0, feeds.Count)
        .Where(i => feeds[i].Kind != MoldFeedKind.Riser && !order.Contains(i))
        .ToArray()
    );
    return ([.. order], from);

    int[] Of(MoldFeedKind kind) =>
      [.. Enumerable.Range(0, feeds.Count).Where(i => feeds[i].Kind == kind)];
  }

  // The gates of a piece and every feed the metal passes on its way to them.
  private static IEnumerable<int> PathTo(
    IReadOnlyList<MoldFeed> feeds,
    int[] from,
    int piece
  ) {
    for (int gate = 0; gate < feeds.Count; gate++)
      if (feeds[gate].Into == piece + 1)
        for (int i = gate; i >= 0; i = from[i])
          yield return i;
  }

  private static bool Touch(MoldFeed a, MoldFeed b) =>
    a.Boxes.Any(p => b.Boxes.Any(q => Touch(p, q)));

  // Two cuts are open to each other across a face, not at an edge or a corner.
  private static bool Touch(Cuboidf a, Cuboidf b) {
    float x = Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1);
    float y = Math.Min(a.Y2, b.Y2) - Math.Max(a.Y1, b.Y1);
    float z = Math.Min(a.Z2, b.Z2) - Math.Max(a.Z1, b.Z1);
    int open =
      (x > Contact ? 1 : 0) + (y > Contact ? 1 : 0) + (z > Contact ? 1 : 0);
    return open >= 2 && x >= -Contact && y >= -Contact && z >= -Contact;
  }
}
