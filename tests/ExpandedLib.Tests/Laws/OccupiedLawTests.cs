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

  private static BlockLaws.Law RunNode() {
    TestWorld world = BlockLaws.Stand([], Exlib, Prepare);
    string offsets = """[{"x":1,"y":0,"z":0},{"x":0,"y":1,"z":0}]""";
    for (int i = 0; i < 3; i++) {
      string token = new[] { "ns", "we", "ud" }[i];
      FilledNode node = TestBlocks.Configure(
        new FilledNode(token),
        $"test:node-{token}",
        900 + i,
        ("orientation", token)
      );
      node.Attributes = new JsonObject(
        new JObject { ["fillerOffsets"] = JToken.Parse(offsets) }
      );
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

  private sealed class Careless : BlockFilledMegastructure {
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
    public FilledNode(string orientation) {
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
        !StructureFillers.CanPlace(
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
