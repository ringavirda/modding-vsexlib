using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A principal answers its own cell from <c>principalCell</c>: a mega-block, a one-cell node, a
/// host node turned as its fillers are, and a plain block through the static pair.</summary>
public class PrincipalControlBoxesTests {
  private static readonly BlockPos Pos = new(10, 5, 10);
  private static readonly Cuboidf Full = new(0f, 0f, 0f, 1f, 1f, 1f);

  private const string Cell = """
    {
      "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 0.5, "y2": 0.25, "z2": 0.75 }],
      "selectionBoxes": [
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1 },
        { "x1": 0.1, "y1": 0.5, "z1": 0.2, "x2": 0.4, "y2": 0.9, "z2": 0.6 }
      ],
      "controls": [{ "id": "dial", "box": { "x1": 0.1, "y1": 0.5, "z1": 0.2, "x2": 0.4, "y2": 0.9, "z2": 0.6 } }]
    }
    """;

  private const string DialOnlyCell = """
    {
      "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 0.5, "y2": 0.25, "z2": 0.75 }],
      "selectionBoxes": [{ "x1": 0.1, "y1": 0.5, "z1": 0.2, "x2": 0.4, "y2": 0.9, "z2": 0.6 }],
      "controls": [{ "id": "dial", "box": { "x1": 0.1, "y1": 0.5, "z1": 0.2, "x2": 0.4, "y2": 0.9, "z2": 0.6 } }]
    }
    """;

  private const string DoorCell = """
    {
      "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.25, "z2": 1 }],
      "doors": [{
        "control": "hatch",
        "shut": [{ "x1": 0.75, "y1": 0.25, "z1": 0, "x2": 1, "y2": 1, "z2": 1 }],
        "open": [{ "x1": 0, "y1": 0.25, "z1": 0.75, "x2": 1, "y2": 1, "z2": 1 }],
        "opening": [],
        "openCollides": false
      }]
    }
    """;

  private const string NestedDoorCell = """
    {
      "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.25, "z2": 1 }],
      "doors": [
        {
          "control": "maindoor",
          "shut": [{ "x1": 0, "y1": 0.25, "z1": 0.75, "x2": 1, "y2": 1, "z2": 0.875 }],
          "open": [{ "x1": 0, "y1": 0.25, "z1": 0, "x2": 0.125, "y2": 1, "z2": 0.75 }],
          "opening": [],
          "openCollides": false
        },
        {
          "control": "smalldoor",
          "within": "maindoor",
          "shut": [{ "x1": 0.25, "y1": 0.5, "z1": 0.875, "x2": 0.75, "y2": 0.75, "z2": 1 }],
          "open": [{ "x1": 0.75, "y1": 0.5, "z1": 0.875, "x2": 0.875, "y2": 0.75, "z2": 1 }],
          "opening": [],
          "openCollides": false
        }
      ]
    }
    """;

  private const string StagedCell = """
    {
      "collisionBoxes": [
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.25, "z2": 1, "until": 2 },
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1, "stage": 2 }
      ],
      "particleCollisionBoxes": [
        { "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.125, "z2": 1, "until": 2 }
      ]
    }
    """;

  // Fails when a principal with no construction reads as stage 0 instead of finished.
  [Fact]
  public void A_principal_without_a_construction_answers_finished() {
    var scene = new MegaScene(StagedCell);
    MegaBlock block = scene.Block;
    var be = new StatesEntity { Pos = Pos, Block = block };
    scene.Accessor.GetBlockEntity(Pos).Returns(be);

    Assert.Equal(
      0.5f,
      Assert.Single(block.GetCollisionBoxes(scene.Accessor, Pos)).Y2,
      4
    );
    Assert.Empty(ControlBoxes.ParticleCollision(block, scene.Accessor, Pos)!);
    Assert.Equal(int.MaxValue, ControlBoxes.BuiltStage(be));
    Assert.Equal(int.MaxValue, ControlBoxes.BuiltStage(null));
  }

