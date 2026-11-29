using ExpandedLib.Recording;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the size of a recorder screenshot: a frame wider than 960 is halved to fit and keeps its
/// aspect, a smaller one is kept. Fails when small frames are upscaled.</summary>
public sealed class ShotScalerTests {
  [Fact]
  public void A_full_hd_frame_is_halved() =>
    Assert.Equal((960, 540), ShotScaler.Size(1920, 1080));

  [Fact]
  public void A_frame_under_the_limit_is_kept() =>
    Assert.Equal((800, 600), ShotScaler.Size(800, 600));
}
