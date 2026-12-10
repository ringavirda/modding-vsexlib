using ExpandedLib.Industry.Molten;
using Xunit;

namespace ExpandedLib.Tests.Molten;

/// <summary>The incandescence colour of a molten surface stops following temperature at 1200 C.</summary>
public class MoltenSurfaceGlowTests {
  [Fact]
  public void ColourAt1700IsTheColourAt1200AndNotWhite() {
    float[] hot = MoltenSurfaceRenderer.IncandescenceColor(1700f);
    float[] cap = MoltenSurfaceRenderer.IncandescenceColor(1200f);

    Assert.Equal(cap, hot);
    Assert.Equal(1f, hot[0]);
    Assert.Equal(1f, hot[1]);
    Assert.Equal(0.5f, hot[2]);
  }

  [Fact]
  public void ColourBelowTheCapStillFollowsTemperature() {
    float[] warm = MoltenSurfaceRenderer.IncandescenceColor(900f);
    float[] hot = MoltenSurfaceRenderer.IncandescenceColor(1100f);

    Assert.NotEqual(warm, hot);
    Assert.Equal(1f, warm[0]);
    Assert.Equal(0f, warm[1]);
  }
}
