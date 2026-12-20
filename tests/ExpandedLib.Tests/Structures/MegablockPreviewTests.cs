using System.Linq;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;
using Xunit;
#if GAME_GE_1_22
using ExpandedLib.Recording;
using ExpandedLib.DevTools;
#endif

namespace ExpandedLib.Tests;

/// <summary>The cells the megablock preview shows for a held block item: the footprint at the aimed cell and
/// turn, split into the cells that are clear and the cells the room check refuses.</summary>
public class MegablockPreviewTests {
  private const string Footprint =
    """[{ "x": 1, "y": 0, "z": 0 }, { "x": 0, "y": 1, "z": 0 }]""";

  private static readonly BlockPos Origin = ExOrientableRig.Pos;

  private static string[] Of(
    System.Collections.Generic.IEnumerable<BlockPos> cells
  ) =>
    [
      .. cells
        .Select(p => $"{p.X - Origin.X},{p.Y - Origin.Y},{p.Z - Origin.Z}")
        .Order(),
    ];

  // Fails when the footprint is read for the held variant instead of the variant the player's look picks:
  // looking west still reserves the cell to the east of a north-facing block.
  [Fact]
  public void The_footprint_is_the_one_of_the_turn_the_player_look_picks() {
    var rig = ExOrientableRig.Megablock(Footprint);

    var (north, _) = rig.PreviewLooking("north");
    var (west, _) = rig.PreviewLooking("west");

    Assert.Equal(["0,0,0", "0,1,0", "1,0,0"], Of(north));
    Assert.Equal(["0,0,-1", "0,0,0", "0,1,0"], Of(west));
  }

  // Fails when Footprint reads the turn from ExOrientable alone or PlacedBlock's default returns this: the
  // preview's cells differ from the placement's at e, s and w.
  [Theory]
  [InlineData("north", false)]
  [InlineData("east", false)]
  [InlineData("south", false)]
  [InlineData("west", false)]
  [InlineData("north", true)]
  [InlineData("east", true)]
  [InlineData("south", true)]
  [InlineData("west", true)]
  public void The_preview_fills_the_cells_placement_fills(
    string heading,
    bool network
  ) {
    var rig = network
      ? ExOrientableRig.NetworkMegablock(Footprint)
      : ExOrientableRig.Megablock(Footprint);

    var (clear, refuse) = rig.PreviewLooking(heading);
    Assert.Empty(refuse);
    Assert.True(rig.PlaceLooking(heading));

    Assert.Equal(Of(clear), rig.StandingCells());
  }

  // Fails when AimKey leaves the placed variant out: looking another way turns the footprint of a network-mode
  // block, and the preview would stay on the old cells.
  [Fact]
  public void The_aim_key_changes_with_the_placed_turn() {
    var rig = ExOrientableRig.NetworkMegablock(Footprint);

    string[] keys =
    [
      .. new[] { "north", "east", "south", "west" }.Select(h =>
        rig.AimKeyLooking(h)
      ),
    ];

    Assert.Equal(4, keys.Distinct().Count());
  }

  // Fails when a cell holding a block the filler replaces is reported as refusing.
  [Fact]
  public void A_replaceable_cell_is_clear_and_a_solid_one_is_refused() {
    var rig = ExOrientableRig.Megablock(Footprint);
    rig.World.Place(
      Origin.AddCopy(1, 0, 0),
      TestBlocks.Configure(
        new Block { Replaceable = 6000 },
        "game:tallgrass",
        92
      )
    );
    rig.Occupy(Origin.UpCopy());

    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.Equal(["0,0,0", "1,0,0"], Of(clear));
    Assert.Equal(["0,1,0"], Of(refuse));
  }

  // Fails when the aimed cell is used as the principal although a solid block stands there: the placement
  // goes across the aimed face.
  [Fact]
  public void A_solid_aimed_block_puts_the_footprint_across_the_face() {
    var rig = ExOrientableRig.Megablock(Footprint);
    rig.Occupy(Origin);

    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.Equal(["0,1,0", "0,2,0", "1,1,0"], Of(clear));
    Assert.Empty(refuse);
  }

