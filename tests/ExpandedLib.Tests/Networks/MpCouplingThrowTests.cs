using System;
using System.Linq;
using ExpandedLib.Industry.MechanicalPower;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A coupling thrown out under a running line and engaged again, with a belt and a reversing junction on the driver side: <see cref="MpShaftNetwork"/> senses and slips.</summary>
public class MpCouplingThrowTests {
  // Fails when, once the coupling catches and the belt slips, the producer is driven backward, a cell turns the other way, or the belt reads its sides in different frames (mutant: SetNodeData drives every producer with sense 1; MpShaftJoints.Gather's crossing sign constant 1).
  [Fact]
  public void A_thrown_coupling_engaged_again_leaves_senses_and_the_producer_alone() {
    using var rig = new CouplingRig(30f, 2f, 100f, 400f, 120f);
    rig.Tick(50);
    float steady = rig.DriveSpeed;
    int[] senses = [.. CouplingRig.Cells.Select(Sense)];
    var (driver, driven) = rig.Inertia;
    Assert.True(steady > 0f);
    Assert.False(rig.Coupling.Overrunning);

    rig.Coupling.Thrown = true;
    rig.Tick(10);
    float ahead = rig.SpeedAt(CouplingRig.CouplingIn);
    float behind = rig.SpeedAt(CouplingRig.CouplingOut);
    Assert.True(behind < ahead);
    float floor = (driver * ahead + driven * behind) / (driver + driven) - 0.5f;
    rig.Coupling.Thrown = false;

    bool pendingRelock = false;
    bool slipped = false;
    for (int step = 0; step < 100; step++) {
      rig.Tick();
      string at = $"step {step}";
      Assert.Equal(senses, CouplingRig.Cells.Select(Sense));
      float producer = rig.DriveSpeed;
      Assert.True(producer >= floor, $"{at}: the producer fell to {producer}");
      bool joined = rig.Joined(CouplingRig.BeltHost);
      slipped |= !joined;
      Assert.True(
        joined || !pendingRelock,
        $"{at}: the belt's sides met a step ago and it still slips"
      );
      float side = rig.SpeedAt(CouplingRig.BeltIn);
      float other = rig.SpeedAt(CouplingRig.BeltOut);
      pendingRelock =
        !joined
        && MathF.Abs(side - other)
          <= 0.01f * MathF.Max(MathF.Abs(side), MathF.Abs(other));
      if (rig.Coupling.Overrunning)
        Assert.True(
          rig.SpeedAt(CouplingRig.CouplingOut)
            >= rig.SpeedAt(CouplingRig.CouplingIn),
          $"{at}: the coupling overruns with its driven side behind"
        );
    }

    Assert.True(slipped);
    Assert.True(rig.Joined(CouplingRig.BeltHost));
    Assert.True(rig.Joined(CouplingRig.CouplingHost));

    int Sense(BlockPos cell) => MathF.Sign(rig.SpeedAt(cell));
  }
}
