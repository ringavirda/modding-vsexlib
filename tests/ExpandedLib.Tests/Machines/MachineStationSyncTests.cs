using ExpandedLib.Machines;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A server-side change to a <see cref="BlockEntityMachineStation"/> slot marks the entity dirty, so
/// a read-out of its contents reaches the clients.</summary>
public class MachineStationSyncTests {
  private sealed class Station : BlockEntityMachineStation {
    public int Dirtied;

    protected override MachineSlotSpec[] SlotSpecs =>
      [MachineSlotSpec.AnyInput()];

    public override string InventoryClassName => "test-sync-station";

    public override void MarkDirty(
      bool redrawOnClient = false,
      IPlayer? skipPlayer = null
    ) => Dirtied++;
  }

  // Fails when Initialize does not subscribe to the inventory's SlotModified.
  [Fact]
  public void A_server_slot_change_marks_the_station_dirty() {
    TestWorld world = new();
    var station = new Station {
      Pos = new BlockPos(0, 0, 0, 0),
      Block = TestBlocks.Configure(new Block(), "test:syncstation", 5102),
    };
    station.Initialize(world.Api);
    station.Dirtied = 0;

    station.Inventory[0].Itemstack = new ItemStack(
      world.RegisterItem("test:ingot")
    );
    station.Inventory[0].MarkDirty();

    Assert.True(station.Dirtied > 0);
  }
}