  // Fails when the aimed face is left out of the key: the footprint across the face moves with it, so the
  // preview would stay on the old cells while the player aims at the same block.
  [Fact]
  public void The_aim_key_changes_with_the_aimed_face() {
    var rig = ExOrientableRig.Megablock(Footprint);

    Assert.NotEqual(
      rig.AimKeyLooking("north", "up"),
      rig.AimKeyLooking("north", "east")
    );
  }

  // Fails when the player's turn token is left out of the key: looking another way turns the footprint.
  [Fact]
  public void The_aim_key_changes_with_the_turn_the_look_picks() {
    var rig = ExOrientableRig.Megablock(Footprint);

    Assert.NotEqual(rig.AimKeyLooking("north"), rig.AimKeyLooking("west"));
  }

  // Fails when Attach returns before registering the held tick for a block that already lists the behaviour.
  [Fact]
  public void A_block_that_lists_the_behaviour_still_gets_the_held_tick() {
    var world = new TestWorld();
    var block = new BlockFilledMegastructure();
    var listed = new CollectibleBehaviorMegablockPreview(block);
    block.CollectibleBehaviors = [listed];

    CollectibleBehaviorMegablockPreview.Attach(block, world.ClientApi);

    world
      .ClientApi.Event.Received(1)
      .RegisterGameTickListener(Arg.Any<System.Action<float>>(), 50, 0);
    Assert.Same(listed, Assert.Single(block.CollectibleBehaviors));
  }

  [Fact]
  public void A_block_that_is_not_a_megablock_shows_nothing() {
    var rig = ExOrientableRig.WithVariants("exlib:plain", "side", ["n"]);

    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.Empty(clear);
    Assert.Empty(refuse);
  }

  private sealed class NoRoom : BlockFilledMegastructure {
    protected override bool HasRoom(IWorldAccessor world, BlockPos pos) =>
      false;
  }

  // Fails when a room check that refuses with no cell to blame leaves the footprint green.
  [Fact]
  public void A_room_check_that_refuses_without_a_cell_turns_the_whole_footprint_red() {
    var rig = ExOrientableRig.WithVariants(
      "exlib:noroom",
      "side",
      ["n"],
      newBlock: () =>
        new NoRoom {
          Attributes = new Vintagestory.API.Datastructures.JsonObject(
            Newtonsoft.Json.Linq.JToken.Parse(
              $$"""{"fillerOffsets":{{Footprint}}}"""
            )
          ),
        }
    );
    rig.World.Register(
      TestBlocks.Configure(
        new BlockStructureFiller(),
        StructureFillers.FillerCode.ToString(),
        90
      )
    );

    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.Empty(clear);
    Assert.Equal(["0,0,0", "0,1,0", "1,0,0"], Of(refuse));
  }

  // Fails when Aim returns the held variant: looking e, s or w still shows the north block.
  [Theory]
  [InlineData("north")]
  [InlineData("east")]
  [InlineData("south")]
  [InlineData("west")]
  public void The_shape_aim_is_the_variant_placement_places(string heading) {
    var rig = ExOrientableRig.Megablock(Footprint);

    ShapeAim? aim = rig.ShapeAimLooking(heading);
    rig.PlaceLooking(heading);

    Assert.Equal(rig.PlacedCode, aim!.Value.Placed.Code.ToString());
  }

  // Fails when Refused is a constant false: an occupied footprint cell shows the ghost unrefused.
  [Fact]
  public void An_occupied_footprint_cell_refuses_the_shape() {
    var rig = ExOrientableRig.Megablock(Footprint);

    Assert.False(rig.ShapeAimLooking("north")!.Value.Refused);
    rig.Occupy(Origin.UpCopy());

    Assert.True(rig.ShapeAimLooking("north")!.Value.Refused);
  }

  // Fails when a solid block in the footprint is named as another structure, or goes unnamed.
  [Fact]
  public void A_solid_block_in_the_footprint_refuses_with_the_room_reason() {
    var rig = ExOrientableRig.Megablock(Footprint);
    rig.Occupy(Origin.UpCopy());

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;

    Assert.True(aim.Refused);
    Assert.Equal(ExlibLang.MegablockRefusedRoom, aim.Reason);
  }

