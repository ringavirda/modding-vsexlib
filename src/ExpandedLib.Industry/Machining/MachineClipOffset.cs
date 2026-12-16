using System;
using System.Linq;
using System.Numerics;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Machining;

/// <summary>The offset a clip of a machine's shape gives one of its elements, read from the shape's keyframes so the
/// server answers as the client's animator does.</summary>
internal static class MachineClipOffset {
  /// <summary>The offset of <paramref name="element"/> at <paramref name="fraction"/> of <paramref name="clip"/>,
  /// lerped between the keyframes that name the element; the first or last of them holds outside their span.
  /// Rotations and stretches of the element are not read.</summary>
  /// <param name="shape">The machine's shape.</param>
  /// <param name="clip">Animation code.</param>
  /// <param name="element">Shape element name.</param>
  /// <param name="fraction">0 for the clip's first frame, 1 for its last; values outside are clamped.</param>
  /// <returns>Voxels (16 to the metre) of the shape's frame; zero when the shape has no such clip or no keyframe
  /// names the element.</returns>
  internal static Vector3 At(
    Shape shape,
    string clip,
    string element,
    float fraction
  ) {
    Animation? animation = shape.Animations?.FirstOrDefault(a =>
      string.Equals(a.Code, clip, StringComparison.Ordinal)
    );
    if (animation?.KeyFrames is not { } keys)
      return Vector3.Zero;
    float frame = Math.Clamp(fraction, 0f, 1f) * (animation.QuantityFrames - 1);
    (int Frame, Vector3 Offset)? before = null;
    (int Frame, Vector3 Offset)? after = null;
    foreach (AnimationKeyFrame key in keys.OrderBy(k => k.Frame)) {
      if (
        key.Elements is not { } elements
        || !elements.TryGetValue(element, out AnimationKeyFrameElement? at)
      )
        continue;
      var found = (
        key.Frame,
        new Vector3(
          (float)(at.OffsetX ?? 0d),
          (float)(at.OffsetY ?? 0d),
          (float)(at.OffsetZ ?? 0d)
        )
      );
      if (key.Frame <= frame)
        before = found;
      else {
        after = found;
        break;
      }
    }
    if (before is not { } low)
      return after?.Offset ?? Vector3.Zero;
    if (after is not { } high)
      return low.Offset;
    return Vector3.Lerp(
      low.Offset,
      high.Offset,
      (frame - low.Frame) / (high.Frame - low.Frame)
    );
  }
}
