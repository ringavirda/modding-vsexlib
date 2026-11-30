using System.Linq;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The help of a filler cell under the crosshair is recomposed when its principal changes.</summary>
public class FillerHelpRefreshTests {
  private static readonly BlockPos PrincipalPos = new(10, 5, 10);
  private static readonly BlockPos CellPos = new(11, 5, 10);

  private static TestWorld Looking() {
    var world = new TestWorld();
    world.Place(
      PrincipalPos,
      TestBlocks.Configure(new Block(), "test:principal", 50)
    );
    world.PlaceFiller(CellPos, null, PrincipalPos);
    ClientTwin.Stand(world, world.GetBlockEntity(CellPos)!);
    var player = Substitute.For<IClientPlayer>();
    player.CurrentBlockSelection.Returns(
      new BlockSelection { Position = CellPos.Copy() }
    );
    world.ClientApi.World.Player.Returns(player);
    new FillerHelpRefresh().StartClientSide(world.ClientApi);
    return world;
  }

  private static BlockPos[] Dirtied(TestWorld world) =>
    world
      .ClientApi.World.BlockAccessor.ReceivedCalls()
      .Where(c =>
        c.GetMethodInfo().Name == nameof(IBlockAccessor.MarkBlockDirty)
      )
      .Select(c => (BlockPos)c.GetArguments()[0]!)
      .ToArray();

  // Fails when Principal is compared with sel.Position instead of pos.
  [Fact]
  public void Help_through_a_filler_follows_its_principal() {
    TestWorld world = Looking();

    world.ClientApi.Event.BlockChanged += Raise.Event<BlockChangedDelegate>(
      PrincipalPos.Copy(),
      (Block)null!
    );
    Assert.Equal([CellPos], Dirtied(world));

    world.ClientApi.Event.BlockChanged += Raise.Event<BlockChangedDelegate>(
      new BlockPos(50, 5, 50),
      (Block)null!
    );
    Assert.Single(Dirtied(world));
  }
}
