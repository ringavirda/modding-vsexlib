using System;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.MathTools;
using Xunit;

namespace RivetedPipes.Tests;

/// <summary>
/// The riveted tier as a network: three straight segments in a row join one pipe main, and the tier's
/// registered burst pressure and throughput read back the values <see cref="RivetedPipesModSystem"/>
/// registers from config.
/// </summary>
public class RivetedPipeNetworkTests : IDisposable {
  // BlockPipe's per-tier registries are static, shared across all tests.
  public void Dispose() {
    BlockPipe.RegisterBurst(BlockPipe.RivetedTier, () => 2.5f);
    BlockPipe.RegisterThroughput(BlockPipe.RivetedTier, () => 50f);
    BlockPipe.RegisterJoint(BlockPipe.RivetedTier, BlockPipe.FlangedJoint);
  }

  private static BlockPipe Segment(string orientation, int id) {
    var block = TestBlocks.Configure(
      new BlockPipe(),
      $"rivetedpipes:pipe-riveted-straight-{orientation}",
      id,
      ("type", "straight"),
      ("tier", BlockPipe.RivetedTier),
      ("orientation", orientation)
    );
    block.SetNetworkTypeForTest("pipe");
    block.ApplyOrientationForTest(orientation);
    return block;
  }

  [Fact]
  public void Three_straight_segments_in_a_row_form_one_pipe_network() {
    using var world = new TestWorld();
    world.RegisterNetwork("pipe", sys => new PipeNetwork(sys));

    for (int i = 0; i < 3; i++) {
      var pos = new BlockPos(i, 0, 0);
      var be = new BlockEntityPipe();
      world.Place(pos, Segment("we", 100 + i), be);
      world.Attach(be);
      world.AddNode(pos, "pipe");
    }

    var net = world.NetworkAt(new BlockPos(0, 0, 0));
    Assert.NotNull(net);
    Assert.Equal(3, net!.Nodes.Count);
    Assert.Same(net, world.NetworkAt(new BlockPos(1, 0, 0)));
    Assert.Same(net, world.NetworkAt(new BlockPos(2, 0, 0)));
  }

  [Fact]
  public void The_riveted_tier_reports_its_registered_burst_pressure_and_throughput() {
    BlockPipe.RegisterBurst(
      BlockPipe.RivetedTier,
      () => RivetedPipesValues.RivetedPipeBurstPressure
    );
    BlockPipe.RegisterThroughput(
      BlockPipe.RivetedTier,
      () => RivetedPipesValues.RivetedPipeThroughput
    );

    BlockPipe segment = Segment("we", 200);

    Assert.Equal(
      RivetedPipesValues.RivetedPipeBurstPressure,
      segment.BurstPressure
    );
    Assert.Equal(
      RivetedPipesValues.RivetedPipeThroughput,
      segment.MaxThroughput
    );
  }
}
