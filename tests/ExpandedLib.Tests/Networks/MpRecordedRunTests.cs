#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Recording;
using ExpandedLib.DevTools;
using ExpandedLib.Testing;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins what the recorder reads off the Industry networks: a shaft run's speed and its largest node
/// torque, and an energy reservoir's torque as supply power over speed, zero at rest. Fails when the shaft torque
/// is taken from one node or the energy torque divides at rest.</summary>
public sealed class MpRecordedRunTests
{
  [Fact]
  public void A_shaft_run_reads_its_speed_and_largest_node_torque()
  {
    using var world = new TestWorld();
    var net = new MpShaftNetwork(world.Networks);
    MpShaftStore store = net.Store;
    int group = store.AddGroup(10f);
    int[] n = new int[3];
    for (int i = 0; i < 3; i++)
      n[i] = store.AddNode(
        NodeKey.Centre(new BlockPos(i, 0, 0)),
        group,
        0f,
        0f
      );
    Assert.True(store.TryAddEdge(n[0], n[1], 1f, 1));
    Assert.True(store.TryAddEdge(n[1], n[2], 1f, 1));
    store.SetLoad(n[0], 40f);
    store.SetDrive(n[1], 100f);
    store.SetLoad(n[2], 60f);
    store.Step(0.2f, 100f);
    store.SolveTorquePath();
    var run = (IRecordedRun)net;

    float largest = n.Max(node => store.NodeTorque(node));
    Assert.True(store.NodeTorque(n[0]) < largest);
    Assert.Equal(largest, run.TorqueNm, 3);
    Assert.Equal(net.Speed, run.SpeedRadS);
  }

  [Fact]
  public void An_energy_network_reads_supply_power_over_speed_and_zero_at_rest()
  {
    using var world = new TestWorld();
    var net = new MpEnergyNetwork(world.Networks);
    var run = (IRecordedRun)net;
    net.RestoreState(
      new MpEnergyNetworkState { Speed = -5f, SupplyPower = 50f }
    );

    Assert.Equal(-5f, run.SpeedRadS);
    Assert.Equal(10f, run.TorqueNm, 3);

    net.RestoreState(
      new MpEnergyNetworkState { Speed = 0f, SupplyPower = 50f }
    );
    Assert.Equal(0f, run.TorqueNm);
  }
}
#endif
