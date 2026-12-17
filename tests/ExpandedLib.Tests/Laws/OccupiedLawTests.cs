using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The occupied law against a megablock and a network node that each refuse a taken footprint
/// cell, and against ones that do not.</summary>
public class OccupiedLawTests {
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  private static readonly FillerCellSpec[] Cells =
  [
    new FillerCellSpec(1, 0, 0),
    new FillerCellSpec(0, 1, 0),
  ];

  private static void Prepare(TestWorld world) {
    world.RegisterClass("test-careless", typeof(Careless));
    world.RegisterClass("test-lifted", typeof(Lifted));
    world.RegisterClass("test-lifted-careless", typeof(LiftedCareless));
    world.RegisterNetwork("occupied", sys => new OccupiedNetwork(sys));
  }

  private static ExBlockDef Mega(string code, string cls) =>
    ExBlockDef
      .Create("test", code)
      .Class(cls)
      .SideVariant()
      .FillerOffsets(Cells);

  private static BlockLaws.Law Run(params ExBlockDef[] defs) =>
    OccupiedLaw.Run(BlockLaws.Stand(defs, Exlib, Prepare), "test");

  private const string Footprint =
    """[{"x":1,"y":0,"z":0},{"x":0,"y":1,"z":0}]""";

  private static readonly Dictionary<string, string> Turning = new() {
    ["ns"] = Footprint,
    ["we"] = """[{"x":0,"y":0,"z":1},{"x":0,"y":1,"z":0}]""",
    ["ud"] = """[{"x":0,"y":0,"z":-1},{"x":0,"y":-1,"z":0}]""",
  };

  private static BlockLaws.Law RunNode() =>
    RunNode(_ => Footprint, careless: false, byHand: false);

  private static BlockLaws.Law RunNode(
    System.Func<string, string> offsets,
    bool careless,
    bool byHand
  ) {
    TestWorld world = BlockLaws.Stand([], Exlib, Prepare);
    Item wrench = world.RegisterItem("test:wrench-iron");
    wrench.Durability = 100;
    wrench.StorageFlags =
      EnumItemStorageFlags.General | EnumItemStorageFlags.Offhand;
    world.RegisterItem("test:bolt");
    for (int i = 0; i < 3; i++) {
      string token = new[] { "ns", "we", "ud" }[i];
      FilledNode node = TestBlocks.Configure(
        new FilledNode(token, careless),
        $"test:node-{token}",
        900 + i,
        ("orientation", token)
      );
      var attributes = new JObject {
        ["fillerOffsets"] = JToken.Parse(offsets(token)),
      };
      if (byHand)
        attributes["handAssembly"] = JToken.Parse(
          """{"tool":"test:wrench-*","fastener":"test:bolt"}"""
        );
      node.Attributes = new JsonObject(attributes);
      var behaviour = new BlockBehaviorExOrientable(node);
      behaviour.Initialize(
        new JsonObject(JToken.Parse("""{"mode":"network","scheme":"Axis"}"""))
      );
      node.BlockBehaviors = [behaviour];
      node.CollectibleBehaviors = [behaviour];
      world.Register(node);
    }
    return OccupiedLaw.Run(world, "test");
  }

  // Fails when the law stops placing a megablock over its taken footprint cells, so HasRoom returning
  // true goes unseen.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_megablock_refuses_each_taken_footprint_cell() {
    BlockLaws.Law law = Run(Mega("press", "ExFilledMegastructure"));