  // Fails when a filler standing on a footprint cell is told as lack of room, since only it names the
  // structure that holds the cell.
  [Fact]
  public void A_filler_of_another_structure_on_a_cell_refuses_with_the_taken_reason() {
    var rig = ExOrientableRig.Megablock(Footprint);
    rig.World.Place(
      Origin.UpCopy(),
      TestBlocks.Configure(new BlockStructureFiller(), "test:other-filler", 93)
    );

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;

    Assert.True(aim.Refused);
    Assert.Equal(ExlibLang.MegablockRefusedTaken, aim.Reason);
  }

  // Fails when the cells the standing machine filled are counted against its own preview: aimed at the
  // principal or a filler, from any face and look, over ten frames, the verdict is refused as taken every time.
  [Theory]
  [InlineData(0, 0, 0)]
  [InlineData(1, 0, 0)]
  [InlineData(0, 1, 0)]
  public void A_standing_machine_previews_one_refused_verdict_over_its_own_cells(
    int x,
    int y,
    int z
  ) {
    var rig = ExOrientableRig.NetworkMegablock(Footprint);
    Assert.True(rig.PlaceLooking("north"));
    foreach (
      BlockPos cell in new[] { Origin.AddCopy(1, 0, 0), Origin.UpCopy() }
    )
      rig.World.Place(
        cell,
        rig.World.Filler,
        new BlockEntityStructureFiller { Principal = Origin.Copy() }
      );
    BlockPos at = Origin.AddCopy(x, y, z);

    foreach (
      string face in new[] { "up", "north", "east", "south", "west", "down" }
    )
      for (int frame = 0; frame < 10; frame++) {
        ShapeAim aim = rig.ShapeAimLooking("north", face, at)!.Value;

        Assert.True(aim.Refused);
        Assert.Equal(ExlibLang.MegablockRefusedTaken, aim.Reason);
      }
  }

  // Fails when StandingOf matches the first code part: a block of another type in the same family, aimed, is
  // told as part of another structure while its footprint is clear.
  [Fact]
  public void A_block_of_another_type_in_the_family_previews_its_footprint() {
    var rig = ExOrientableRig.Megablock(Footprint);
    rig.World.Place(
      Origin,
      TestBlocks.Configure(
        new BlockFilledMegastructure(),
        "exlib:mega-other-e",
        95,
        ("side", "e")
      )
    );

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;
    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.False(aim.Refused);
    Assert.Null(aim.Reason);
    Assert.Empty(refuse);
    Assert.Equal(["0,1,0", "0,2,0", "1,1,0"], Of(clear));
  }

  // Fails when a refusal from a room check that blames no cell carries no reason.
  [Fact]
  public void A_room_check_that_blames_no_cell_refuses_with_the_room_reason() {
    var rig = ExOrientableRig.WithVariants(
      "exlib:noroom",
      "side",
      ["n"],
      newBlock: () =>
        new NoRoom {
          Attributes = new Vintagestory.API.Datastructures.JsonObject(
            Newtonsoft.Json.Linq.JToken.Parse(
              $$"""{"fillerOffsets":{{Footprint}}}"""
            )
          ),
        }
    );
    rig.World.Register(
      TestBlocks.Configure(
        new BlockStructureFiller(),
        StructureFillers.FillerCode.ToString(),
        90
      )
    );

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;

    Assert.True(aim.Refused);
    Assert.Equal(ExlibLang.MegablockRefusedRoom, aim.Reason);
  }

  // Fails when a clear footprint carries a reason.
  [Fact]
  public void A_clear_footprint_has_no_reason() {
    var rig = ExOrientableRig.Megablock(Footprint);

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;

    Assert.False(aim.Refused);
    Assert.Null(aim.Reason);
  }

  // Fails when Joined is a constant true (the "we" neighbour shows joined) or when the HasConnectorAt filter is
  // dropped (the faces without a connector are listed).
  [Fact]
  public void Each_port_is_joined_only_by_a_neighbour_that_couples_back() {
    var rig = ExOrientableRig.PortedMegablock();
    rig.World.RegisterNetwork("test", sys => new StubNetwork(sys));
    BlockPos north = Origin.AddCopy(0, 0, -1);
    rig.World.Place(north, TestNetworkBlock.Create("test", "ns", 101));

    var joined = rig.ShapeAimLooking("north")!.Value.Ports;

    Assert.Equal(
      [
        new PreviewPort(Origin, BlockFacing.NORTH, true),
        new PreviewPort(Origin, BlockFacing.SOUTH, false),
      ],
      joined
    );

    rig.World.Place(north, TestNetworkBlock.Create("test", "we", 102));

    var apart = rig.ShapeAimLooking("north")!.Value.Ports;

    Assert.Equal(
      [
        new PreviewPort(Origin, BlockFacing.NORTH, false),
        new PreviewPort(Origin, BlockFacing.SOUTH, false),
      ],
      apart
    );
  }

