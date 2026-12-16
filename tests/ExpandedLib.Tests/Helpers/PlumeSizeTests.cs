using System.Linq;
using ExpandedLib.Industry.Helpers;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Smoke and plume particles spawn as small quads, many of them.</summary>
public class PlumeSizeTests {
  private static SimpleParticleProperties Spawned(
    System.Action<IWorldAccessor> act
  ) {
    IWorldAccessor world = Substitute.For<IWorldAccessor>();
    act(world);
    return world
      .ReceivedCalls()
      .Select(c => c.GetArguments()[0])
      .OfType<SimpleParticleProperties>()
      .Single();
  }

  // Fails when the chimney smoke quads go back to 1.5 across.
  [Fact]
  public void ChimneySmoke_QuadsStaySmall() {
    SimpleParticleProperties p = Spawned(w =>
      ExParticles.ChimneySmoke(w, new BlockPos(0, 0, 0), "Exhaust")
    );
    Assert.True(p.MaxSize <= ExParticles.MaxPlumeQuadSize);
    Assert.True(p.MinQuantity >= 8);
  }

  // Fails when RisingPlume forwards a 2.5 quad as it is.
  [Fact]
  public void RisingPlume_CapsQuadSizeAndScalesQuantity() {
    SimpleParticleProperties p = Spawned(w =>
      ExParticles.RisingPlume(
        w,
        ExParticles.Smoke,
        new Vec3d(),
        new Vec3d(),
        new Vec3f(),
        new Vec3f(),
        2,
        3,
        2f,
        0f,
        1f,
        2.5f
      )
    );
    Assert.Equal(0.5f, p.MaxSize, 3);
    Assert.Equal(0.5f, p.MinSize, 3);
    Assert.Equal(10f, p.MinQuantity, 3);
    Assert.Equal(15f, p.MinQuantity + p.AddQuantity, 3);
  }
}