    Assert.Equal(1, law.Blocks);
    Assert.True(law.Cases >= 3);
    Assert.Empty(law.Findings);
  }

  // Fails when the law stops placing a network node over its taken footprint cells, so the variant
  // path of its placement skipping CanPlaceBlock goes unseen.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_network_node_refuses_each_taken_footprint_cell() {
    BlockLaws.Law law = RunNode();

    Assert.Equal(1, law.Blocks);
    Assert.True(law.Cases >= 3);
    Assert.Empty(law.Findings);
  }

  // Fails when the law stops naming a placement that lands over a taken cell.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_block_that_lands_over_a_taken_cell_is_named() {
    BlockLaws.Law law = Run(Mega("careless", "test-careless"));

    Assert.Contains(
      law.Findings,
      f =>
        f.StartsWith("test:careless-")
        && f.Contains("with its cell at (1, 0, 0) taken landed anyway")
    );
    Assert.Contains(
      law.Findings,
      f => f.Contains("with its cell at (0, 1, 0) taken landed anyway")
    );
  }

  // Fails when the law reads the footprint at the aimed cell instead of the lifted one, so a megablock
  // that stands one cell up is never judged and its taken cells go unplaced.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_lifted_megablock_is_judged_at_its_lifted_cell() {
    BlockLaws.Law law = Run(Mega("raised", "test-lifted"));
    BlockLaws.Law flat = Run(Mega("press", "ExFilledMegastructure"));

    Assert.Equal(1, law.Blocks);
    Assert.Equal(flat.Cases, law.Cases);
    Assert.Empty(law.Findings);
  }

  // Fails when the taken cell of a lifted megablock is set against the aimed cell, so a placement that
  // lands over it goes unnamed.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_lifted_block_that_lands_over_a_taken_cell_is_named() {
    BlockLaws.Law law = Run(Mega("raisedcareless", "test-lifted-careless"));

    Assert.Contains(
      law.Findings,
      f => f.Contains("with its cell at (1, 0, 0) taken landed anyway")
    );
  }

  // Fails when a hand-assembled block that lands clear of the taken cell, another facing stepping
  // aside, is named as one that landed anyway.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_hand_assembled_block_that_lands_clear_of_the_taken_cell_is_not_named() {
    BlockLaws.Law law = RunNode(t => Turning[t], careless: false, byHand: true);

    Assert.Equal(1, law.Blocks);
    Assert.True(law.Cases >= 3);
    Assert.Empty(law.Findings);
  }

  // Fails when the law stops naming a hand-assembled block whose landed footprint covers the taken
  // cell.
  [Fact]
  [PlantedDefect(typeof(OccupiedLaw), nameof(OccupiedLaw.Run))]
  public void A_hand_assembled_block_that_lands_over_the_taken_cell_is_named() {
    BlockLaws.Law law = RunNode(_ => Footprint, careless: true, byHand: true);

    Assert.Contains(
      law.Findings,
      f => f.Contains("with its cell at (1, 0, 0) taken landed anyway")
    );
    Assert.Contains(
      law.Findings,
      f => f.Contains("with its cell at (0, 1, 0) taken landed anyway")
    );
  }

  private sealed class Careless : BlockFilledMegastructure {
    protected override bool HasRoom(IWorldAccessor world, BlockPos pos) => true;
  }

  private sealed class Lifted : BlockFilledMegastructure {
    public override int PlacingLift(IWorldAccessor world, BlockPos placing) =>
      1;
  }

  private sealed class LiftedCareless : BlockFilledMegastructure {
    public override int PlacingLift(IWorldAccessor world, BlockPos placing) =>
      1;

    protected override bool HasRoom(IWorldAccessor world, BlockPos pos) => true;
  }

  private sealed class OccupiedNetwork(BlockNetworkModSystem system)
    : BlockNetwork(system) {
    public override string NetworkType => "occupied";

    public override void OnMerge(BlockNetwork other, IBlockAccessor world) { }

    public override void OnSplitFragment(
      BlockNetwork original,
      IBlockAccessor world
    ) { }

    public override void OnTick(
      IBlockAccessor world,
      float dt,
      BlockNetworkModSystem manager
    ) { }
  }

  private sealed class FilledNode : BlockNetworkNode, IFillerHost {
    private readonly bool _careless;

    public FilledNode(string orientation, bool careless = false) {
      _careless = careless;
      Type = "straight";
      Orientation = orientation;
    }

    public override string NetworkType => "occupied";

    public override System.Collections.Generic.Dictionary<
      string,
      string[]
    > AllowedOrientations { get; } =
      new() { { "straight", ["ns", "we", "ud"] } };

    protected override string GetFallbackOrientation(string? type) => "ns";

    public JsonObject? FillerOffsets => Attributes?["fillerOffsets"];

    public override bool CanPlaceBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel,
      ref string failureCode
    ) {
      if (!base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode))
        return false;
      if (
        !_careless
        && !StructureFillers.CanPlace(
          world,
          StructureFillers.FootprintCells(this, blockSel.Position, 0)
        )
      ) {
        failureCode = "notenoughspace";
        return false;
      }
      return true;
    }

    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack? byItemStack = null
    ) {
      base.OnBlockPlaced(world, blockPos, byItemStack);
      StructureFillers.PlaceFillers(
        world,
        blockPos,
        StructureFillers.FootprintCells(this, blockPos, 0)
      );
    }
  }
}