  // Fails when Ports reads the principal alone (no ring), draws a filler's ring at the principal cell, reads the
  // port face unturned (east looking west) or reports a filler port joined whatever stands across.
  [Fact]
  public void A_filler_port_rings_its_own_cell_turned_as_placed() {
    var rig = ExOrientableRig.Megablock(
      """[{ "x": 1, "y": 0, "z": 0, "portFace": "e", "portNetwork": "test" }]"""
    );
    rig.World.RegisterNetwork("test", sys => new StubNetwork(sys));

    Assert.Equal(
      [new PreviewPort(Origin.AddCopy(1, 0, 0), BlockFacing.EAST, false)],
      rig.ShapeAimLooking("north")!.Value.Ports
    );
    Assert.Equal(
      [new PreviewPort(Origin.AddCopy(0, 0, -1), BlockFacing.NORTH, false)],
      rig.ShapeAimLooking("west")!.Value.Ports
    );

    rig.World.Place(
      Origin.AddCopy(2, 0, 0),
      TestNetworkBlock.Create("test", "we", 101)
    );

    Assert.Equal(
      [new PreviewPort(Origin.AddCopy(1, 0, 0), BlockFacing.EAST, true)],
      rig.ShapeAimLooking("north")!.Value.Ports
    );
  }

  // Fails when a hosted membership is not read (no ring), a face toward another cell of the footprint is ringed
  // (the pass-through west face toward the principal), or the membership's declared network type is dropped, so
  // the network across never joins it.
  [Fact]
  public void A_hosted_membership_rings_each_face_out_of_the_footprint() {
    var rig = ExOrientableRig.Megablock(
      """
      [{ "x": 1, "y": 0, "z": 0, "behaviors": [{ "code": "test.member", "face": "east",
        "properties": { "networkType": "test", "passThrough": true } }] }]
      """
    );
    rig.World.RegisterNetwork("test", sys => new StubNetwork(sys));
    rig.World.RegisterBlockEntityBehaviorFactory(
      "test.member",
      be => new BEBehaviorNetworkMember(be)
    );

    Assert.Equal(
      [new PreviewPort(Origin.AddCopy(1, 0, 0), BlockFacing.EAST, false)],
      rig.ShapeAimLooking("north")!.Value.Ports
    );

    rig.World.Place(
      Origin.AddCopy(2, 0, 0),
      TestNetworkBlock.Create("test", "we", 101)
    );

    Assert.Equal(
      [new PreviewPort(Origin.AddCopy(1, 0, 0), BlockFacing.EAST, true)],
      rig.ShapeAimLooking("north")!.Value.Ports
    );
  }

  // Fails when a hosted mechanical-power behaviour is not read (no ring), its through face is dropped or a
  // through: false port gets one, or the axle across is asked about the port's own face instead of the face
  // toward it, so the coupled axle shows apart.
  [Fact]
  public void A_hosted_axle_port_rings_its_face_and_its_through_face() {
    var rig = ExOrientableRig.Megablock(
      """
      [{ "x": 1, "y": 0, "z": 0, "behaviors": [{ "code": "test.mp", "face": "north" }] },
       { "x": -1, "y": 0, "z": 0, "behaviors": [{ "code": "test.mp", "face": "north",
         "properties": { "through": false } }] }]
      """
    );
    rig.World.RegisterBlockEntityBehaviorFactory(
      "test.mp",
      be => new BEBehaviorMPFillerPort(be)
    );
    BlockPos east = Origin.AddCopy(1, 0, 0);
    BlockPos west = Origin.AddCopy(-1, 0, 0);

    Assert.Equal(
      [
        new PreviewPort(east, BlockFacing.NORTH, false),
        new PreviewPort(east, BlockFacing.SOUTH, false),
        new PreviewPort(west, BlockFacing.NORTH, false),
      ],
      rig.ShapeAimLooking("north")!.Value.Ports
    );

    rig.World.Place(
      east.NorthCopy(),
      TestBlocks.Configure(new AxleStub(), "exlib:axlestub", 102)
    );

    Assert.Equal(
      [
        new PreviewPort(east, BlockFacing.NORTH, true),
        new PreviewPort(east, BlockFacing.SOUTH, false),
        new PreviewPort(west, BlockFacing.NORTH, false),
      ],
      rig.ShapeAimLooking("north")!.Value.Ports
    );
  }

