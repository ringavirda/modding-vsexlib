using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Casting;

/// <summary>What a cut in the sand is to the metal running through it.</summary>
public enum MoldFeedKind {
  /// <summary>The cup a canal pours into. The first of a spec is the station's first launder face's, the second the next face's.</summary>
  Tap,

  /// <summary>A channel along the sand: the main runner, a header, a branch, a spur or a lead.</summary>
  Runner,

  /// <summary>The mouth of a runner at one piece.</summary>
  Gate,

  /// <summary>The upright a closed pour's metal falls down from the pouring box.</summary>
  Sprue,

  /// <summary>An upright over a closed piece, which fills as the metal rises in it.</summary>
  Riser,
}

/// <summary>One cut in a filling's sand that metal stands in beside the pieces, from a station entry's <c>feeds</c>. It holds no units.</summary>
/// <param name="Kind">What the cut is.</param>
/// <param name="Boxes">The cut in voxels of the filling's north frame, from its sand floor to the sand's top or, under a cope, its roof.</param>
/// <param name="Into">The piece a gate enters, counted from 1 in pressing order; 0 for every other kind.</param>
public sealed record MoldFeed(MoldFeedKind Kind, Cuboidf[] Boxes, int Into = 0) {
  /// <summary>Parses a <c>feeds</c> array: each entry a <c>kind</c> (<c>tap</c>, <c>runner</c>, <c>gate</c>, <c>sprue</c>, <c>riser</c> or <c>head</c>), <c>boxes</c> of six numbers <c>[x1, y1, z1, x2, y2, z2]</c> and, on a gate, the piece it runs <c>into</c>. A <c>head</c> is left out: the metal of its piece is drawn up to the sand's top.</summary>
  internal static bool TryParseAll(
    JsonObject node,
    int pieces,
    out IReadOnlyList<MoldFeed> feeds,
    out string? error
  ) {
    var parsed = new List<MoldFeed>();
    feeds = parsed;
    error = null;
    foreach (JsonObject entry in node.AsArray() ?? []) {
      string kindStr = entry["kind"].AsString("");
      MoldFeedKind? kind = kindStr switch {
        "tap" => MoldFeedKind.Tap,
        "runner" => MoldFeedKind.Runner,
        "gate" => MoldFeedKind.Gate,
        "sprue" => MoldFeedKind.Sprue,
        "riser" => MoldFeedKind.Riser,
        _ => null,
      };
      if (kindStr == "head")
        continue;
      if (kind is not { } known) {
        error =
          $"invalid feed kind '{kindStr}' (expected 'tap', 'runner', 'gate', 'sprue', 'riser' or 'head')";
        return false;
      }

      float[][] boxes =
      [
        .. (entry["boxes"].AsArray() ?? []).Select(b => b.AsArray<float>([])),
      ];
      if (
        boxes.Length == 0
        || boxes.Any(b =>
          b.Length != 6 || b[3] <= b[0] || b[4] <= b[1] || b[5] <= b[2]
        )
      ) {
        error =
          $"a '{kindStr}' feed needs boxes of x1, y1, z1, x2, y2, z2 (x1<x2, y1<y2, z1<z2)";
        return false;
      }

      int into = known == MoldFeedKind.Gate ? entry["into"].AsInt(0) : 0;
      if (known == MoldFeedKind.Gate && (into < 1 || into > pieces)) {
        error = $"a gate runs into piece {into} of {pieces}";
        return false;
      }
      parsed.Add(
        new MoldFeed(
          known,
          [
            .. boxes.Select(b => new Cuboidf(
              b[0],
              b[1],
              b[2],
              b[3],
              b[4],
              b[5]
            )),
          ],
          into
        )
      );
    }
    return true;
  }
}
