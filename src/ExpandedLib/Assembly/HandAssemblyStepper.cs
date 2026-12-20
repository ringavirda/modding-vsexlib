using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Assembling;

/// <summary>Which of the offered placements the client shows: a click steps to the next, a recompute keeps the shown one while it is still offered, and an empty offer keeps it for the next offer. Used from one thread.</summary>
internal sealed class HandAssemblyStepper {
  private string _target = "";
  private IReadOnlyList<string> _offered = [];
  private int _index;
  private string? _last;

  /// <summary>How many placements are offered.</summary>
  public int Count => _offered.Count;

  /// <summary>The shown placement's position in the list, from 0.</summary>
  public int Index => _index;

  /// <summary>The code of the shown placement; null when none is offered.</summary>
  public string? Shown => _index < _offered.Count ? _offered[_index] : null;

  /// <summary>Takes a recompute of the offered placements: the shown placement stays while it is offered, else at a different <paramref name="target"/> <paramref name="carried"/> is shown when it is offered, else the first.</summary>
  /// <param name="target">Names the cell and face aimed.</param>
  /// <param name="offered">The codes of the placements now offered, in order.</param>
  /// <param name="carried">The code that stands for the shown placement at a different target, as <see cref="Carried"/> gives it; null for none.</param>
  public void Retarget(
    string target,
    IReadOnlyList<string> offered,
    string? carried = null
  ) {
    string? shown = Shown ?? _last;
    List<string> codes = [.. offered];
    int at = shown == null ? -1 : codes.IndexOf(shown);
    if (at < 0 && target != _target && carried != null)
      at = codes.IndexOf(carried);
    _target = target;
    _offered = offered;
    _index = at < 0 ? 0 : at;
    _last = Shown ?? shown;
  }

  /// <summary>Drops the placement an empty offer kept, so the next offer starts at its first.</summary>
  public void Forget() => _last = null;

  /// <summary>Moves to the next placement, wrapping after the last.</summary>
  /// <returns>The code now shown; null when none is offered.</returns>
  public string? Step() {
    if (_offered.Count == 0)
      return null;
    _index = (_index + 1) % _offered.Count;
    return Shown;
  }

  /// <summary>The offered placement that stands to the run at <paramref name="to"/> as <paramref name="shown"/> stood to it at <paramref name="from"/>: the variant of the same part and turn whose arms are <paramref name="shown"/>'s turned the way that takes <paramref name="from"/> onto <paramref name="to"/>.</summary>
  /// <param name="shown">The placement shown at the last aim.</param>
  /// <param name="from">The anchor face of the last aim.</param>
  /// <param name="to">The anchor face of the new aim.</param>
  /// <param name="offered">The placements offered at the new aim.</param>
  /// <returns>Its code; null when <paramref name="shown"/> has no arms, when <paramref name="from"/> is up and <paramref name="to"/> down or the reverse, which no one turn names, or when no such placement is offered.</returns>
  public static string? Carried(
    AssemblyCandidate shown,
    BlockFacing from,
    BlockFacing to,
    IEnumerable<AssemblyCandidate> offered
  ) {
    if (shown.Arms.Count == 0 || (from.IsVertical && from == to.Opposite))
      return null;
    HashSet<BlockFacing> arms =
    [
      .. shown.Arms.Select(f => Turned(f, from, to)),
    ];
    return offered
      .FirstOrDefault(c =>
        c.Turn == shown.Turn
        && c.Arms.Count == arms.Count
        && c.Arms.All(arms.Contains)
        && shown.Block.Code.Equals(
          c.Block.CodeWithVariant(
            BlockBehaviorExOrientable.OrientationVariant,
            shown.Token
          )
        )
      )
      ?.Block.Code.ToString();
  }

  // The quarter turn in the plane of from and to that takes from onto to; a half turn about the vertical when to is
  // from's opposite across a horizontal axis.
  private static BlockFacing Turned(
    BlockFacing face,
    BlockFacing from,
    BlockFacing to
  ) {
    if (from == to)
      return face;
    if (from == to.Opposite)
      return face.IsVertical ? face : face.Opposite;
    if (face == from)
      return to;
    if (face == from.Opposite)
      return to.Opposite;
    if (face == to)
      return from.Opposite;
    if (face == to.Opposite)
      return from;
    return face;
  }
}