  /// <summary>An axle on the north-south axis: couples on its south face only.</summary>
  private sealed class AxleStub : Block, IMechanicalPowerBlock {
    public MechanicalNetwork? GetNetwork(IWorldAccessor world, BlockPos pos) =>
      null;

    public bool HasMechPowerConnectorAt(
      IWorldAccessor world,
      BlockPos pos,
      BlockFacing face,
      BlockMPBase forBlock
    ) => face == BlockFacing.SOUTH;

    public void DidConnectAt(
      IWorldAccessor world,
      BlockPos pos,
      BlockFacing face
    ) { }
  }

#if GAME_GE_1_22
  // Fails when Attach does not register the shape preview with the recorder, the drawn cells leave out the
  // footprint, a refused footprint reads as fitting, or a preview whose block is not held is read.
  [Fact]
  public void The_shape_preview_tells_the_recorder_what_it_draws_while_held()
  {
    var rig = ExOrientableRig.PortedMegablock();
    var recorder = new PlayRecorderModSystem();
    rig.World.Mods.Register(recorder);
    rig.World.ClientApi.ModLoader.Returns(rig.World.Mods);

    CollectibleBehaviorMegablockPreview.Attach(rig.Held, rig.World.ClientApi);

    Assert.IsType<MegablockShapePreview>(
      Assert.Single(PlacingProjections.Of(rig.World.ClientApi))
    );

    rig = ExOrientableRig.Megablock(Footprint);
    var shape = new MegablockShapePreview(rig.World.ClientApi, rig.Held);
    TestPlayer player = rig.World.Player();
    player.Entity.Pos.SetPos(Origin.X + 0.5, Origin.Y + 0.5, Origin.Z + 5.5);
    player.Entity.LocalEyePos = new Vec3d(0, 0, 0);
    player.Player.CurrentBlockSelection.Returns(
      new BlockSelection
      {
        Position = Origin.Copy(),
        Face = BlockFacing.UP,
        HitPosition = new Vec3d(0.5, 0.5, 0.5),
      }
    );
    rig.World.ClientApi.World.Player.InventoryManager.ActiveHotbarSlot.Returns(
      new DummySlot(new ItemStack(rig.Held))
    );
    IBlockAccessor blocks = rig.World.World.BlockAccessor;
    rig.World.ClientApi.World.BlockAccessor.Returns(blocks);
    shape.Update(player.Player);

    JObject drawn = shape.Drawn()!;

    Assert.Equal("megablock", (string?)drawn["projection"]);
    Assert.Equal("fits", (string?)drawn["state"]);
    Assert.Null(drawn["line"]);
    Assert.Equal(3, ((JArray)drawn["cells"]!).Count);

    rig.Occupy(Origin.UpCopy());
    shape.Update(player.Player);

    JObject refused = shape.Drawn()!;
    Assert.Equal("refused", (string?)refused["state"]);
    Assert.False(string.IsNullOrEmpty((string?)refused["line"]));

    rig.World.ClientApi.World.Player.InventoryManager.ActiveHotbarSlot.Returns(
      new DummySlot()
    );

    Assert.Null(shape.Drawn());
  }