  // Fails when the principal's own cell ignores the stage its construction has built.
  [Fact]
  public void A_principal_answers_the_stage_built() {
    var scene = new MegaScene(StagedCell);
    MegaBlock block = scene.Block;
    var be = new StatesEntity { Pos = Pos, Block = block };
    var rcc = new ExRightClickConstructable(be);
    be.Behaviors.Add(rcc);
    scene.Accessor.GetBlockEntity(Pos).Returns(be);
    ExRightClickConstruction Built(int stage) =>
      new() {
        Stages =
        [
          .. Enumerable.Range(0, 4).Select(_ => new ExConstructionStage()),
        ],
        CurrentCompletedStage = stage,
      };

    ReflectionHelpers.SetField(rcc, "rcc", Built(1));
    float early = Assert
      .Single(block.GetCollisionBoxes(scene.Accessor, Pos))
      .Y2;
    Cuboidf[] earlyParticles = ControlBoxes.ParticleCollision(
      block,
      scene.Accessor,
      Pos
    )!;
    ReflectionHelpers.SetField(rcc, "rcc", Built(2));
    float late = Assert.Single(block.GetCollisionBoxes(scene.Accessor, Pos)).Y2;
    Cuboidf[] lateParticles = ControlBoxes.ParticleCollision(
      block,
      scene.Accessor,
      Pos
    )!;

    Assert.Equal(0.25f, early, 4);
    Assert.Equal(0.125f, Assert.Single(earlyParticles).Y2, 4);
    Assert.Equal(0.5f, late, 4);
    Assert.Empty(lateParticles);
  }

  // Fails when BlockFilledMegastructure's box overrides are removed.
  [Fact]
  public void A_megastructure_principal_answers_its_row() {
    var scene = new MegaScene(Cell);
    MegaBlock block = scene.Block;
    IBlockAccessor accessor = scene.Accessor;

    Cuboidf[] collision = block.GetCollisionBoxes(accessor, Pos);

    Cuboidf box = Assert.Single(collision);
    Assert.Equal(0.25f, box.Y2, 4);
    Assert.Equal(0.75f, box.Z2, 4);
#if GAME_GE_1_22
    Cuboidf[] selection = block.GetSelectionBoxes(accessor, Pos);
    Assert.Equal(2, selection.Length);
    Assert.Equal("dial", Assert.IsType<CuboidfWithId>(selection[0]).Id);
#endif
  }

  // Fails when BlockFilledMegastructure does not override GetParticleCollisionBoxes, or the cell
  // without particle boxes answers anything but its collision.
  [Fact]
  public void A_megastructure_principal_answers_its_particle_boxes_else_its_collision() {
    var withKey = new MegaScene(
      """
      {
        "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 0.5, "y2": 0.25, "z2": 0.75 }],
        "particleCollisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 0.25, "y2": 0.5, "z2": 0.25 }]
      }
      """
    );
    Cuboidf key = Assert.Single(
      withKey.Block.GetParticleCollisionBoxes(withKey.Accessor, Pos)
    );
    Assert.Equal(0.5f, key.Y2, 4);

    var without = new MegaScene(Cell);
    Cuboidf plain = Assert.Single(
      without.Block.GetParticleCollisionBoxes(without.Accessor, Pos)
    );
    Assert.Equal(0.25f, plain.Y2, 4);

    var noRow = new MegaScene(null);
    Assert.Same(
      noRow.Block.CollisionBoxes,
      noRow.Block.GetParticleCollisionBoxes(noRow.Accessor, Pos)
    );
  }

  // Fails when a block without a principalCell answers an empty array.
  [Fact]
  public void No_row_keeps_the_block_boxes() {
    var scene = new MegaScene(null);
    MegaBlock block = scene.Block;
    IBlockAccessor accessor = scene.Accessor;

    Assert.Same(block.CollisionBoxes, block.GetCollisionBoxes(accessor, Pos));
    Assert.Null(ControlBoxes.Collision(block, accessor, Pos));
  }

