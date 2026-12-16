using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Machining;

/// <summary>The offset a clip of a machine's shape gives one of its elements, read from the shape's keyframes so the
/// server answers as the client's animator does.</summary>
internal static class MachineClipOffset {
  /// <summary>The offsets a clip's keyframes give one element.</summary>
  /// <param name="LastFrame">The clip's last frame number.</param>
  /// <param name="Keys">The keyframes that name the element, by frame; offsets in voxels.</param>
  private readonly record struct Track(
    int LastFrame,
    (int Frame, Vector3 Offset)[] Keys
  );

  private static readonly ConcurrentDictionary<
    (string Block, string Clip, string Element),
    Track
  > Cache = new();

  /// <summary>Empties the cache; the shapes it was read from belong to the world being left.</summary>
  internal static void Reset() => Cache.Clear();

  /// <summary>As <see cref="At"/>, with the keyframes cached per block code, clip and element.</summary>
  /// <param name="block">Domain-qualified code of the machine's block.</param>
  /// <param name="clip">Animation code.</param>
  /// <param name="element">Shape element name.</param>
  /// <param name="fraction">0 for the clip's first frame, 1 for its last; values outside are clamped.</param>
  /// <param name="shape">Reads the machine's shape; asked once per cache miss.</param>
  /// <returns>Voxels of the shape's frame; zero when there is no shape, no such clip or no keyframe names the
  /// element.</returns>
  internal static Vector3 Of(
    string block,
    string clip,
    string element,
    float fraction,
    Func<Shape?> shape
  ) =>
    At(
      Cache.GetOrAdd(
        (block, clip, element),
        _ => Read(shape(), clip, element)
      ),
      fraction
    );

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
  ) => At(Read(shape, clip, element), fraction);

  private static Track Read(Shape? shape, string clip, string element) {
    Animation? animation = shape?.Animations?.FirstOrDefault(a =>
      string.Equals(a.Code, clip, StringComparison.Ordinal)
    );
    if (animation?.KeyFrames is not { } keys)
      return new Track(0, []);
    List<(int Frame, Vector3 Offset)> found = [];
    foreach (AnimationKeyFrame key in keys.OrderBy(k => k.Frame))
      if (
        key.Elements is { } elements
        && elements.TryGetValue(element, out AnimationKeyFrameElement? at)
      )
        found.Add(
          (
            key.Frame,
            new Vector3(
              (float)(at.OffsetX ?? 0d),
              (float)(at.OffsetY ?? 0d),
              (float)(at.OffsetZ ?? 0d)
            )
          )
        );
    return new Track(animation.QuantityFrames - 1, [.. found]);
  }

  private static Vector3 At(Track track, float fraction) {
    float frame = Math.Clamp(fraction, 0f, 1f) * track.LastFrame;
    (int Frame, Vector3 Offset)? before = null;
    (int Frame, Vector3 Offset)? after = null;
    foreach ((int Frame, Vector3 Offset) key in track.Keys) {
      if (key.Frame <= frame)
        before = key;
      else {
        after = key;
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
