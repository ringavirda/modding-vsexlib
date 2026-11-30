using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the network tunable defaults in <see cref="ExlibValues"/> before <c>Load</c> runs.</summary>
public class ExlibNetworkDefaultsTests {
  [Fact]
  public void PipeNetworkDefaults_MatchPreMoveValues() {
    Assert.Equal(30f, ExlibValues.LitresPerPipe);
    Assert.Equal(8.0f, ExlibValues.GasLeakRate);
    Assert.Equal(10.0f, ExlibValues.LiquidLeakRate);
    Assert.Equal(50f, ExlibValues.EvaporationLitresPerDay);
    Assert.Equal(30f, ExlibValues.PipeOverpressureSeconds);
  }

  [Fact]
  public void MoltenNetworkDefaults_MatchPreMoveValues() {
    Assert.Equal(100, ExlibValues.MoltenFlowRate);
    Assert.Equal(10, ExlibValues.MoltenMinFlowAmount);
    Assert.Equal(3, ExlibValues.MoltenMoldDrawRadius);
    Assert.Equal(0.75f, ExlibValues.MoltenSpillYield);
    Assert.Equal(1f, ExlibValues.MoltenSpillYieldCast);
    Assert.Equal(1f, ExlibValues.MoltenSpillYieldSand);
    Assert.Equal(0.25f, ExlibValues.MoltenSpillYieldGravel);
    Assert.Equal(0.25f, ExlibValues.MoltenSpillYieldSoil);
    Assert.Equal(0.25f, ExlibValues.MoltenSpillYieldBurnt);
  }
}