  // Fails when neither CellBoxes.Turned nor ControlBoxes.Compose attaches the control ids after RotatedCopy.
  [Theory]
  [InlineData("ns", 0f, 0f, 0f)]
  [InlineData("we", 0f, 90f, 0f)]
  [InlineData("ud", 90f, 0f, 0f)]
  public void A_one_cell_node_keeps_ids_in_every_orientation(
    string orientation,
    float rotX,
    float rotY,
    float rotZ
  ) {
    var node = Prepare(new PlainNode(), Cell, orientation, null);
    var pivot = new Vec3d(0.5, 0.5, 0.5);

    Cuboidf[] collision = node.GetCollisionBoxes(
      Substitute.For<IBlockAccessor>(),
      Pos
    );

    Cuboidf expected = new Cuboidf(0f, 0f, 0f, 0.5f, 0.25f, 0.75f).RotatedCopy(
      rotX,
      rotY,
      rotZ,
      pivot
    );
    AssertBox(expected, Assert.Single(collision));
#if GAME_GE_1_22
    Cuboidf[] selection = node.GetSelectionBoxes(
      Substitute.For<IBlockAccessor>(),
      Pos
    );
    Cuboidf dial = new Cuboidf(0.1f, 0.5f, 0.2f, 0.4f, 0.9f, 0.6f).RotatedCopy(
      rotX,
      rotY,
      rotZ,
      pivot
    );
    AssertBox(dial, selection[0]);
    Assert.Equal("dial", Assert.IsType<CuboidfWithId>(selection[0]).Id);
#endif
  }

  // Fails when a host node's cell is turned by GetRotations instead of StructureAngle.
  [Theory]
  [InlineData(0)]
  [InlineData(90)]
  [InlineData(180)]
  [InlineData(270)]
  public void A_host_node_turns_its_cell_with_its_fillers(int angle) {
    var node = Prepare(
      new HostNode(),
      Cell,
      "ns",
      ExOrientation.SideFromAngle(angle)
    );
    var row = new Cuboidf(0f, 0f, 0f, 0.5f, 0.25f, 0.75f);

    Cuboidf[] collision = node.GetCollisionBoxes(
      Substitute.For<IBlockAccessor>(),
      Pos
    );

    AssertBox(
      ExOrientation.RotateBoxes([row], angle)[0],
      Assert.Single(collision)
    );
  }

  // Fails when a host node's collision ignores its entity's answer.
  [Fact]
  public void A_host_node_follows_its_principal_entity() {
    var node = Prepare(
      new HostNode(),
      Cell,
      "ns",
      ExOrientation.SideFromAngle(90)
    );
    var accessor = Substitute.For<IBlockAccessor>();
    Cuboidf answer = new(0.2f, 0f, 0.2f, 0.6f, 0.4f, 0.6f);
    var be = new CellEntity {
      Pos = Pos,
      Block = node,
      Answer = new[] { answer },
    };
    accessor.GetBlockEntity(Pos).Returns(be);

    AssertBox(answer, Assert.Single(node.GetCollisionBoxes(accessor, Pos)));
    Assert.Equal(90, ((IFillerHost)node).StructureAngle);
  }

  // Fails when the principal's own collision ignores its entity's answer, or the answer is asked at another cell.
  [Fact]
  public void A_principal_entity_answers_its_own_cell() {
    var scene = new MegaScene(Cell);
    MegaBlock block = scene.Block;
    IBlockAccessor accessor = scene.Accessor;
    Cuboidf answer = new(0.2f, 0f, 0.2f, 0.6f, 0.4f, 0.6f);
    var be = new CellEntity {
      Pos = Pos,
      Block = block,
      Answer = new[] { answer },
    };
    accessor.GetBlockEntity(Pos).Returns(be);

    AssertBox(answer, Assert.Single(block.GetCollisionBoxes(accessor, Pos)));
    Vec3i offset = Assert.Single(be.Asked);
    Assert.Equal(0, offset.X);
    Assert.Equal(0, offset.Y);
    Assert.Equal(0, offset.Z);
  }

#if GAME_GE_1_22
  // Fails when a principal naming parts falls back to the collision body once its only selection hides.
  [Fact]
  public void A_principal_naming_parts_selects_nothing_when_its_controls_hide()
  {
    var scene = new MegaScene(
      DialOnlyCell,
      """[{ "id": "frame", "kind": "part" }, { "id": "dial", "kind": "dial" }]"""
    );
    MegaBlock block = scene.Block;
    IBlockAccessor accessor = scene.Accessor;
    var be = new StatesEntity { Pos = Pos, Block = block };
    accessor.GetBlockEntity(Pos).Returns(be);
    Assert.Single(block.GetSelectionBoxes(accessor, Pos));

    be.States["dial"] = ControlState.Hidden;

    Assert.Empty(block.GetSelectionBoxes(accessor, Pos));
  }
#endif

