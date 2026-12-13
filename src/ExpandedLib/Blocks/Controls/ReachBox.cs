#if GAME_GE_1_22
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>A box one cell serves over a free cell (a <see cref="CellReach"/>), in the serving cell's own
/// units: it lies in the reached cell, outside 0..1. The ray walk selects it and entities collide with it
/// where it stands, through the free cell; the serving cell's own walk step skips it. Available on 1.22
/// only.</summary>
public sealed class ReachBox : CuboidfWithId
{
  /// <summary>The reached cell from the serving cell, world frame; never (0, 0, 0). Shared, not to be
  /// changed.</summary>
  public Vec3i Reach { get; }

  /// <summary>A copy of <paramref name="box"/> carrying <paramref name="reach"/> and
  /// <paramref name="id"/>.</summary>
  /// <param name="box">The box in the serving cell's units.</param>
  /// <param name="reach">The reached cell from the serving cell, world frame.</param>
  /// <param name="id">The control id the box selects, or null for a body box.</param>
  public ReachBox(Cuboidf box, Vec3i reach, string? id)
    : base(box)
  {
    Reach = reach;
    Id = id;
  }
}
#endif
