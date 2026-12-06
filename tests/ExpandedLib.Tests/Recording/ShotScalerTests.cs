#if GAME_GE_1_22
using ExpandedLib.Recording;
using SkiaSharp;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the size of a recorder screenshot: a frame wider than 960 is halved to fit and keeps its
/// aspect, a smaller one is kept, and a shot is stored as JPEG. Fails when small frames are upscaled.</summary>
public sealed class ShotScalerTests
{
  [Fact]
  public void A_full_hd_frame_is_halved() =>
    Assert.Equal((960, 540), ShotScaler.Size(1920, 1080));

  [Fact]
  public void A_frame_under_the_limit_is_kept() =>
    Assert.Equal((800, 600), ShotScaler.Size(800, 600));

  // Fails when the shot is encoded in another format, or unscaled.
  [Fact]
  public void A_shot_is_a_scaled_jpeg()
  {
    using var frame = new SKBitmap(1920, 1080);
    frame.Erase(SKColors.SteelBlue);

    byte[] bytes = ScreenShotSource.Encode(frame);

    Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, bytes[..3]);
    using SKBitmap stored = SKBitmap.Decode(bytes);
    Assert.Equal((960, 540), (stored.Width, stored.Height));
  }
}
#endif
