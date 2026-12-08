using System.Text;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>What a pipe piece sends its client when its run empties, and which runs bubble.</summary>
public class PipeSyncTests {
  private static (TestWorld world, BlockEntityPipe be) Placed() {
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
    return (w, be);
  }

  private static PipeNetworkState Run(float volume) =>
    new() {
      Volume = volume,
      MaxVolume = 30f,
      MediumType = "Air",
      OpeningsCount = 1,
    };

  // Fails when the throttle ignores a run going empty: the client keeps "Leaking!" until the medium syncs.
  [Fact]
  public void A_run_going_empty_syncs_and_drops_the_leaking_line() {
    var (w, be) = Placed();
    ClientTwin twin = ClientTwin.Stand(w, be)[0];
    be.OnNetworkUpdate(Run(0.05f));
    twin.Sync();
    var before = new StringBuilder();
    twin.Twin.GetBlockInfo(w.Player().Player, before);
    Assert.Contains("pipe-info-leaking", before.ToString());

    be.OnNetworkUpdate(Run(0f));

    Assert.True(twin.Sync());
    var after = new StringBuilder();
    twin.Twin.GetBlockInfo(w.Player().Player, after);
    Assert.DoesNotContain("pipe-info-leaking", after.ToString());
  }

  // Fails when air bubbles like steam.
  [Theory]
  [InlineData("Air", false)]
  [InlineData("Steam", true)]
  public void A_pressurised_gas_bubbles_unless_it_is_air(
    string medium,
    bool bubbles
  ) =>
    Assert.Equal(
      bubbles,
      BlockEntityPipe.BubblesUnderPressure(false, 1.05f, medium)
    );

  // Fails when the liquid and 1 atm guards are dropped.
  [Fact]
  public void Water_and_an_ambient_run_do_not_bubble() {
    Assert.False(BlockEntityPipe.BubblesUnderPressure(true, 2f, "Water"));
    Assert.False(BlockEntityPipe.BubblesUnderPressure(false, 1f, "Steam"));
  }
}
