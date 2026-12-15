using System;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Covers the speed a group settles to: <see cref="MpShaftStore.SolveSettling"/> and <see cref="MpShaftStore.NodeSettling"/>.</summary>
public class MpShaftSettleTests {
  private const float Power = 5624f;
  private const float Rated = 2.24f;
  private const float Inertia = 5874f;
  private const float Standing = 1508f;

  private static NodeKey Key(int index) =>
    NodeKey.Centre(new BlockPos(index, 0, 0));

  // The breast wheel's port curve: constant torque up to half the rated speed, constant power to one and a half, then falling to 0 at twice.
  private static float WheelTorque(float speed) {
    float v = MathF.Abs(speed);
    if (v <= Rated / 2f)
      return 2f * Power / Rated;
    if (v <= 1.5f * Rated)
      return Power / v;
    return v >= 2f * Rated
      ? 0f
      : Power / (1.5f * Rated) * (2f * Rated - v) / (0.5f * Rated);
  }

  private static float ReverseWheel(int node, float speed) =>
    node == 0 ? -MathF.Max(0f, WheelTorque(-speed)) : 0f;

  private static (MpShaftStore Store, int Wheel, int Load) Run(
    float speed,
    float peak,
    float mean
  ) {
    var store = new MpShaftStore();
    int group = store.AddGroup(speed);
    int wheel = store.AddNode(Key(0), group, Inertia, Standing);
    int load = store.AddNode(Key(1), group, 0f, 0f);
    store.SetLoad(load, peak);
    store.SetMeanLoad(load, mean);
    return (store, wheel, load);
  }

  // Fails when the solve reads the load declared this tick in place of the cycle mean.
  [Fact]
  public void Settle_MeetsTheWheelAtTheHelveMean() {
    var (store, wheel, _) = Run(-3.13f, 3065f, 1532.7f);

    store.SolveSettling(ReverseWheel);

    Assert.Equal(-1.850f, store.NodeSettling(wheel), 0.005f);
    Assert.Equal(-3.13f, store.Speed(0));
  }

  // Fails when the resistance leaves out the standing torque.
  [Fact]
  public void Settle_FreeRunMeetsItsStanding() {
    var (store, wheel, _) = Run(-3.13f, 0f, 0f);

    store.SolveSettling(ReverseWheel);

    Assert.Equal(-3.471f, store.NodeSettling(wheel), 0.005f);
  }

  // Fails when the direction is taken from the speed alone, which is 0 at rest.
  [Fact]
  public void Settle_FromRestFollowsTheDrive() {
    var (store, wheel, _) = Run(0f, 0f, 0f);

    store.SolveSettling(ReverseWheel);

    Assert.Equal(-3.471f, store.NodeSettling(wheel), 0.005f);
  }

  // Fails when a drive under the resistance is searched for a root instead of returning 0.
  [Fact]
  public void Settle_WeakDriveSettlesAtRest() {
    var store = new MpShaftStore();
    int group = store.AddGroup(-1f);
    int wheel = store.AddNode(Key(0), group, Inertia, 432f);

    store.SolveSettling((node, speed) => node == 0 ? -400f : 0f);

    Assert.Equal(0f, store.NodeSettling(wheel));
  }
}