  // Fails when the recorder's entry places every ring at the principal cell instead of the footprint cell that
  // carries it.
  [Fact]
  public void The_recorder_names_the_cell_of_each_ring()
  {
    var rig = ExOrientableRig.Megablock(
      """[{ "x": 1, "y": 0, "z": 0, "portFace": "e", "portNetwork": "test" }]"""
    );
    var shape = new MegablockShapePreview(rig.World.ClientApi, rig.Held);
    TestPlayer player = rig.World.Player();
    player.Entity.Pos.SetPos(Origin.X + 0.5, Origin.Y + 0.5, Origin.Z + 5.5);
    player.Entity.LocalEyePos = new Vec3d(0, 0, 0);
    player.Player.CurrentBlockSelection.Returns(
      new BlockSelection
      {
        Position = Origin.Copy(),
        Face = BlockFacing.UP,
        HitPosition = new Vec3d(0.5, 0.5, 0.5),
      }
    );
    rig.World.ClientApi.World.Player.InventoryManager.ActiveHotbarSlot.Returns(
      new DummySlot(new ItemStack(rig.Held))
    );
    IBlockAccessor blocks = rig.World.World.BlockAccessor;
    rig.World.ClientApi.World.BlockAccessor.Returns(blocks);
    shape.Update(player.Player);

    JObject ring = (JObject)Assert.Single((JArray)shape.Drawn()!["ports"]!);

    ShapeAim aim = CollectibleBehaviorMegablockPreview
      .Aim(
        rig.World.World,
        rig.Held,
        player.Player,
        player.Player.CurrentBlockSelection
      )!
      .Value;
    PreviewPort port = Assert.Single(aim.Ports);
    Assert.NotEqual(aim.Cell, port.Cell);
    Assert.Equal(
      new JArray(port.Cell.X, port.Cell.Y, port.Cell.Z).ToString(),
      ring["abs"]!.ToString()
    );
    Assert.Equal(port.Face.Code, (string?)ring["face"]);
  }
#endif

  // Fails when PreviewsPlacedShape defaults to false (the filled megastructure gets no renderer) or the renderer
  // branch is made unconditional (the tint-only block gets one).
  [Fact]
  public void A_filled_megastructure_gets_the_shape_renderer_and_a_tint_only_block_does_not() {
    var plain = ExOrientableRig.Megablock("[]");
    var world = new TestWorld();
    var tinted = new Footed();
    int plainBefore = plain.World.ClientRendererCount;
    int tintedBefore = world.ClientRendererCount;

    CollectibleBehaviorMegablockPreview.Attach(
      plain.Held,
      plain.World.ClientApi
    );
    CollectibleBehaviorMegablockPreview.Attach(tinted, world.ClientApi);

    Assert.Equal(plainBefore + 1, plain.World.ClientRendererCount);
    Assert.Equal(tintedBefore, world.ClientRendererCount);
  }

  private sealed class Opted : BlockFilledMegastructure {
    public override bool PreviewsPlacedShape => true;
  }

  // Fails when the hand-assembly check is removed from Attach: the block gets the tick and the renderer.
  [Fact]
  public void A_block_with_a_hand_assembly_spec_gets_no_megablock_preview() {
    var world = new TestWorld();
    var block = new Opted {
      Attributes = new Vintagestory.API.Datastructures.JsonObject(
        Newtonsoft.Json.Linq.JToken.Parse(
          """{"handAssembly":{"tool":"test:wrench","fastener":"test:bolt"}}"""
        )
      ),
    };
    int renderers = world.ClientRendererCount;
    int ticks = world.ClientTickCount;

    CollectibleBehaviorMegablockPreview.Attach(block, world.ClientApi);

    Assert.Equal(renderers, world.ClientRendererCount);
    Assert.Equal(ticks, world.ClientTickCount);
    Assert.Empty(block.CollectibleBehaviors);
  }

  private sealed class Footed : Block, IMegablockFootprint {
    public Block? PlacedBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => this;

    public System.Collections.Generic.List<FillerCell> ReservedCellsAt(
      IWorldAccessor world,
      BlockPos pos
    ) =>
      [
        new FillerCell(pos.AddCopy(1, 0, 0), false, null),
        new FillerCell(pos.AddCopy(0, 1, 0), false, null),
      ];

    public bool HasRoomAt(IWorldAccessor world, BlockPos pos) => true;

    public bool PreviewsPlacedShape => false;

    public bool Claims;

    public bool ClaimsAim(
      IWorldAccessor world,
      IPlayer player,
      BlockSelection selection
    ) => Claims;
  }

