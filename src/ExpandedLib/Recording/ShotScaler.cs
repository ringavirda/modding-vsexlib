#if GAME_GE_1_22
using System;

namespace ExpandedLib.Recording;

/// <summary>Chooses the size a recorded screenshot is stored at.</summary>
internal static class ShotScaler
{
  /// <summary>The widest a stored shot is, in pixels.</summary>
  public const int MaxWidth = 960;

  /// <summary>The stored size of a frame: <see cref="MaxWidth"/> wide with the aspect kept when the frame is
  /// wider, else the frame's own size. Never larger than the frame.</summary>
  /// <param name="width">The frame width in pixels.</param>
  /// <param name="height">The frame height in pixels.</param>
  public static (int Width, int Height) Size(int width, int height)
  {
    if (width <= MaxWidth)
      return (width, height);
    return (
      MaxWidth,
      Math.Max(1, (int)Math.Round(height * (double)MaxWidth / width))
    );
  }
}
#endif
