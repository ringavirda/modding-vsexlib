using System;
using ExpandedLib.Industry.MechanicalPower;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The strap's travel between frames: <see cref="BeltRenderer.Travel"/>.</summary>
public class BeltRendererTests {
  private const float Tolerance = 1e-4f;

  // Fails when the turn is not scaled by the travel per radian.
  [Fact]
  public void Travel_follows_the_turn() {
    Assert.Equal(0.2f, BeltRenderer.Travel(0f, 1f, 1.1f, 2f), Tolerance);
  }

  // Fails when the angle's wrap from 2 pi to 0 is read as a turn of almost a whole revolution back.
  [Fact]
  public void Travel_crosses_the_wrap_forward() {
    float turn = 0.05f + MathF.Tau - 6.2f;

    Assert.Equal(turn, BeltRenderer.Travel(0f, 6.2f, 0.05f, 1f), Tolerance);
  }

  // Fails when a standing angle still moves the strap.
  [Fact]
  public void Travel_stands_while_the_angle_stands() {
    Assert.Equal(0.3f, BeltRenderer.Travel(0.3f, 2f, 2f, 5f), Tolerance);
  }

  // Fails when a turn back is wrapped forward as well: 0.5 - 0.2 stays above 0.5.
  [Fact]
  public void Travel_turns_back() {
    Assert.Equal(0.3f, BeltRenderer.Travel(0.5f, 1f, 0.9f, 2f), Tolerance);
  }
}
