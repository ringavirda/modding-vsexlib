using System.Collections.Generic;
using System.Text;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>What a pipe piece sends its client when its run empties, and which runs bubble.</summary>
public class PipeSyncTests {
  private sealed class RecordingPipe : BlockEntityPipe {
    public List<bool> Redraws { get; } = [];

    public override void MarkDirty(
      bool redrawOnClient = false,
      IPlayer? skipPlayer = null
    ) {
      Redraws.Add(redrawOnClient);
      base.MarkDirty(redrawOnClient, skipPlayer);
    }
  }

  private static (TestWorld world, BlockEntityPipe be) Placed(
    BlockEntityPipe? pipe = null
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
    var be = pipe ?? new BlockEntityPipe();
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

  // Fails when a flow or pressure change marks the pipe for a client redraw: the chunk then retessellates every
  // network update and every machine drawn in it re-samples its light.
  [Fact]
  public void A_flow_change_syncs_without_a_redraw() {
    var recording = new RecordingPipe();
    var (_, be) = Placed(recording);
    be.OnNetworkUpdate(Run(5f));
    recording.Redraws.Clear();

    be.OnNetworkUpdate(
      new PipeNetworkState {
        Volume = 5f,
        MaxVolume = 30f,
        MediumType = "Air",
        OpeningsCount = 1,
        FlowRate = 400f,
        Pressure = 1.05f,
      }
    );

    Assert.Equal(false, Assert.Single(recording.Redraws));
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
