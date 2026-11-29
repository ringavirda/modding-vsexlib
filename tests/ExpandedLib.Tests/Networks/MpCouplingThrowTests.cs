using System;
using System.Linq;
using ExpandedLib.Industry.MechanicalPower;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A coupling thrown out under a running line and engaged again, with a belt and a reversing junction on the driver side: <see cref="MpShaftNetwork"/> senses and slips.</summary>
public class MpCouplingThrowTests {
  // Fails when each run's anchor is seeded with drawn 1 again: once the coupling catches and the belt slips, the producer is driven backward and the belt reads its sides in mixed frames.
  [Fact]
  public void A_thrown_coupling_engaged_again_leaves_senses_and_the_producer_alone() {
    using var rig = new CouplingRig(30f, 2f, 100f, 400f, 120f);
    rig.Tick(50);
    float steady = rig.SpeedAt(CouplingRig.Producer);
    float[] senses = [.. CouplingRig.Cells.Select(rig.DrawnAt)];
    var (driver, driven) = rig.Inertia;
    Assert.True(steady > 0f);
    Assert.False(rig.Coupling.Overrunning);

    rig.Coupling.Thrown = true;
    rig.Tick(10);
    float ahead = rig.OwnSpeedAt(CouplingRig.CouplingIn);
    float behind = rig.OwnSpeedAt(CouplingRig.CouplingOut);
    Assert.True(behind < ahead);
    float floor = (driver * ahead + driven * behind) / (driver + driven) - 0.5f;
    rig.Coupling.Thrown = false;

    bool pendingRelock = false;
    bool slipped = false;
    for (int step = 0; step < 100; step++) {
      rig.Tick();
      string at = $"step {step}";
      Assert.Equal(senses, CouplingRig.Cells.Select(rig.DrawnAt));
      float producer = rig.SpeedAt(CouplingRig.Producer);
      Assert.True(producer >= floor, $"{at}: the producer fell to {producer}");
      bool joined = rig.Joined(CouplingRig.BeltHost);
      slipped |= !joined;
      Assert.True(
        joined || !pendingRelock,
        $"{at}: the belt's sides met a step ago and it still slips"
      );
      float side = rig.OwnSpeedAt(CouplingRig.BeltIn);
      float other = rig.OwnSpeedAt(CouplingRig.BeltOut);
      pendingRelock =
        !joined
        && MathF.Abs(side - other)
          <= 0.01f * MathF.Max(MathF.Abs(side), MathF.Abs(other));
      if (rig.Coupling.Overrunning)
        Assert.True(
          rig.OwnSpeedAt(CouplingRig.CouplingOut)
            >= rig.OwnSpeedAt(CouplingRig.CouplingIn),
          $"{at}: the coupling overruns with its driven side behind"
        );
    }

    Assert.True(slipped);
    Assert.True(rig.Joined(CouplingRig.BeltHost));
    Assert.True(rig.Joined(CouplingRig.CouplingHost));
  }
}
