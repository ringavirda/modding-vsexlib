#if GAME_GE_1_22
using System;
using ExpandedLib.Blocks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>One press of the use button flips a toggle once however long it is down; a control that takes no
/// press is worked again every restart.</summary>
public class ControlPressTests
{
  private static readonly BlockPos At = new(10, 5, 10);

  // Declines every step of its fillers, as a machine without a held control does.
  private sealed class Machine
    : BlockFilledMegastructure,
      IFillerInteractionTarget
  {
    public bool Open;
    public int Turns;
    private readonly ControlRouter _controls;

    public Machine() =>
      _controls = new ControlRouter()
        .On(
          "door",
          c =>
          {
            ControlPress.Take(c.Player, c.PrincipalSelection.Position);
            Open = !Open;
            return true;
          }
        )
        .On("wheel", c => ++Turns > 0);

    public override bool OnBlockInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection blockSel
    ) => _controls.Route(world, byPlayer, blockSel, null);

    public bool OnFillerInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) => _controls.Route(world, byPlayer, principalSel, clickedCell);

    public bool OnFillerInteractStep(
      float secondsUsed,
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    ) => false;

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
  }

  private sealed class Scene : IDisposable
  {
    public readonly TestWorld World = new();
    public readonly Machine Block;
    public readonly TestPlayer Player;

    public Scene()
    {
      Block = TestBlocks.Configure(new Machine(), "test:machine", 60);
      Block.Attributes = new JsonObject(
        JObject.Parse(
          """
          {
            "fillerOffsets": [{ "x": 1, "y": 0, "z": 0 }, { "x": 2, "y": 0, "z": 0 }],
            "controls": [{ "id": "door", "kind": "door" }, { "id": "wheel", "kind": "control" }]
          }
          """
        )
      );
      World.Place(At, Block);
      World.PlaceFiller(At.AddCopy(1, 0, 0), null, At);
      World.PlaceFiller(At.AddCopy(2, 0, 0), null, At);
      World.World.Side.Returns(EnumAppSide.Server);
      Player = World.Player();
    }

    public BlockSelection Aim(int cell, string id) =>
      new()
      {
        Position = At.AddCopy(cell, 0, 0),
        Face = BlockFacing.UP,
        HitPosition = new Vec3d(0.5, 0.5, 0.5),
        SelectionBoxId = id,
      };

    public bool Start(int cell, string id) =>
      Cell(cell)
        .OnBlockInteractStart(World.World, Player.Player, Aim(cell, id));

    public bool Step(int cell, string id) =>
      Cell(cell)
        .OnBlockInteractStep(1f, World.World, Player.Player, Aim(cell, id));

    public bool Cancel(
      IWorldAccessor world,
      int cell,
      EnumItemUseCancelReason why
    ) =>
      Cell(cell)
        .OnBlockInteractCancel(
          1f,
          world,
          Player.Player,
          Aim(cell, "door"),
          why
        );

    private Block Cell(int cell) =>
      World.Accessor.GetBlock(At.AddCopy(cell, 0, 0));

    public IWorldAccessor Client()
    {
      var world = Substitute.For<IWorldAccessor>();
      world.Side.Returns(EnumAppSide.Client);
      world.BlockAccessor.Returns(World.Accessor);
      return world;
    }

    public void Dispose() => World.Dispose();
  }

  // Fails when the step of the filler (cell 1) or of the megablock base (cell 0) does not ask ControlPress.Holds,
  // and when the release leaves the press.
  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  public void A_held_toggle_flips_once_and_the_next_press_flips_it_back(
    int cell
  )
  {
    using var scene = new Scene();

    Assert.Equal(1, scene.Player.HoldButton(scene.Aim(cell, "door"), 3f));
    Assert.True(scene.Block.Open);
    Assert.Equal(1, scene.Player.HoldButton(scene.Aim(cell, "door"), 3f));
    Assert.False(scene.Block.Open);
  }

  // Fails when a press is held without being taken.
  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  public void A_control_that_takes_no_press_repeats(int cell)
  {
    using var scene = new Scene();

    scene.Player.HoldButton(scene.Aim(cell, "door"), 1f);
    scene.Player.HoldButton(scene.Aim(cell, "wheel"), 3f);

    Assert.Equal(13, scene.Block.Turns);
  }

  // Fails when Route or the filler's start leaves the press of a click whose stop never came.
  [Theory]
  [InlineData(0)]
  [InlineData(1)]
  public void A_new_start_ends_the_press_before_it(int cell)
  {
    using var scene = new Scene();
    Assert.True(scene.Start(cell, "door"));
    Assert.True(scene.Step(cell, "door"));

    Assert.True(scene.Start(cell, "wheel"));

    Assert.False(scene.Step(cell, "wheel"));
  }

  // Fails when Holds does not compare the slot.
  [Fact]
  public void Another_hotbar_slot_ends_the_press()
  {
    using var scene = new Scene();
    scene.Start(1, "door");
    Assert.True(scene.Step(1, "door"));

    scene.Player.Player.InventoryManager.ActiveHotbarSlotNumber.Returns(7);

    Assert.False(scene.Step(1, "door"));
  }

  // Fails when the client's Relatch does not test the aim's cell against the structure.
  [Fact]
  public void On_the_client_the_press_goes_on_across_the_machine_and_ends_off_it()
  {
    using var scene = new Scene();
    IWorldAccessor client = scene.Client();
    scene.Start(1, "door");

    BlockSelection aim = scene.Aim(2, "door");
    scene.Player.Player.CurrentBlockSelection.Returns(aim);
    Assert.False(scene.Cancel(client, 1, EnumItemUseCancelReason.MovedAway));
    Assert.Equal(
      aim.Position,
      scene.Player.Player.Entity.Controls.HandUsingBlockSel.Position
    );
    Assert.True(scene.Step(2, "door"));

    BlockSelection off = scene.Aim(5, "door");
    scene.Player.Player.CurrentBlockSelection.Returns(off);
    Assert.True(scene.Cancel(client, 2, EnumItemUseCancelReason.MovedAway));
    Assert.False(scene.Step(2, "door"));
  }

  // Fails when the filler does not name the cell the press began on, or the server's Relatch does not move it.
  [Fact]
  public void On_the_server_a_cancel_naming_a_new_cell_is_a_crossing_and_the_held_cell_a_leaving()
  {
    using var scene = new Scene();
    scene.Start(1, "door");

    Assert.False(
      scene.Cancel(scene.World.World, 2, EnumItemUseCancelReason.MovedAway)
    );
    Assert.True(scene.Step(2, "door"));
    Assert.True(
      scene.Cancel(scene.World.World, 2, EnumItemUseCancelReason.MovedAway)
    );
    Assert.False(scene.Step(2, "door"));

    scene.Start(1, "door");
    Assert.True(
      scene.Cancel(scene.World.World, 1, EnumItemUseCancelReason.MovedAway)
    );
  }
}
#endif
