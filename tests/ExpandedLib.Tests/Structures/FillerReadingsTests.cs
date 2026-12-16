using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A filler cell shows its principal's readings whichever cell is looked at, whether the principal is a
/// plain block or a network node.</summary>
public class FillerReadingsTests {
  private const string Readings = "principal readings";

  private static readonly BlockPos PrincipalPos = new(10, 5, 10);

  private sealed class PlainHost : Block {
    public override string GetPlacedBlockInfo(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer forPlayer
    ) => pos.Equals(PrincipalPos) ? Readings : "wrong block";
  }

  private sealed class NodeHost : BlockNetworkNode {
    public override string NetworkType => "test";

    public override string GetPlacedBlockInfo(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer forPlayer
    ) => pos.Equals(PrincipalPos) ? Readings : "wrong block";
  }

  private static string Read(Block host, BlockPos cell) {
    var filler = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    var accessor = Substitute.For<IBlockAccessor>();
    accessor.GetBlock(PrincipalPos).Returns(host);
    accessor
      .GetBlockEntity(cell)
      .Returns(
        new BlockEntityStructureFiller {
          Pos = cell,
          Block = filler,
          Principal = PrincipalPos.Copy(),
        }
      );
    var world = Substitute.For<IWorldAccessor>();
    world.BlockAccessor.Returns(accessor);

    return filler.GetPlacedBlockInfo(world, cell, Substitute.For<IPlayer>());
  }

  // Fails when GetPlacedBlockInfo answers from the filler instead of its principal.
  [Fact]
  public void A_plain_filler_cell_shows_the_principals_readings() {
    var host = TestBlocks.Configure(new PlainHost(), "test:plainhost", 51);

    Assert.Equal(Readings, Read(host, PrincipalPos.AddCopy(1, 0, 0)));
    Assert.Equal(Readings, Read(host, PrincipalPos.AddCopy(0, 1, 1)));
  }

  // Fails when GetPlacedBlockInfo answers from the filler instead of its principal.
  [Fact]
  public void A_network_node_filler_cell_shows_the_principals_readings() {
    var host = TestBlocks.Configure(new NodeHost(), "test:nodehost", 52);

    Assert.Equal(Readings, Read(host, PrincipalPos.AddCopy(1, 0, 0)));
    Assert.Equal(Readings, Read(host, PrincipalPos.AddCopy(0, 1, 1)));
  }
}
