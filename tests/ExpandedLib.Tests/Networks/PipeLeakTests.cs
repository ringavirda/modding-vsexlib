using ExpandedLib.Industry;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Covers leak loss: gas per open end at 1 atm in proportion to pressure, water per open end, both
/// per second of the tick. Each run is one node whose connectors all face air.
/// </summary>
public class PipeLeakTests {
  #region Fixtures

  private static readonly BlockPos RunPos = new(0, 0, 0);

  private static TestWorld NewWorld(int openEnds) {
    var w = new TestWorld();
    w.RegisterNetwork("pipe", sys => new PipeNetwork(sys));
    w.Place(RunPos, OpenNode.With(openEnds));
    w.AddNode(RunPos, "pipe");
    return w;
  }

  private static PipeNetwork Fill(TestWorld w, float volume, string medium) {
    var net = Assert.IsType<PipeNetwork>(w.NetworkAt(RunPos));
    net.RestoreState(
      new PipeNetworkState { Volume = volume, MediumType = medium }
    );
    return net;
  }

  #endregion

  #region Gas

  // Fails when the gas loss ignores the open-end count.
  [Fact]
  public void Two_open_ends_lose_twice_the_gas_of_one() {
    var one = NewWorld(openEnds: 1);
    var two = NewWorld(openEnds: 2);
    float charged = 4f * IndustryValues.LitresPerPipe;
    PipeNetwork oneRun = Fill(one, charged, "Steam");
    PipeNetwork twoRun = Fill(two, charged, "Steam");

    one.Tick();
    two.Tick();

    Assert.Equal(
      charged - 4f * IndustryValues.GasLeakRate,
      oneRun.State!.Volume,
      3
    );
    Assert.Equal(
      charged - 2f * 4f * IndustryValues.GasLeakRate,
      twoRun.State!.Volume,
      3
    );
  }

  // Fails when the gas loss ignores the run's pressure.
  [Fact]
  public void A_run_at_two_atmospheres_loses_twice_the_gas() {
    var w = NewWorld(openEnds: 1);
    float charged = 2f * IndustryValues.LitresPerPipe;
    PipeNetwork run = Fill(w, charged, "Steam");

    w.Tick();

    Assert.Equal(
      charged - 2f * IndustryValues.GasLeakRate,
      run.State!.Volume,
      3
    );
  }

  // Fails when the gas loss ignores the tick's dt.
  [Fact]
  public void A_two_second_tick_loses_twice_the_gas_of_a_one_second_tick() {
    var w = NewWorld(openEnds: 1);
    float charged = 3f * IndustryValues.LitresPerPipe;
    PipeNetwork run = Fill(w, charged, "Steam");

    w.Networks.ServerTick(w.Accessor, 2f);

    Assert.Equal(
      charged - 2f * 3f * IndustryValues.GasLeakRate,
      run.State!.Volume,
      3
    );
  }

  // Fails when the floor clause is deleted: 0.073 L stays.
  [Fact]
  public void A_leaking_gas_run_under_the_floor_empties_and_clears() {
    var w = NewWorld(openEnds: 1);
    PipeNetwork run = Fill(w, 0.1f, "Air");

    w.Tick();
    Assert.Equal(0f, run.State!.Volume);

    w.Networks.ServerTick(w.Accessor, 3f);
    w.Networks.ServerTick(w.Accessor, 1f);
    Assert.Null(run.State);
  }

  // Fails when the floor compares the volume, not the pressure, or stands above 1.005 atm abs.
  [Fact]
  public void A_leaking_gas_run_over_the_floor_keeps_its_air() {
    var w = NewWorld(openEnds: 1);
    PipeNetwork run = Fill(w, 1.5f * IndustryValues.LitresPerPipe, "Air");

    w.Tick();

    Assert.True(run.State!.Volume > 0f);
  }

  // Fails when the floor stands at 0.005 atm abs: the run keeps the 0.88 atm it leaked down to.
  [Theory]
  [InlineData("Air")]
  [InlineData("Steam")]
  public void An_unfed_open_run_leaks_down_to_ambient_and_empties(string medium) {
    var w = NewWorld(openEnds: 1);
    PipeNetwork run = Fill(w, 1.2f * IndustryValues.LitresPerPipe, medium);

    w.Tick();

    Assert.Equal(0f, run.State!.Volume);
  }

  // Fails when the floor ignores a producer that fed the run this tick.
  [Fact]
  public void A_fed_open_run_under_ambient_keeps_its_air() {
    var w = NewWorld(openEnds: 1);
    PipeNetwork run = Fill(w, 1.2f * IndustryValues.LitresPerPipe, "Air");
    run.TryProduceGas(1f, 20f, "Air", w.Accessor, maxOutputPressure: 2f);

    w.Tick();

    Assert.True(run.State!.Volume > 0f);
  }

  // Fails when the floor clause moves out of the open-end block.
  [Fact]
  public void A_closed_gas_run_under_the_floor_keeps_its_air() {
    var w = NewWorld(openEnds: 0);
    PipeNetwork run = Fill(w, 0.1f, "Air");

    w.Tick();

    Assert.Equal(0.1f, run.State!.Volume, 4);
  }

  #endregion

  #region Water

  // Fails when the water loss ignores the open-end count.
  [Fact]
  public void Two_open_ends_drain_twice_the_water_of_one() {
    var one = NewWorld(openEnds: 1);
    var two = NewWorld(openEnds: 2);
    PipeNetwork oneRun = Fill(one, IndustryValues.LitresPerPipe, "Water");
    PipeNetwork twoRun = Fill(two, IndustryValues.LitresPerPipe, "Water");

    one.Tick();
    two.Tick();

    Assert.Equal(
      IndustryValues.LitresPerPipe - IndustryValues.LiquidLeakRate,
      oneRun.State!.Volume,
      3
    );
    Assert.Equal(
      IndustryValues.LitresPerPipe - 2f * IndustryValues.LiquidLeakRate,
      twoRun.State!.Volume,
      3
    );
  }

  #endregion

  #region Stand-in blocks

  /// <summary>A pipe node whose connectors are its first <see cref="OpenEnds"/> faces of up,
  /// north and east, every one facing air.</summary>
  private sealed class OpenNode : BlockNetworkNode {
    private static readonly BlockFacing[] Faces =
    [
      BlockFacing.UP,
      BlockFacing.NORTH,
      BlockFacing.EAST,
    ];

    public int OpenEnds { get; init; }

    public override string NetworkType => "pipe";

    public override bool HasConnectorAt(BlockFacing face) =>
      System.Array.IndexOf(Faces, face) is int i && i >= 0 && i < OpenEnds;

    public static OpenNode With(int openEnds) =>
      TestBlocks.Configure(
        new OpenNode { OpenEnds = openEnds },
        $"test:opennode-{openEnds}",
        openEnds
      );
  }

  #endregion
}