  private static (
    System.Collections.Generic.IReadOnlyList<BlockPos> Clear,
    System.Collections.Generic.IReadOnlyList<BlockPos> Refuse
  ) FootprintFor(
    Block held,
    TestWorld world,
    IPlayer player,
    BlockSelection selection
  ) =>
    CollectibleBehaviorMegablockPreview.Footprint(
      world.World,
      held,
      player,
      selection
    );

  private static (
    System.Collections.Generic.IReadOnlyList<BlockPos> Clear,
    System.Collections.Generic.IReadOnlyList<BlockPos> Refuse
  ) FootprintOf(Block held, TestWorld world) =>
    FootprintFor(
      held,
      world,
      world.Player().Player,
      new BlockSelection {
        Position = Origin.Copy(),
        Face = BlockFacing.UP,
        HitPosition = new Vec3d(0.5, 1, 0.5),
      }
    );

  // Fails when Footprint takes only a BlockFilledMegastructure: a block that implements IMegablockFootprint
  // alone gets two empty lists.
  [Fact]
  public void A_block_that_is_not_a_megastructure_previews_the_cells_it_reserves() {
    var world = new TestWorld();
    var held = TestBlocks.Configure(new Footed(), "test:footed", 1);
    world.Register(held);
    world.Register(
      TestBlocks.Configure(
        new BlockStructureFiller(),
        StructureFillers.FillerCode.ToString(),
        90
      )
    );
    world.Place(
      Origin.AddCopy(0, 1, 0),
      TestBlocks.Configure(new Block(), "test:stone", 2)
    );

    var (clear, refuse) = FootprintOf(held, world);

    Assert.Equal(["0,1,0"], Of(refuse));
    Assert.Equal(["0,0,0", "1,0,0"], Of(clear));
  }

  // Fails when Footprint, AimKey or Aim ignore ClaimsAim: a held block whose click acts on the aimed block
  // still previews a placement there.
  [Fact]
  public void A_held_block_whose_click_claims_the_aim_previews_nothing() {
    var world = new TestWorld();
    var held = TestBlocks.Configure(new Footed(), "test:footed", 1);
    world.Register(held);
    world.Register(
      TestBlocks.Configure(
        new BlockStructureFiller(),
        StructureFillers.FillerCode.ToString(),
        90
      )
    );
    var player = world.Player().Player;
    var selection = new BlockSelection {
      Position = Origin.Copy(),
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.5),
    };
    string open = CollectibleBehaviorMegablockPreview.AimKey(
      world.World,
      held,
      player,
      selection
    );
    Assert.NotEmpty(FootprintOf(held, world).Clear);
    Assert.NotNull(
      CollectibleBehaviorMegablockPreview.Aim(
        world.World,
        held,
        player,
        selection
      )
    );

    held.Claims = true;

