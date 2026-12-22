using ExpandedLib.Industry;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>What a pipe placed beside a standing run reads from it, the world not yet answering the new
/// entity while it joins.</summary>
public class PipeJoinBroadcastTests {
  private static BlockPipe Straight(int id) {
    var block = TestBlocks.Configure(
      new BlockPipe(),
      "test:pipe-cast-straight-we",
      id,
      ("type", "straight"),
      ("tier", "cast"),
      ("orientation", "we")
    );
    block.SetNetworkTypeForTest("straight");
    block.ApplyOrientationForTest("we");
    return block;
  }

  // Fails when the broadcast finds nodes by GetBlockEntity: the joining pipe reads no medium and no volume.
  [Fact]
  public void A_pipe_placed_beside_a_still_pool_reads_its_medium_and_max_volume() {
    var w = new TestWorld();
    TestLang.Init();
    w.SpawnInitializesBeforeRegistering = true;
    w.RegisterNetwork("pipe", sys => new PipeNetwork(sys));
    w.RegisterBlockEntityFactory("pipe", () => new BlockEntityPipe());
    var first = new BlockPos(0, 0, 0);
    var second = new BlockPos(1, 0, 0);
    w.Place(first, Straight(98), new BlockEntityPipe());
    w.Initialize(w.GetBlockEntity(first)!);
    var net = Assert.IsType<PipeNetwork>(w.NetworkAt(first));
    net.RestoreState(
      new PipeNetworkState {
        Volume = IndustryValues.LitresPerPipe,
        MaxVolume = 3f * IndustryValues.LitresPerPipe,
        MediumType = "Air",
      }
    );
    w.Place(second, Straight(99));

    w.Accessor.SpawnBlockEntity("pipe", second, null);

    var joined = Assert.IsType<BlockEntityPipe>(w.GetBlockEntity(second));
    Assert.Same(net, w.NetworkAt(second));
    Assert.Equal("Air", joined.Medium);
    Assert.Equal(3f * IndustryValues.LitresPerPipe, joined.MaxVolume, 3);
  }
}
