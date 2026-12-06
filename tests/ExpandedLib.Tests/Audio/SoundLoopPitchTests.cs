using ExpandedLib.Industry.Helpers;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The pitch rule <see cref="ExSoundLoop.PitchForSpeed"/> gives a machine's hum.</summary>
public class SoundLoopPitchTests {
  [Theory]
  [InlineData(1f, 1f, 1f, 1f)]
  [InlineData(1.2f, 1.5f, 1f, 0.8f)]
  [InlineData(-1.2f, 1.5f, 1f, 0.8f)]
  [InlineData(1f, 2f, 1.5f, 0.75f)]
  public void The_pitch_follows_the_speed_over_nominal(
    float speed,
    float nominal,
    float basePitch,
    float expected
  ) {
    Assert.Equal(
      expected,
      ExSoundLoop.PitchForSpeed(speed, nominal, basePitch),
      4
    );
  }

  // Fails when the clamp is removed: a stopped run then gives 0 and a fast one 3.
  [Theory]
  [InlineData(0f, 0.6f)]
  [InlineData(0.1f, 0.6f)]
  [InlineData(3f, 1.4f)]
  [InlineData(-3f, 1.4f)]
  public void The_pitch_is_held_within_the_range(float speed, float expected) {
    Assert.Equal(expected, ExSoundLoop.PitchForSpeed(speed, 1f, 1f), 4);
  }
}