  // Fails when a row with doors answers cached arrays instead of composing from the door state.
  [Fact]
  public void Principal_doors_follow_state() {
    var scene = new MegaScene(DoorCell);
    MegaBlock block = scene.Block;
    IBlockAccessor accessor = scene.Accessor;
    var be = new StatesEntity { Pos = Pos, Block = block };
    accessor.GetBlockEntity(Pos).Returns(be);

    Cuboidf[] shut = block.GetCollisionBoxes(accessor, Pos);
    be.States["hatch"] = ControlState.Open;
    Cuboidf[] open = block.GetCollisionBoxes(accessor, Pos);

    Assert.Equal(2, shut.Length);
    Assert.Single(open);
  }

  // Fails when Compose stands a door's leaves while the door it is set in is open.
  [Fact]
  public void A_door_within_an_open_door_neither_selects_nor_collides() {
    var scene = new MegaScene(NestedDoorCell);
    MegaBlock block = scene.Block;
    IBlockAccessor accessor = scene.Accessor;
    var be = new StatesEntity { Pos = Pos, Block = block };
    accessor.GetBlockEntity(Pos).Returns(be);

    Cuboidf[] shutCollision = block.GetCollisionBoxes(accessor, Pos);
    Cuboidf[] shutSelection = block.GetSelectionBoxes(accessor, Pos);
    be.States["smalldoor"] = ControlState.Open;
    Cuboidf[] smallOpen = block.GetSelectionBoxes(accessor, Pos);
    be.States["maindoor"] = ControlState.Open;
    Cuboidf[] mainOpenCollision = block.GetCollisionBoxes(accessor, Pos);
    Cuboidf[] mainOpenSelection = block.GetSelectionBoxes(accessor, Pos);

    Assert.Equal(3, shutCollision.Length);
    Assert.Equal(3, shutSelection.Length);
    Assert.Equal(0.75f, shutSelection[1].X2, 4);
    Assert.Equal(0.875f, smallOpen[1].X2, 4);
    Assert.Single(mainOpenCollision);
    Assert.Equal(2, mainOpenSelection.Length);
    Assert.Equal(0.125f, mainOpenSelection[0].X2, 4);
#if GAME_GE_1_22
    Assert.DoesNotContain(
      mainOpenSelection,
      b => b is CuboidfWithId { Id: "smalldoor" }
    );
#endif
  }

  // Fails when the static pair ignores the block's StructureAngle.
  [Theory]
  [InlineData(0)]
  [InlineData(90)]
  [InlineData(180)]
  [InlineData(270)]
  public void The_static_pair_turns_a_plain_principal(int angle) {
    var block = TestBlocks.Configure(
      new Block(),
      "test:plain",
      60,
      ("side", ExOrientation.SideFromAngle(angle))
    );
    block.Attributes = Attributes(Cell);
    var row = new Cuboidf(0f, 0f, 0f, 0.5f, 0.25f, 0.75f);

    Cuboidf[]? collision = ControlBoxes.Collision(
      block,
      Substitute.For<IBlockAccessor>(),
      Pos
    );

    AssertBox(
      ExOrientation.RotateBoxes([row], angle)[0],
      Assert.Single(collision!)
    );
  }

