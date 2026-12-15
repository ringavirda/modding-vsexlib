#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>The mounted piece a machine tool pools through its <c>OnTesselation</c>, drawn through the game's own shape tesselator.</summary>
public sealed class MachineAnchorDrawTests : IDisposable
{
  private static readonly string DrawFixtures = Path.Combine(
    RepoPaths.Root,
    "tests",
    "ExpandedLib.Tests",
    "Harness",
    "Fixtures",
    "draw"
  );

  private static readonly BlockPos Here = new(0, 64, 0);

  private static readonly MachineAnchor Table = new(
    "table",
    new Vector3(6f, 10f, 12f),
    Vector3.Zero,
    1f
  );

  private static readonly MachineAnchor Side = new(
    "side",
    new Vector3(10f, 4f, 2f),
    Vector3.Zero,
    1f
  );

  private static readonly MachineAnchor End = new(
    "end",
    new Vector3(3f, 12f, 9f),
    Vector3.Zero,
    1f
  );

  private static MachineKind Kind = null!;
  private static MachiningJobRegistry Registry = null!;

  private sealed class DrawHost : BlockEntityMachineTool
  {
    protected override MachineKind? Kind => MachineAnchorDrawTests.Kind;

    protected override MachiningJobRegistry Jobs => Registry;
  }

  private readonly TestWorld _w;
  private readonly Item _blank;
  private readonly Item _turned;
  private readonly Item _other;

  public MachineAnchorDrawTests()
  {
    TestLang.Init();
    _w = new TestWorld().ClientAssets("drawfix", DrawFixtures);
    _w.ClientTesselates = true;
    _w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    _blank = Item("drawfix:blank");
    _turned = Item("drawfix:turned");
    _other = Item("drawfix:other");
    Kind = KindWith("table");
    Registry = new MachiningJobRegistry();
    Registry.Contribute(
      MachiningTestData.Set(
        MachiningTestData.Job(
          "turn",
          "drawfix:blank",
          "drawfix:turned",
          material: "castiron"
        )
      )
    );
  }

  public void Dispose() => _w.Dispose();

  private Item Item(string code)
  {
    Item item = _w.RegisterItem(code);
    item.Shape = new CompositeShape
    {
      Base = new AssetLocation("drawfix:oneface"),
    };
    return item;
  }

  private static MachineKind KindWith(
    string? anchor,
    params MachineMount[] mounts
  ) => KindWith(anchor, null, mounts);

  private static MachineKind KindWith(
    string? anchor,
    MachineSpindle? spindle,
    params MachineMount[] mounts
  ) =>
    new(
      "drawfix:lathe",
      10f,
      0f,
      [Table, Side, End],
      [
        new MachineKindStep(
          "turn",
          CutMotion.Rotary,
          822f,
          "cutter",
          anchor,
          null
        ),
      ],
      MachineFeed.Held,
      mounts,
      spindle
    );

