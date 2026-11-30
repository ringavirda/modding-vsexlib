using System.Linq;
using System.Text;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The pressure line of a pipe piece's block info: the gauge figure of the model's absolute pressure, absent on an empty run.</summary>
[Collection(ExMeasureCollection.Name)] // reads the shared lang service's recorded calls and the global ExMeasure.System
public class PipeInfoGaugeTests : System.IDisposable {
  private readonly MeasurementSystem _original = ExMeasure.System;

  public void Dispose() => ExMeasure.System = _original;

  private const string PressureKey = "exlib:pipe-info-pressure";

  // The text of each pressure line the readout asked the lang service for.
  private static string[] Readout(
    string medium,
    float volume,
    float pressure,
    int openings = 0
  ) {
    var w = new TestWorld();
    TestLang.Init();
    var block = TestBlocks.Configure(
      new BlockPipe(),
      "test:pipe-cast-straight-we",
      98,
      ("type", "straight"),
      ("tier", "cast"),
      ("orientation", "we")
    );
    block.SetNetworkTypeForTest("straight");
    block.ApplyOrientationForTest("we");
    var be = new BlockEntityPipe();
    w.Place(new BlockPos(5, 0, 5), block, be);
    w.Attach(be);

    var tree = new TreeAttribute();
    tree.SetFloat("vol", volume);
    tree.SetFloat("max", 500f);
    tree.SetString("medium", medium);
    tree.SetFloat("flow", 418f);
    tree.SetFloat("pressure", pressure);
    tree.SetInt("openings", openings);
    be.FromTreeAttributes(tree, w.World);

    Lang.AvailableLanguages["en"]!.ClearReceivedCalls();
    var sb = new StringBuilder();
    be.GetBlockInfo(w.Player().Player, sb);
    return Lang.AvailableLanguages["en"]!
      .ReceivedCalls()
      .Where(c => c.GetMethodInfo().Name == "Get")
      .Select(c => c.GetArguments())
      .Where(a => (string?)a[0] == PressureKey)
      .Select(a => (string)((object[])a[1]!)[0])
      .ToArray();
  }

  // Fails when the gas line prints the absolute pressure: "1.051 atm".
  [Fact]
  public void A_closed_main_at_the_blower_ceiling_reads_its_gauge() {
    ExMeasure.System = MeasurementSystem.Metric;
    Assert.StartsWith("0.051 ", Assert.Single(Readout("Air", 400f, 1.0513f)));
  }

  // Fails when the metric readout prints two decimals: "0.04 ".
  [Fact]
  public void A_low_main_reads_three_decimals() {
    ExMeasure.System = MeasurementSystem.Metric;
    Assert.StartsWith("0.035 ", Assert.Single(Readout("Air", 400f, 1.035f)));
  }

  // Fails when GaugeAtm returns its input: the open main reads "1.000 atm".
  [Fact]
  public void An_open_main_reads_zero_gauge_and_leaks() {
    ExMeasure.System = MeasurementSystem.Metric;
    Assert.StartsWith("0.000 ", Assert.Single(Readout("Air", 400f, 1f, 2)));
  }

  // Fails when the gas line's _clientVolume guard is dropped.
  [Fact]
  public void An_empty_run_shows_no_pressure_line() {
    Assert.Empty(Readout("Air", 0f, 1f));
  }

  // Fails when the liquid line's _clientVolume guard is dropped.
  [Fact]
  public void An_empty_liquid_run_shows_no_pressure_line() {
    Assert.Empty(Readout("Water", 0f, 1f));
  }

  // Fails when the clamp in GaugeAtm is removed: "-0.500 atm".
  [Fact]
  public void A_part_filled_run_reads_zero_not_negative() {
    ExMeasure.System = MeasurementSystem.Metric;
    Assert.StartsWith("0.000 ", Assert.Single(Readout("Air", 250f, 0.5f)));
  }

  // Fails when the psi path skips GaugeAtm: "73.48 psi".
  [Fact]
  public void Imperial_reads_gauge_psi() {
    ExMeasure.System = MeasurementSystem.Imperial;
    Assert.StartsWith("58.78 ", Assert.Single(Readout("Air", 400f, 5f)));
  }
}