  private const string TurnCell = """
    {
      "collisionBoxes": [{ "x1": 0.4, "y1": 0.6, "z1": 0.4, "x2": 0.6, "y2": 0.9, "z2": 0.6 }],
      "selectionBoxes": [{ "x1": 0.4, "y1": 0.6, "z1": 0.4, "x2": 0.6, "y2": 0.9, "z2": 0.6 }]
    }
    """;

  // Fails when PrecomputeCells turns the cell by GetRotations instead of GetTurnedRotations.
  [Fact]
  public void Turn_CellBoxesTakeTurnedRotation() {
    var node = TestBlocks.Configure(
      new TurnNode(),
      "test:node-ns-w",
      62,
      ("orientation", "ns"),
      ("turn", "w")
    );
    node.Attributes = Attributes(TurnCell);
    node.SetNetworkTypeForTest("straight");
    node.ApplyOrientationForTest("ns");
    node.Precompute();

    Cuboidf box = Assert.Single(
      node.GetCollisionBoxes(Substitute.For<IBlockAccessor>(), Pos)
    );

    Assert.Equal(0.1f, box.X1, 4);
    Assert.Equal(0.4f, box.X2, 4);
    Assert.Equal(0.4f, box.Y1, 4);
    Assert.Equal(0.6f, box.Y2, 4);
  }

  // Fails when PrecomputeRotatedBoxes turns the plain boxes by GetRotations instead of GetTurnedRotations.
  [Fact]
  public void Turn_PlainBoxesTakeTurnedRotation() {
    var node = TestBlocks.Configure(
      new TurnNode(),
      "test:node-ns-w",
      63,
      ("orientation", "ns"),
      ("turn", "w")
    );
    node.CollisionBoxes = [new Cuboidf(0.4f, 0.6f, 0.4f, 0.6f, 0.9f, 0.6f)];
    node.SelectionBoxes = node.CollisionBoxes;
    node.SetNetworkTypeForTest("straight");
    node.ApplyOrientationForTest("ns");
    node.Precompute();

    Cuboidf box = Assert.Single(
      node.GetSelectionBoxes(Substitute.For<IBlockAccessor>(), Pos)
    );

    Assert.Equal(0.1f, box.X1, 4);
    Assert.Equal(0.4f, box.X2, 4);
  }

  // Fails when FallbackStack drops the turn reset and asks for the fallback orientation at the block's own turn.
  [Fact]
  public void Turn_FallbackStackTakesFirstTurn() {
    var registry = new Dictionary<string, Block>();
    foreach (string turn in new[] { "u", "d", "e", "w" })
      registry[$"turnprobe:node-ns-{turn}"] = TestBlocks.Configure(
        new DefNode(),
        $"turnprobe:node-ns-{turn}",
        70,
        ("orientation", "ns"),
        ("turn", turn)
      );
    var world = Substitute.For<IWorldAccessor>();
    world
      .GetBlock(Arg.Any<AssetLocation>())
      .Returns(call =>
        registry.GetValueOrDefault(call.Arg<AssetLocation>().ToString())
      );
    var picked = TestBlocks.Configure(
      new DefNode(),
      "turnprobe:node-ud-n",
      71,
      ("orientation", "ud"),
      ("turn", "n")
    );

    ItemStack stack = picked.OnPickBlock(world, Pos);

    Assert.Equal("turnprobe:node-ns-u", stack.Collectible.Code.ToString());
  }

  // Fails when FallbackStack reads the definitions' turns at every pick, or one block's turns serve another.
  [Fact]
  public void Turn_FallbackStackReadsTheTurnsOncePerBlock() {
    var world = Substitute.For<IWorldAccessor>();
    DefNode Node(int id) =>
      TestBlocks.Configure(
        new DefNode(),
        "turnprobe:node-ud-n",
        id,
        ("orientation", "ud"),
        ("turn", "n")
      );
    DefNode first = Node(72);
    first.OnPickBlock(world, Pos);
    int read = DefNode.Read;

    first.OnPickBlock(world, Pos);
    Assert.Equal(read, DefNode.Read);

    DefNode second = Node(73);
    second.OnPickBlock(world, Pos);
    Assert.True(DefNode.Read > read);
  }