    var (clear, refuse) = FootprintOf(held, world);
    Assert.Empty(clear);
    Assert.Empty(refuse);
    Assert.Null(
      CollectibleBehaviorMegablockPreview.Aim(
        world.World,
        held,
        player,
        selection
      )
    );
    Assert.NotEqual(
      open,
      CollectibleBehaviorMegablockPreview.AimKey(
        world.World,
        held,
        player,
        selection
      )
    );
  }

  // Fails when Claimed ignores Shift: a sneaking player's click places the block first, yet the preview
  // stays hidden over a block the held block claims.
  [Fact]
  public void A_sneaking_player_previews_the_placement_over_a_claimed_aim() {
    var world = new TestWorld();
    var held = TestBlocks.Configure(new Footed(), "test:footed", 1);
    held.Claims = true;
    world.Register(held);
    world.Register(
      TestBlocks.Configure(
        new BlockStructureFiller(),
        StructureFillers.FillerCode.ToString(),
        90
      )
    );
    var player = world.Player();
    var selection = new BlockSelection {
      Position = Origin.Copy(),
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.5),
    };
    Assert.Empty(FootprintFor(held, world, player.Player, selection).Clear);

    player.Entity.Controls.ShiftKey = true;

    Assert.NotEmpty(FootprintFor(held, world, player.Player, selection).Clear);
    Assert.NotNull(
      CollectibleBehaviorMegablockPreview.Aim(
        world.World,
        held,
        player.Player,
        selection
      )
    );
  }

  // Fails when a block that implements neither interface is read for a footprint.
  [Fact]
  public void A_plain_block_previews_nothing() {
    var world = new TestWorld();
    var held = TestBlocks.Configure(new Block(), "test:plain", 1);
    world.Register(held);

    var (clear, refuse) = FootprintOf(held, world);

    Assert.Empty(clear);
    Assert.Empty(refuse);
  }

  private sealed class Host(bool pose) : Block, IFillerInteractionTarget {
    public Block? Parked;
    public BlockPos? ParkedCell;
    public string? Refusal;

    public bool OnFillerInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) => true;

    public bool OnFillerInteractStep(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) => true;

    public void OnFillerInteractStop(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) { }

    public WorldInteraction[] GetFillerInteractionHelp(
      IWorldAccessor world,
      BlockSelection principalSel,
      IPlayer forPlayer,
      BlockPos clickedCell
    ) => [];

    public bool TakesHeldBlock(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockPos clickedCell
    ) => true;

    public (Block Placed, BlockPos Cell, string? Refusal)? ParkedPose(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection aimed
    ) => pose ? (Parked!, ParkedCell!, Refusal) : null;
  }

  private static (ExOrientableRig Rig, Host Host) HostRig(bool pose) {
    var rig = ExOrientableRig.Megablock(Footprint);
    var host = (Host)
      TestBlocks.Configure(new Host(pose), "test:takinghost", 94);
    host.Parked = rig.Held;
    host.ParkedCell = Origin.AddCopy(0, 0, 3);
    rig.World.Register(host);
    rig.World.Place(Origin, host);
    return (rig, host);
  }

  // Fails when the TakesHeld check is dropped: the preview stands on the cell across the aimed face, not in
  // the pose the host parks the block in.
  [Fact]
  public void A_block_the_aimed_host_takes_previews_in_the_hosts_parked_pose() {
    var (rig, host) = HostRig(pose: true);

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;
    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.Equal(host.ParkedCell, aim.Cell);
    Assert.Same(host.Parked, aim.Placed);
    Assert.False(aim.Refused);
    Assert.Equal(["0,0,3"], Of(clear));
    Assert.Empty(refuse);
  }

  // Fails when a host that takes the block but names no pose falls back to a free placement across the face.
  [Fact]
  public void A_host_that_names_no_pose_draws_nothing() {
    var (rig, _) = HostRig(pose: false);

    Assert.Null(rig.ShapeAimLooking("north"));
    var (clear, refuse) = rig.PreviewLooking("north");
    Assert.Empty(clear);
    Assert.Empty(refuse);
  }

  // Fails when the key leaves the parked cell out: the redrawn ghost would stay where the aim was before.
  [Fact]
  public void The_aim_key_of_a_taking_host_follows_its_pose() {
    var (rig, host) = HostRig(pose: true);
    string before = rig.AimKeyLooking("north");

    host.ParkedCell = Origin.AddCopy(0, 0, 4);

    Assert.NotEqual(before, rig.AimKeyLooking("north"));
  }

  // Fails when Taken ignores Shift: a sneaking player's click places the block first, yet the ghost stays
  // in the host's pose.
  [Fact]
  public void A_sneaking_player_previews_the_free_placement_over_a_taking_host() {
    var (rig, host) = HostRig(pose: true);
    rig.Sneaking = true;

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;

    Assert.NotEqual(host.ParkedCell, aim.Cell);
    Assert.DoesNotContain("0,0,3", Of(rig.PreviewLooking("north").Clear));
  }

  // Fails when the pose's refusal is dropped: the ghost shows a fit where the click is refused.
  [Fact]
  public void A_pose_that_carries_a_refusal_previews_refused_with_its_reason() {
    var (rig, host) = HostRig(pose: true);
    host.Refusal = "game:ingameerror-iiex-ladlewet";

    ShapeAim aim = rig.ShapeAimLooking("north")!.Value;
    var (clear, refuse) = rig.PreviewLooking("north");

    Assert.True(aim.Refused);
    Assert.Equal(host.Refusal, aim.Reason);
    Assert.Empty(clear);
    Assert.Equal(["0,0,3"], Of(refuse));
  }
}
