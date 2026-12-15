using System;
using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>Whether a face of a grid cell is solid for blocks that attach to or rest against it. A
/// structure filler's static SideSolid is true on every face; this answers from the collision boxes the
/// cell actually has.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class FillerFaces {
  private const float Tolerance = 1f / 64f;

  /// <summary>Whether <paramref name="face"/> of the cell at <paramref name="pos"/> is solid.</summary>
  /// <param name="accessor">Reads the block at <paramref name="pos"/>.</param>
  /// <param name="pos">The cell whose face is asked about.</param>
  /// <param name="face">The cell's own face, not the face of the neighbour looking at it.</param>
  /// <returns>For a structure filler, true when the union of the cell's collision boxes covers the whole
  /// unit face to 1/64 block; false for a cell with no collision box. A box lying wholly past the cell on the face's
  /// axis, as a <c>ReachBox</c> does, is not counted. For any other block, its SideSolid on
  /// <paramref name="face"/>.</returns>
  public static bool Solid(
    IBlockAccessor accessor,
    BlockPos pos,
    BlockFacing face
  ) {
    Block block = accessor.GetBlock(pos);
    return block is BlockStructureFiller
      ? Covers(block.GetCollisionBoxes(accessor, pos), face)
      : block.SideSolid[face.Index];
  }

  internal static bool Covers(Cuboidf[]? boxes, BlockFacing face) {
    if (boxes is not { Length: > 0 })
      return false;

    var touching = new List<Cuboidf>();
    foreach (Cuboidf box in boxes) {
      if (Max(box, face.Axis) <= 0f || Min(box, face.Axis) >= 1f)
        continue;
      bool reaches = face.Negative
        ? Min(box, face.Axis) <= Tolerance
        : Max(box, face.Axis) >= 1f - Tolerance;
      if (reaches)
        touching.Add(box);
    }
    if (touching.Count == 0)
      return false;

    EnumAxis u = face.Axis == EnumAxis.X ? EnumAxis.Y : EnumAxis.X;
    EnumAxis v = face.Axis == EnumAxis.Z ? EnumAxis.Y : EnumAxis.Z;
    List<float> us = Breaks(touching, u);
    List<float> vs = Breaks(touching, v);
    for (int i = 0; i + 1 < us.Count; i++) {
      for (int j = 0; j + 1 < vs.Count; j++) {
        float cu = (us[i] + us[i + 1]) / 2f;
        float cv = (vs[j] + vs[j + 1]) / 2f;
        bool covered = false;
        foreach (Cuboidf box in touching) {
          if (
            cu >= Min(box, u)
            && cu <= Max(box, u)
            && cv >= Min(box, v)
            && cv <= Max(box, v)
          ) {
            covered = true;
            break;
          }
        }
        if (!covered)
          return false;
      }
    }
    return true;
  }

  private static List<float> Breaks(List<Cuboidf> boxes, EnumAxis axis) {
    var cuts = new List<float> { 0f, 1f };
    foreach (Cuboidf box in boxes) {
      cuts.Add(Math.Clamp(Min(box, axis), 0f, 1f));
      cuts.Add(Math.Clamp(Max(box, axis), 0f, 1f));
    }
    cuts.Sort();
    var kept = new List<float> { cuts[0] };
    foreach (float c in cuts)
      if (c - kept[^1] > Tolerance)
        kept.Add(c);
    if (kept[^1] < 1f)
      kept[^1] = 1f;
    return kept;
  }

  private static float Min(Cuboidf b, EnumAxis axis) =>
    axis switch {
      EnumAxis.X => b.X1,
      EnumAxis.Y => b.Y1,
      _ => b.Z1,
    };

  private static float Max(Cuboidf b, EnumAxis axis) =>
    axis switch {
      EnumAxis.X => b.X2,
      EnumAxis.Y => b.Y2,
      _ => b.Z2,
    };
}
