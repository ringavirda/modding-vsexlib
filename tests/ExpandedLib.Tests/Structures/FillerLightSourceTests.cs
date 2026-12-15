#if GAME_GE_1_22
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A filler cell's light comes from a principal that implements
/// <see cref="IFillerLightSource"/>, and from the base block otherwise.</summary>
public class FillerLightSourceTests
{
  private static readonly BlockPos PrincipalPos = new(4, 4, 4);
  private static readonly BlockPos EastCell = new(5, 4, 4);
  private static readonly byte[] HookHsv = [7, 6, 15];

  #region Light

  // Fails when the override returns the base light always.
  [Fact]
  public void A_cell_of_a_lit_principal_gives_the_hook_light()
  {
    var (world, filler, principal) = NewWorld(new LitBlock(), true);

    var hsv = filler.GetLightHsv(world.World.BlockAccessor, EastCell);

    Assert.Equal(HookHsv, hsv);
    Assert.Equal(EastCell, principal.FillerPos);
  }

  // Fails when the override passes the principal's position as the filler position.
  [Fact]
  public void The_hook_gets_the_principal_and_the_cell_positions()
  {
    var (world, filler, principal) = NewWorld(new LitBlock(), true);

    filler.GetLightHsv(world.World.BlockAccessor, EastCell);

    Assert.Equal(PrincipalPos, principal.PrincipalPos);
    Assert.Equal(EastCell, principal.FillerPos);
    Assert.NotEqual(principal.PrincipalPos, principal.FillerPos);
  }

  // Fails when the override casts the principal to the hook without checking it implements it.
  [Fact]
  public void A_principal_without_the_contract_gives_the_base_light()
  {
    var (world, filler, _) = NewWorld(new PlainBlock(), true);

    var hsv = filler.GetLightHsv(world.World.BlockAccessor, EastCell);

    Assert.Equal((byte[])filler.LightHsv, hsv);
  }

  // Fails when the override looks up a principal for a cell that has none.
  [Fact]
  public void A_cell_without_a_principal_gives_the_base_light()
  {
    var (world, filler, principal) = NewWorld(new LitBlock(), false);

    var hsv = filler.GetLightHsv(world.World.BlockAccessor, EastCell);

    Assert.Equal((byte[])filler.LightHsv, hsv);
    Assert.Null(principal.FillerPos);
  }

  // Fails when the override looks up a principal for a null position.
  [Fact]
  public void A_null_position_gives_the_base_light()
  {
    var (world, filler, principal) = NewWorld(new LitBlock(), true);

    var hsv = filler.GetLightHsv(world.World.BlockAccessor, null);

    Assert.Equal((byte[])filler.LightHsv, hsv);
    Assert.Null(principal.FillerPos);
  }

  #endregion

  #region Helpers

  private static (
    TestWorld world,
    BlockStructureFiller filler,
    LitBlock principal
  ) NewWorld(Block principal, bool linked)
  {
    var world = new TestWorld();
    var filler = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    filler.LightHsv = new ThreeBytes(new byte[] { 1, 2, 3 });
    world.Register(filler);
    TestBlocks.Configure(principal, "test:principal", 71);
    world.Register(principal);
    world.Place(PrincipalPos, principal);
    world.Place(
      EastCell,
      filler,
      new BlockEntityStructureFiller
      {
        Principal = linked ? PrincipalPos.Copy() : null,
      }
    );
    return (world, filler, principal as LitBlock ?? new LitBlock());
  }

  private sealed class PlainBlock : Block { }

  private sealed class LitBlock : Block, IFillerLightSource
  {
    public BlockPos? PrincipalPos { get; private set; }
    public BlockPos? FillerPos { get; private set; }

    public byte[] GetFillerLightHsv(
      IBlockAccessor blockAccessor,
      BlockPos principalPos,
      BlockPos fillerPos,
      ItemStack? stack
    )
    {
      PrincipalPos = principalPos.Copy();
      FillerPos = fillerPos.Copy();
      return HookHsv;
    }
  }

  #endregion
}
#endif