  private DrawHost Stand(Item? piece, float rotateY = 0f)
  {
    var block = TestBlocks.Configure(new Block(), "drawfix:lathe", 9201);
    block.DrawType = EnumDrawType.JSON;
    block.Shape = new CompositeShape
    {
      Base = new AssetLocation("drawfix:oneface"),
      rotateY = rotateY,
    };
    var host = new DrawHost();
    _w.Place(Here, block, host);
    _w.Initialize(host);
    if (piece is not null)
      host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
        piece
      );
    return host;
  }

  private static PooledMesh[] Pooled(DrawnCell cell) =>
    [.. cell.Meshes.Where(m => !m.FromBlock)];

  private static (float[] Min, float[] Max) Box(MeshData mesh)
  {
    float[] min = [float.MaxValue, float.MaxValue, float.MaxValue];
    float[] max = [float.MinValue, float.MinValue, float.MinValue];
    for (int i = 0; i < mesh.VerticesCount; i++)
    for (int axis = 0; axis < 3; axis++)
    {
      float v = mesh.xyz[i * 3 + axis];
      min[axis] = Math.Min(min[axis], v);
      max[axis] = Math.Max(max[axis], v);
    }
    return (min, max);
  }

  // The slab's one face is its top, 0.25 above the cell floor; the anchor puts the cell centre at (6,10,12)/16.
  private static void AssertSlabAt(
    MeshData mesh,
    float rotateY,
    MachineAnchor? at = null
  )
  {
    Vector3 origin = (at ?? Table).Origin;
    float[] corners = [-0.5f, 0.5f];
    float cx = origin.X / 16 - 0.5f;
    float cz = origin.Z / 16 - 0.5f;
    double turn = rotateY * Math.PI / 180d;
    double sin = Math.Sin(turn);
    double cos = Math.Cos(turn);
    double[] xs =
    [
      .. corners.SelectMany(a =>
        corners.Select(b => 0.5 + (cx + a) * cos + (cz + b) * sin)
      ),
    ];
    double[] zs =
    [
      .. corners.SelectMany(a =>
        corners.Select(b => 0.5 - (cx + a) * sin + (cz + b) * cos)
      ),
    ];
    var (min, max) = Box(mesh);
    Assert.Equal(xs.Min(), min[0], 3);
    Assert.Equal(xs.Max(), max[0], 3);
    Assert.Equal(origin.Y / 16 - 0.25f, min[1], 3);
    Assert.Equal(origin.Y / 16 - 0.25f, max[1], 3);
    Assert.Equal(zs.Min(), min[2], 3);
    Assert.Equal(zs.Max(), max[2], 3);
  }

  // Fails when the mesh is added at the block origin instead of the anchor, or the block's facing is not applied.
  [Theory]
  [InlineData(0f)]
  [InlineData(90f)]
  [InlineData(180f)]
  [InlineData(270f)]
  public void A_mounted_piece_is_drawn_at_the_anchor_in_every_facing(
    float rotateY
  )
  {
    Stand(_blank, rotateY);

    PooledMesh mounted = Assert.Single(Pooled(DrawnCell.Of(_w, Here)));

    AssertSlabAt(mounted.Mesh, rotateY);
  }

  // Fails when the result is drawn only while a job applies to it, so the cut piece vanishes.
  [Theory]
  [InlineData(0f)]
  [InlineData(90f)]
  [InlineData(180f)]
  [InlineData(270f)]
  public void The_cut_result_is_drawn_at_the_anchor_of_the_step_that_made_it(
    float rotateY
  )
  {
    Stand(_turned, rotateY);

    PooledMesh result = Assert.Single(Pooled(DrawnCell.Of(_w, Here)));

    AssertSlabAt(result.Mesh, rotateY);
  }

  // Fails when a piece no job takes or yields is drawn mounted.
  [Fact]
  public void A_piece_no_job_names_is_not_drawn_mounted()
  {
    Stand(_other);

    Assert.Empty(Pooled(DrawnCell.Of(_w, Here)));
  }

  // Fails when an empty work slot is read as a piece, or pools a mesh.
  [Fact]
  public void An_empty_work_slot_draws_no_piece()
  {
    Stand(null);

    DrawnCell cell = DrawnCell.Of(_w, Here);

    Assert.Null(cell.Threw);
    Assert.Empty(Pooled(cell));
    Assert.False(cell.SkipsBlockMesh);
  }

  // Fails when MountAnchor reads the step's anchor before the piece's mount.
  [Fact]
  public void A_mount_places_the_piece_before_the_step_anchor()
  {
    Kind = KindWith("table", new MachineMount("drawfix:blank", "side"));
    Stand(_blank);

    PooledMesh mounted = Assert.Single(Pooled(DrawnCell.Of(_w, Here)));

    AssertSlabAt(mounted.Mesh, 0f, Side);
  }

  // Fails when the finished piece is drawn at the mount of the item it was cut from.
  [Fact]
  public void A_finished_piece_takes_its_own_mount()
  {
    Kind = KindWith(
      "table",
      new MachineMount("drawfix:blank", "side"),
      new MachineMount("drawfix:turned", "end")
    );
    Stand(_turned);

    PooledMesh result = Assert.Single(Pooled(DrawnCell.Of(_w, Here)));

    AssertSlabAt(result.Mesh, 0f, End);
  }

  // Fails when a step with no anchor still draws the piece.
  [Fact]
  public void A_step_that_names_no_anchor_draws_no_piece()
  {
    Kind = KindWith(null);
    Stand(_blank);

    Assert.Empty(Pooled(DrawnCell.Of(_w, Here)));
  }

  // Fails when the piece is tesselated again at every chunk redraw instead of read from the cache by item code.
  [Fact]
  public void The_pieces_mesh_is_cached_by_item_code()
  {
    Stand(_blank);

    int first = DrawnCell.Of(_w, Here).TextureKeys.Count;
    int second = DrawnCell.Of(_w, Here).TextureKeys.Count;

    Assert.Equal(first - 1, second);
  }

  // Fails when OnTesselation adds the piece of a kind with a spindle too, so it is drawn twice.
  [Fact]
  public void A_spindle_kind_adds_no_piece_to_the_chunk_mesh()
  {
    Kind = KindWith(
      "table",
      new MachineSpindle(EnumAxis.X, new Vector3(0f, 18.5f, 8f), 90f)
    );
    Stand(_blank);

    Assert.Empty(Pooled(DrawnCell.Of(_w, Here)));
  }

  // Fails when every kind takes the renderer, so a kind with no spindle loses its chunk-mesh piece.
  [Fact]
  public void A_kind_without_a_spindle_keeps_the_chunk_mesh_piece()
  {
    Kind = KindWith("table");
    Stand(_blank);

    Assert.Single(Pooled(DrawnCell.Of(_w, Here)));
    Assert.False(MachineToolRenderer.TakesRenderer(Kind));
  }

  // Fails when an unresolved piece is read for its code (mutant: the Collectible test dropped from FindMount).
  [Fact]
  public void An_unresolved_piece_is_drawn_nowhere()
  {
    Kind = KindWith(
      "table",
      new MachineSpindle(EnumAxis.X, new Vector3(0f, 18.5f, 8f), 90f)
    );
    DrawHost host = Stand(_blank);
    Assert.NotNull(host.MountedDraw());

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack();

    Assert.Null(host.MountedDraw());
  }

  // Fails when MountedDraw drops the carrier of the mount that matched the piece.
  [Fact]
  public void A_mount_that_names_a_carrier_returns_it_with_the_piece()
  {
    Kind = KindWith(
      "table",
      new MachineSpindle(EnumAxis.X, new Vector3(0f, 18.5f, 8f), 90f),
      new MachineMount("drawfix:blank", "side", "drawfix:carrier")
    );

    var draw = Stand(_blank).MountedDraw();

    Assert.Equal("drawfix:carrier", draw!.Value.Carrier);
    Assert.Equal("side", draw.Value.Anchor.Name);
  }

  // Fails when MountedDraw returns a carrier for a piece whose mount names none, or for an anchor taken from a step.
  [Theory]
  [InlineData(true)]
  [InlineData(false)]
  public void A_piece_whose_mount_names_no_carrier_returns_none(bool mounted)
  {
    Kind = KindWith(
      "table",
      new MachineSpindle(EnumAxis.X, new Vector3(0f, 18.5f, 8f), 90f),
      mounted
        ? [new MachineMount("drawfix:blank", "side")]
        : [new MachineMount("drawfix:turned", "end", "drawfix:carrier")]
    );

    var draw = Stand(_blank).MountedDraw();

    Assert.NotNull(draw);
    Assert.Null(draw.Value.Carrier);
  }
}
#endif