  private static JsonObject Attributes(string? cell, string? controls = null) {
    var attributes = new JObject();
    if (cell != null)
      attributes["principalCell"] = JObject.Parse(cell);
    if (controls != null)
      attributes["controls"] = JArray.Parse(controls);
    return new JsonObject(attributes);
  }

  private static NodeBase Prepare(
    NodeBase blank,
    string cell,
    string orientation,
    string? side
  ) {
    var variants =
      side == null
        ? new[] { ("orientation", orientation) }
        : new[] { ("orientation", orientation), ("side", side) };
    var node = TestBlocks.Configure(blank, "test:node", 61, variants);
    node.Attributes = Attributes(cell);
    node.SetNetworkTypeForTest("straight");
    node.ApplyOrientationForTest(orientation);
    node.Precompute();
    return node;
  }

  private static void AssertBox(Cuboidf expected, Cuboidf actual) {
    Assert.Equal(expected.X1, actual.X1, 4);
    Assert.Equal(expected.Y1, actual.Y1, 4);
    Assert.Equal(expected.Z1, actual.Z1, 4);
    Assert.Equal(expected.X2, actual.X2, 4);
    Assert.Equal(expected.Y2, actual.Y2, 4);
    Assert.Equal(expected.Z2, actual.Z2, 4);
  }

  private sealed class MegaBlock : BlockFilledMegastructure { }

  private sealed class MegaScene {
    public readonly MegaBlock Block;
    public readonly IBlockAccessor Accessor = Substitute.For<IBlockAccessor>();

    public MegaScene(string? cell, string? controls = null) {
      Block = TestBlocks.Configure(new MegaBlock(), "test:mega", 50);
      Block.Attributes = Attributes(cell, controls);
      Block.CollisionBoxes = [Full];
      Block.SelectionBoxes = [Full];
    }
  }

  private abstract class NodeBase : BlockNetworkNode {
    public override string NetworkType => "test";

    public override Dictionary<string, string[]> AllowedOrientations { get; } =
      new() { { "straight", ["ns", "we", "ud"] } };

    protected override string GetFallbackOrientation(string? type) => "ns";

    public void Precompute() => PrecomputeRotatedBoxes();
  }

  private sealed class TurnNode : NodeBase {
    protected override void GetTurnedRotations(
      string orientation,
      string? turn,
      out float rotX,
      out float rotY,
      out float rotZ
    ) {
      base.GetTurnedRotations(orientation, turn, out rotX, out rotY, out rotZ);
      if (turn == "w")
        rotZ = 90;
    }
  }

  private sealed class DefNode : BlockNetworkNode, IExBlockDefProvider {
    public override string NetworkType => "test";

    public static int Read;

    public static IEnumerable<ExBlockDef> Definitions(string domain) =>
      ++Read > 0 && domain == "turnprobe"
        ?
        [
          ExBlockDef
            .Create(domain, "node")
            .VariantGroup("orientation", "ns", "ud")
            .VariantGroup("turn", "u", "d", "n", "s", "e", "w")
            .SkipVariants("*-ns-n", "*-ns-s", "*-ud-u", "*-ud-d"),
        ]
        : [];
  }

  private sealed class PlainNode : NodeBase { }

  private sealed class HostNode : NodeBase, IFillerHost {
    public JsonObject? FillerOffsets => null;
  }

  private sealed class StatesEntity : BlockEntity, IControlStates {
    public readonly Dictionary<string, ControlState> States = [];

    public ControlState? StateOf(string controlId) =>
      States.TryGetValue(controlId, out ControlState state) ? state : null;
  }

  private sealed class CellEntity : BlockEntity, ICellCollision {
    public Cuboidf[]? Answer;
    public readonly List<Vec3i> Asked = [];

    public Cuboidf[]? CollisionAt(Vec3i northOffset, int angle) {
      Asked.Add(northOffset);
      return Answer;
    }
  }
}
