using System;
using System.Linq;
using ExpandedLib.Industry.Helpers;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="ExParticles.FireSparks"/> and <see cref="ExParticles.FireSmoke"/>: the forge's
/// sparks and smoke raised by the air through the fire.</summary>
public class FireParticlesTests {
  private static SimpleParticleProperties Spawned(Action<IWorldAccessor> emit) {
    IWorldAccessor world = Substitute.For<IWorldAccessor>();
    emit(world);
    return world
      .ReceivedCalls()
      .Select(c => c.GetArguments()[0])
      .OfType<SimpleParticleProperties>()
      .Single();
  }

  private static SimpleParticleProperties Sparks(
    float air,
    Vec3f? blow = null
  ) =>
    Spawned(w =>
      ExParticles.FireSparks(
        w,
        new Vec3d(1, 2, 3),
        new Vec3d(2, 2.1, 4),
        air,
        blow
      )
    );

  private static SimpleParticleProperties Smoke(
    float air,
    Vec3f? blow = null
  ) =>
    Spawned(w =>
      ExParticles.FireSmoke(
        w,
        new Vec3d(1, 2, 3),
        new Vec3d(2, 2.1, 4),
        air,
        blow
      )
    );

  // The forge's stroke from air 1 decays by 0.97 a 50 ms tick until 0.15: 63 ticks of 250 x air^3 sparks.
  private static float StrokeMean() {
    double sum = 0;
    int ticks = 0;
    for (double air = 1; air > 0.15; air *= 0.97) {
      sum += 250 * air * air * air;
      ticks++;
    }
    return (float)(sum / ticks);
  }

  // Fails when the air is ignored (mutant: the clamped air held at 1).
  [Fact]
  public void Blown_sparks_follow_the_cube_of_the_air() {
    Assert.Equal(8f, Sparks(0.5f).MinQuantity / Sparks(0.25f).MinQuantity, 3);
    Assert.Equal(0f, Sparks(0.5f).AddQuantity, 3);
  }

  // Fails when a held air throws the stroke's peak (mutant: the stroke's mean share left out, 250 at full air).
  [Fact]
  public void A_held_air_throws_the_mean_of_a_bellows_stroke_not_its_peak() {
    float full = Sparks(1f).MinQuantity;

    Assert.Equal(StrokeMean(), full, 1);
    Assert.InRange(full, 40f, 50f);
  }

  // Fails when the air is ignored (mutant: the clamped air held at 1).
  [Fact]
  public void A_still_fire_throws_the_coal_piles_few_sparks() {
    SimpleParticleProperties still = Sparks(0f);

    Assert.Equal(0.2f, still.MinQuantity, 3);
    Assert.Equal(0.8f, still.AddQuantity, 3);
    Assert.Equal(-3f, still.MinVelocity.X, 3);
    Assert.Equal(ExParticles.Ember, still.Color);
    Assert.Equal(150, still.VertexFlags);
  }

  // Fails when the blow direction is dropped (mutant: the blow's X and Z held at 0).
  [Fact]
  public void Blown_sparks_rise_and_carry_along_the_blow() {
    SimpleParticleProperties blown = Sparks(1f, new Vec3f(1, 0, 0));

    Assert.Equal(0.5f, blown.MinVelocity.X, 3);
    Assert.Equal(0.5f, blown.AddVelocity.X, 3);
    Assert.Equal(1f, blown.MinVelocity.Y, 3);
    Assert.Equal(3f, blown.AddVelocity.Y, 3);
  }

  // Fails when the air is ignored (mutant: the clamped air held at 1).
  [Fact]
  public void Smoke_thickens_and_quickens_with_the_air() {
    SimpleParticleProperties still = Smoke(0f);
    SimpleParticleProperties half = Smoke(0.5f);
    SimpleParticleProperties full = Smoke(1.5f);

    Assert.Equal(0.25f, still.MinQuantity, 3);
    Assert.Equal(2f, still.LifeLength, 3);
    Assert.Equal(0.5f, half.MinQuantity, 3);
    Assert.Equal(1f, full.MinQuantity, 3);
    Assert.Equal(0.5f, full.LifeLength, 3);
    Assert.Equal(0.25f, full.MinVelocity.Y, 3);
    Assert.Equal(ExParticles.CoalSmoke, full.Color);
  }

  // Fails when the blow direction is dropped (mutant: the blow's X and Z held at 0).
  [Fact]
  public void Blown_smoke_drifts_along_the_blow() {
    SimpleParticleProperties blown = Smoke(1f, new Vec3f(1, 0, 0));

    Assert.Equal(0.125f, blown.MinVelocity.X, 3);
    Assert.Equal(0.75f, blown.AddVelocity.X, 3);
    Assert.Equal(0.25f, blown.MinVelocity.Y, 3);
  }

  // Fails when a still fire takes the blow (mutant: the blow applied outside the blown branch).
  [Fact]
  public void Still_smoke_ignores_the_blow() {
    SimpleParticleProperties still = Smoke(0f, new Vec3f(1, 0, 0));

    Assert.Equal(-1 / 32f, still.MinVelocity.X, 3);
  }
}
