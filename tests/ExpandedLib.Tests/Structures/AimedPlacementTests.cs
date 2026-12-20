#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Recording;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The ghost of a single block that picks its variant and cell by the aim: when it shows, what it asks
/// and what it uploads.</summary>
public class AimedPlacementTests
{
  private static readonly BlockPos Aimed = new(10, 20, 30);

  private readonly TestWorld _world = new();
  private readonly Item _held = new() { Code = new AssetLocation("t:rail") };
  private readonly Block _left = TestBlocks.Configure(
    new Block(),
    "t:rail-left",
    501
  );
  private readonly Block _right = TestBlocks.Configure(
    new Block(),
    "t:rail-right",
    502
  );
  private readonly List<BlockSelection> _asked = [];
  private readonly List<MultiTextureMeshRef> _uploaded = [];
  private AimedPlacement? _answer;

  public AimedPlacementTests()
  {
    _world.Register(_left);
    _world.Register(_right);
    EntityPlayer entity = _world.Player().Entity;
    entity.CameraPos = new Vec3d();
    Capi.World.Player.Entity.Returns(entity);
    Capi.Render.UploadMultiTextureMesh(Arg.Any<MeshData>())
      .Returns(_ =>
      {
        _uploaded.Add(new MultiTextureMeshRef([], []));
        return _uploaded[^1];
      });
    Hold(new ItemStack(_held));
    Aim(Aimed);
  }

  private ICoreClientAPI Capi => _world.ClientApi;

  private void Hold(ItemStack? stack) =>
    Capi.World.Player.InventoryManager.ActiveHotbarSlot.Returns(
      new DummySlot(stack)
    );

  private void Aim(BlockPos? pos) =>
    Capi.World.Player.CurrentBlockSelection.Returns(
      pos == null
        ? null
        : new BlockSelection
        {
          Position = pos.Copy(),
          Face = BlockFacing.UP,
          HitPosition = new Vec3d(0.5, 1, 0.5),
        }
    );

  private void Preview(CollectibleObject held) =>
    AimedPlacement.Preview(
      held,
      Capi,
      (_, selection) =>
      {
        _asked.Add(selection);
        return _answer;
      }
    );

  private JObject? Frame()
  {
    _world.StepClientFrames(0.06f, 1);
    return Assert.Single(PlacingProjections.Of(Capi)).Drawn();
  }

  // Fails when Tick keeps the last aim, the answered cell or variant is not the one drawn, or the refusal is dropped.
  [Fact]
  public void The_ghost_follows_the_answer()
  {
    Preview(_held);
    _answer = new AimedPlacement(_left, Aimed.UpCopy(), null);

    JObject first = Frame()!;
    _answer = new AimedPlacement(_right, Aimed, "taken");
    JObject second = Frame()!;

    Assert.Equal("placement", (string?)first["projection"]);
    Assert.Equal("t:rail-left", (string?)first["code"]);
    Assert.Equal("fits", (string?)first["state"]);
    Assert.Equal([10, 21, 30], first["abs"]!.Values<int>());
    Assert.Equal("t:rail-right", (string?)second["code"]);
    Assert.Equal("refused", (string?)second["state"]);
    Assert.Equal([10, 20, 30], second["abs"]!.Values<int>());
  }

  // Fails when a lost selection or a null answer leaves the last ghost standing.
  [Fact]
  public void The_ghost_goes_when_the_aim_gives_nothing()
  {
    Preview(_held);
    _answer = new AimedPlacement(_left, Aimed, null);
    Assert.NotNull(Frame());

    Aim(null);
    Assert.Null(Frame());

    Aim(Aimed);
    Assert.NotNull(Frame());

    _answer = null;
    Assert.Null(Frame());
  }

  // Fails when the aim is asked with something else in hand, or the old ghost comes back before a new aim is read.
  [Fact]
  public void Another_item_in_hand_asks_nothing_and_shows_nothing()
  {
    Preview(_held);
    _answer = new AimedPlacement(_left, Aimed, null);
    Assert.NotNull(Frame());
    int asked = _asked.Count;

    Hold(new ItemStack(_left));
    Assert.Null(Frame());
    Assert.Null(Frame());
    Assert.Equal(asked, _asked.Count);

    Hold(new ItemStack(_held));
    Assert.Null(Assert.Single(PlacingProjections.Of(Capi)).Drawn());
  }

  // Fails when a held block is asked with the aimed cell instead of the one across the face, or an item with the
  // cell across.
  [Fact]
  public void A_block_is_asked_with_its_placing_cell_and_an_item_with_the_aim()
  {
    Block floor = TestBlocks.Configure(new Block(), "t:floor", 503);
    floor.Replaceable = 0;
    _world.Register(floor);
    _world.Accessor.SetBlock(floor.BlockId, Aimed);

    Preview(_held);
    Frame();
    Assert.Equal(Aimed, _asked.Last().Position);
    Assert.False(_asked.Last().DidOffset);

    Preview(_left);
    Hold(new ItemStack(_left));
    _world.StepClientFrames(0.06f, 1);
    Assert.Equal(Aimed.UpCopy(), _asked.Last().Position);
    Assert.True(_asked.Last().DidOffset);
  }

  // Fails when a frame tesselates or uploads a mesh it already holds, or the client's teardown keeps one.
  [Fact]
  public void Each_variant_is_meshed_once_and_freed_with_the_renderer()
  {
    IRenderer? renderer = null;
    Capi.Event.When(e =>
        e.RegisterRenderer(
          Arg.Any<IRenderer>(),
          Arg.Any<EnumRenderStage>(),
          Arg.Any<string>()
        )
      )
      .Do(ci => renderer = ci.Arg<IRenderer>());
    Preview(_held);

    _answer = new AimedPlacement(_left, Aimed, null);
    _world.StepClientFrames(0.06f, 5);
    Assert.Single(_uploaded);

    _answer = new AimedPlacement(_right, Aimed, null);
    _world.StepClientFrames(0.06f, 5);
    _answer = new AimedPlacement(_left, Aimed, "taken");
    _world.StepClientFrames(0.06f, 5);
    Assert.Equal(2, _uploaded.Count);

    renderer!.Dispose();
    Assert.All(_uploaded, mesh => Assert.True(mesh.Disposed));
  }

  // Fails when an answer's mesh is drawn as its block's mesh, uploaded again on each frame, or kept past the
  // client's teardown.
  [Fact]
  public void A_given_mesh_is_drawn_for_the_block_and_uploaded_once()
  {
    IRenderer? renderer = null;
    Capi.Event.When(e =>
        e.RegisterRenderer(
          Arg.Any<IRenderer>(),
          Arg.Any<EnumRenderStage>(),
          Arg.Any<string>()
        )
      )
      .Do(ci => renderer = ci.Arg<IRenderer>());
    var sent = new List<MeshData>();
    Capi.Render.When(r => r.UploadMultiTextureMesh(Arg.Any<MeshData>()))
      .Do(ci => sent.Add(ci.Arg<MeshData>()));
    var part = new MeshData(4, 6);
    Preview(_held);

    _answer = new AimedPlacement(_left, Aimed, null, part);
    _world.StepClientFrames(0.06f, 5);
    _answer = new AimedPlacement(_left, Aimed, "taken", part);
    _world.StepClientFrames(0.06f, 5);

    Assert.Same(part, Assert.Single(sent));
    renderer!.Dispose();
    Assert.True(Assert.Single(_uploaded).Disposed);
  }
}
#endif
