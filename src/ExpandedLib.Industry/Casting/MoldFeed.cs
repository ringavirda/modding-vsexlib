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

  /// <summary>The upright a closed pour's metal falls down from the tap.</summary>
  Sprue,

  /// <summary>An upright over a closed piece, which fills as the metal rises in it.</summary>
  Riser,
}

/// <summary>One cut in a filling's sand that metal stands in beside the pieces, from the <c>Metal</c> group of its shape. It holds no units.</summary>
/// <param name="Kind">What the cut is.</param>
/// <param name="Boxes">The cut in voxels of the filling's north frame, from its sand floor to the sand's top or, under a cope, its roof.</param>
/// <param name="Into">The piece a gate enters, counted from 1 in pressing order; 0 for every other kind.</param>
public sealed record MoldFeed(MoldFeedKind Kind, Cuboidf[] Boxes, int Into = 0);
