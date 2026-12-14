using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>One keyframe of a <see cref="ControlTrack"/> clip.</summary>
/// <param name="Frame">The clip frame the box is exact at, 0 or more.</param>
/// <param name="Box">The control's box at <paramref name="Frame"/>, in voxels (16 = one cell) of the north
/// frame, from the min corner of structure cell (0, 0, 0), the principal cell.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct ControlTrackKey(float Frame, Cuboidf Box);

/// <summary>The selection box of a control that moves with the machine's pose: its rest box and, per clip,
/// keyframes the box is lerped between. Boxes are voxels in the north frame from the min corner of the
/// principal cell, and one box may span cells.</summary>
/// <param name="Rest">The box when no clip plays, or the pose names a clip not in <paramref name="Clips"/>.</param>
/// <param name="Clips">The keyframes per clip name, in ascending frame order. A clip with no keys is as an
/// unknown one.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record ControlTrack(
  Cuboidf Rest,
  IReadOnlyDictionary<string, ControlTrackKey[]> Clips
) {
  /// <summary>The box at <paramref name="frame"/> of <paramref name="clip"/>, lerped between the two keys
  /// that bracket it.</summary>
  /// <param name="clip">The clip name; null, unknown or key-less gives <see cref="Rest"/>.</param>
  /// <param name="frame">The clip frame. Before the first key the first key holds, past the last key the
  /// last holds.</param>
  /// <returns>A box in voxels; the instance of <see cref="Rest"/> or of a key when no lerp applies.</returns>
  public Cuboidf BoxAt(string? clip, float frame) {
    if (clip == null || !Clips.TryGetValue(clip, out ControlTrackKey[]? keys))
      return Rest;
    if (keys.Length == 0)
      return Rest;
    if (frame <= keys[0].Frame)
      return keys[0].Box;
    for (int i = 1; i < keys.Length; i++) {
      if (frame > keys[i].Frame)
        continue;
      ControlTrackKey a = keys[i - 1];
      ControlTrackKey b = keys[i];
      float span = b.Frame - a.Frame;
      float t = span <= 0f ? 1f : (frame - a.Frame) / span;
      return new Cuboidf(
        Lerp(a.Box.X1, b.Box.X1, t),
        Lerp(a.Box.Y1, b.Box.Y1, t),
        Lerp(a.Box.Z1, b.Box.Z1, t),
        Lerp(a.Box.X2, b.Box.X2, t),
        Lerp(a.Box.Y2, b.Box.Y2, t),
        Lerp(a.Box.Z2, b.Box.Z2, t)
      );
    }
    return keys[^1].Box;
  }

  private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
