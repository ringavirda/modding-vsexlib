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

  // Fails when Quads drops terrainCollision, selfPropelled or the shader flags it is given.
  [Fact]
  public void Quads_CarriesItsFlagsAndEvolutions() {
    SimpleParticleProperties p = Spawned(w =>
      ExParticles.Quads(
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
        0.1f,
        0.4f,
        new EvolvingNatFloat(EnumTransformFunction.LINEAR, -7f),
        new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.3f),
        128,
        terrainCollision: false,
        selfPropelled: true
      )
    );
    Assert.False(p.WithTerrainCollision);
    Assert.True(p.SelfPropelled);
    Assert.Equal(128, p.VertexFlags);
    Assert.Equal(
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, -7f),
      p.OpacityEvolve
    );
    Assert.Equal(
      new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.3f),
      p.SizeEvolve
    );
    Assert.Equal(0.4f, p.MaxSize, 3);
  }
}
