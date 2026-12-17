using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;
using Scene = ExpandedLib.Tests.HandAssemblyFixTests.Scene;

namespace ExpandedLib.Tests;

/// <summary>A machine placed whole beside a fixed shaft end: which cells are the machine's, which ends it keys, and which placements bill their joints elsewhere.</summary>
public class HandAssemblyMachineKeysTests {
  private static readonly string[] Axis = ["ns", "we", "ud"];
  private static readonly BlockPos Machine = new(10, 1, 10, 0);

  private const string SpecJson =
    """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":2}}""";

  private const string Reach9 =
    """{"fillerOffsets":[{"x":0,"y":0,"z":9,"portFace":"w","portNetwork":"test"}]}""";

  private sealed class FarPort : BlockFilledMegastructure {
    public override int StructureAngle => 0;
  }

  private sealed class NodeHost : BlockNetworkNode, IFillerHost {
    public override string NetworkType => "test";

    public override System.Collections.Generic.Dictionary<
      string,
      string[]
    > AllowedOrientations { get; } = new() { { "straight", Axis } };

    public JsonObject? FillerOffsets => null;

    protected override string GetFallbackOrientation(string? type) => "we";

    public NodeHost() {
      Type = "straight";
      Orientation = "we";
    }
  }

  private static TestWorld Yard(int bolts, out TestPlayer player, out Item bolt) {
    var world = new TestWorld();
    world.RegisterNetwork("test", sys => new StubNetwork(sys));
    bolt = world.RegisterItem("test:bolt");
    player = world.Player();
    player.GameMode = EnumGameMode.Survival;
    player.Hotbar[1].Itemstack = new ItemStack(bolt, bolts);
    return world;
  }

  private static BEBehaviorAssembled FixedShaft(TestWorld world, BlockPos at) {
    TestNetworkBlock[] family = TestNetworkBlock.Family(
      "test",
      "test:shaft",
      "Axis",
      Axis
    );
    foreach (TestNetworkBlock block in family) {
      block.Attributes = new JsonObject(JToken.Parse(SpecJson));
      world.Register(block);
    }
    var entity = new OrientableNode {
      Orientation = "we",
      PossibleOrientations = Axis,
    };
    var record = new BEBehaviorAssembled(entity) { Fixed = true };
    entity.Behaviors.Add(record);
    world.Place(at, family.First(b => b.Orientation == "we"), entity);
    world.Initialize(entity);
    return record;
  }

  private static int Carried(TestPlayer player, Item bolt) =>
    player.Hotbar.Sum(s => s.Itemstack?.Item == bolt ? s.StackSize : 0);

  // Fails when CellsOf returns the principal and the fillers within 8 cells only, so a port 9 cells out is never read.
  [Fact]
  public void A_port_filler_nine_cells_out_keys_its_shaft_end() {
    TestWorld world = Yard(4, out TestPlayer player, out Item bolt);
    var host = TestBlocks.Configure(new FarPort(), "test:far-port", 700);
    host.Attributes = new JsonObject(JToken.Parse(Reach9));
    world.Place(Machine, host);
    BlockPos port = Machine.AddCopy(0, 0, 9);
    world.PlaceFiller(port, null, Machine);
    var filler = (BlockEntityStructureFiller)world.GetBlockEntity(port)!;
    filler.PortFace = "w";
    filler.PortNetworkType = "test";
    BEBehaviorAssembled shaft = FixedShaft(
      world,
      port.AddCopy(BlockFacing.WEST)
    );

    HandAssemblyMachineKeys.KeyAgainst(world.World, player.Player, Machine);

    Assert.Contains(
      port,
      HandAssemblyMachineKeys.CellsOf(world.World, Machine)
    );
    Assert.NotNull(shaft.FastenerAt(BlockFacing.EAST));
    Assert.Equal(2, Carried(player, bolt));
  }

  // Fails when the open-end test reads the shaft's own record only, so a joint the machine cell records is keyed a second time.
  [Fact]
  public void A_machine_side_record_keeps_the_end_unkeyed_and_takes_no_key() {
    TestWorld world = Yard(4, out TestPlayer player, out Item bolt);
    BEBehaviorAssembled shaft = FixedShaft(
      world,
      Machine.AddCopy(BlockFacing.WEST)
    );
    TestNetworkBlock machine = TestNetworkBlock.Create("test", "we", 710);
    var entity = new OrientableNode {
      Orientation = "we",
      PossibleOrientations = Axis,
    };
    var record = new BEBehaviorAssembled(entity) { Fixed = true };
    entity.Behaviors.Add(record);
    record.SetFastener(BlockFacing.WEST, new ItemStack(bolt, 2));
    world.Place(Machine, machine, entity);
    world.Initialize(entity);

    HandAssemblyMachineKeys.KeyAgainst(world.World, player.Player, Machine);

    Assert.Null(shaft.FastenerAt(BlockFacing.EAST));
    Assert.Equal(4, Carried(player, bolt));
  }

  // Fails when a hand-assembled filled block is keyed by DoPlaceBlock as well as billed by HandAssemblyServer.Place.
  [Fact]
  public void A_hand_assembled_filled_block_takes_one_joint_not_two() {
    Scene scene = Scene.Standing(["ns"]);
    scene.World.RegisterNetwork("test", sys => new StubNetwork(sys));
    scene.Bolts(8);
    var host = TestBlocks.Configure(new FarPort(), "test:hand-port", 720);
    host.EntityClass = "test.asm";
    host.Attributes = new JsonObject(
      JToken.Parse(
        """{"handAssembly":{"tool":"test:wrench-*","fastener":"test:bolt","perJoint":2},"fillerOffsets":[{"x":1,"y":0,"z":0,"portFace":"e","portNetwork":"test"}]}"""
      )
    );
    host.BlockBehaviors = [new BlockBehaviorHandAssembly(host)];
    host.CollectibleBehaviors = [.. host.BlockBehaviors];
    scene.World.Register(host);
    scene.World.Register(scene.World.Filler);
    scene.World.Filler.EntityClass = "test.filler";
    scene.World.RegisterBlockEntityFactory(
      "test.filler",
      () => new BlockEntityStructureFiller()
    );
    BlockPos cell = new(64, 16, 64, 0);
    BEBehaviorAssembled shaft = FixedShaft(scene.World, cell.AddCopy(2, 0, 0));
    scene.Player.Hold(new ItemStack(host));

    AssemblyResult? result = scene.Fix(
      "",
      new BlockPos(64, 15, 64, 0),
      BlockFacing.UP
    );

    Assert.Null(result);
    Assert.Equal(6, scene.Carried);
    Assert.Null(shaft.FastenerAt(BlockFacing.WEST));
  }

  // Fails when BlockNetworkNode.DoPlaceBlock does not key a filler host's open shaft end.
  [Fact]
  public void A_network_node_filler_host_keys_its_end_on_placement() {
    TestWorld world = Yard(4, out TestPlayer player, out Item bolt);
    BEBehaviorAssembled shaft = FixedShaft(
      world,
      Machine.AddCopy(BlockFacing.WEST)
    );
    var host = TestBlocks.Configure(new NodeHost(), "test:node-host", 730);
    world.Register(host);

    host.DoPlaceBlock(
      world.World,
      player.Player,
      new BlockSelection { Position = Machine.Copy(), Face = BlockFacing.UP },
      new ItemStack(host)
    );

    Assert.NotNull(shaft.FastenerAt(BlockFacing.EAST));
    Assert.Equal(2, Carried(player, bolt));
  }
}
