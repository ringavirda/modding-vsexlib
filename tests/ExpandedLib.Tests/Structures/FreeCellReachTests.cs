#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A filler's boxes over a free cell are selected and collided with where they stand, through the free
/// cell, and answer as the filler; the ray walk is unchanged where nothing reaches.</summary>
[Collection(ExHarmonyCollection.Name)]
public class FreeCellReachTests
{
  private const string Shaft =
    """{ "x1": 0.2, "y1": 0.25, "z1": 0.25, "x2": 0.5, "y2": 0.75, "z2": 0.75 }""";

  // The filler (1,0,0) keeps the lower half and reaches the free cell (2,0,0) with a shaft box.
  private const string Offsets = $$"""
    [
      {
        "x": 1, "y": 0, "z": 0,
        "collisionBoxes": [{ "x1": 0, "y1": 0, "z1": 0, "x2": 1, "y2": 0.5, "z2": 1 }],
        "reach": [{
          "x": 1, "y": 0, "z": 0,
          "collisionBoxes": [{{Shaft}}],
          "selectionBoxes": [{{Shaft}}],
          "controls": [{ "id": "shaft", "box": {{Shaft}} }]
        }]
      }
    ]
    """;

  private static readonly Cuboidf ShaftBox = new(
    0.2f,
    0.25f,
    0.25f,
    0.5f,
    0.75f,
    0.75f
  );

  private static HarmonyFixture Patched() =>
    new("exlibtest.freecellreach", typeof(FreeCellReach).Assembly);

  #region Selection

  // Fails when the walk does not try the reaching cells' boxes in a cell it crosses.
  [Fact]
  public void A_ray_through_the_free_cell_alone_selects_the_reach_box()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20000, 5, 0));

    BlockSelection? sel = scene.Down(0.35);

    Assert.NotNull(sel);
    Assert.Equal(scene.Owner, sel.Position);
    Assert.Same(scene.World.Filler, sel.Block);
    Assert.Equal("shaft", sel.SelectionBoxId);
    Assert.Equal(BlockFacing.UP, sel.Face);
    Assert.Equal(1.35, sel.HitPosition.X, 4);
    Assert.Equal(0.75, sel.HitPosition.Y, 4);
  }

  // Fails when the reach is tried before the free cell's own nearer hit.
  [Fact]
  public void A_nearer_box_in_the_free_cell_wins()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20100, 5, 0));
    Block lid = scene.PlaceInFree(new Cuboidf(0f, 0.8f, 0f, 1f, 0.9f, 1f));

    BlockSelection? sel = scene.Down(0.35);

    Assert.Equal(scene.Free, sel?.Position);
    Assert.Same(lid, sel?.Block);
  }

  // Fails when the free cell's own hit outranks a nearer reach box.
  [Fact]
  public void A_farther_box_in_the_free_cell_loses()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20200, 5, 0));
    scene.PlaceInFree(new Cuboidf(0f, 0f, 0f, 1f, 0.2f, 1f));

    BlockSelection? under = scene.Down(0.35);
    BlockSelection? beside = scene.Down(0.75);

    Assert.Equal(scene.Owner, under?.Position);
    Assert.Equal("shaft", under?.SelectionBoxId);
    Assert.Equal(scene.Free, beside?.Position);
  }

  // Fails when a tie goes to the reach box.
  [Fact]
  public void A_tie_keeps_the_free_cells_own_box()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20300, 5, 0));
    Block shaft = scene.PlaceInFree(ShaftBox);

    BlockSelection? sel = scene.Down(0.35);

    Assert.Equal(scene.Free, sel?.Position);
    Assert.Same(shaft, sel?.Block);
  }

  // Fails when the carrying cell's own step may end on its reach box.
  [Fact]
  public void The_carrying_cell_passes_over_its_reach_box()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20400, 5, 0));
    Block plate = scene.PlaceInFree(new Cuboidf(0f, 0f, 0f, 0.1f, 1f, 1f));

    BlockSelection? sel = scene.Look(
      new Vec3d(scene.Owner.X + 0.05, scene.Owner.Y + 0.6, scene.Owner.Z + 0.5),
      new Vec3d(1, 0, 0)
    );

    Assert.Equal(scene.Free, sel?.Position);
    Assert.Same(plate, sel?.Block);
  }

  // Fails when the postfix drops a cell's own hit away from any reach.
  [Fact]
  public void Rays_elsewhere_select_as_the_unpatched_walk()
  {
    using var scene = new Scene(new BlockPos(20500, 5, 0));
    BlockPos origin = new(20500, 5, 40);
    var random = new System.Random(7);
    for (int i = 0; i < 40; i++)
    {
      float a = random.Next(0, 8) / 8f;
      float b = random.Next(a < 0.875f ? (int)(a * 8) + 1 : 8, 9) / 8f;
      scene.World.Place(
        origin.AddCopy(random.Next(0, 6), random.Next(0, 4), random.Next(0, 6)),
        Plain(i + 300, new Cuboidf(a, 0f, 1f - b, b, b, 1f - a))
      );
    }
    var rays = Enumerable
      .Range(0, 300)
      .Select(_ =>
        (
          From: new Vec3d(
            origin.X - 1.5 + random.NextDouble() * 9,
            origin.Y - 1.5 + random.NextDouble() * 7,
            origin.Z - 1.5 + random.NextDouble() * 9
          ),
          Dir: new Vec3d(
            random.NextDouble() * 2 - 1,
            random.NextDouble() * 2 - 1,
            random.NextDouble() * 2 - 1
          )
        )
      )
      .ToArray();

    string[] before =
    [
      .. rays.Select(r => Describe(scene.Look(r.From, r.Dir))),
    ];
    string[] after;
    using (Patched())
      after = [.. rays.Select(r => Describe(scene.Look(r.From, r.Dir)))];

    Assert.True(FreeCellReach.OwnersOf(scene.Free).Count > 0);
    Assert.Contains(before, d => d != "none");
    Assert.Equal(before, after);
  }

  // Fails when the hit leaves the control id behind.
  [Fact]
  public void The_filler_forwards_the_reach_hit_to_its_principal_with_the_id()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20600, 5, 0));
    BlockSelection sel = scene.Down(0.35)!;
    TestPlayer player = scene.World.Player();

    scene.World.Filler.OnBlockInteractStart(
      scene.World.World,
      player.Player,
      sel
    );

    Assert.Equal("shaft", scene.Host.Started?.SelectionBoxId);
    Assert.Equal(scene.Principal, scene.Host.Started?.Position);
    Assert.Equal(scene.Owner, scene.Host.Clicked);
  }

  // Fails when a reach's offset is not turned with the structure.
  [Fact]
  public void A_turned_structure_reaches_the_turned_cell()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20700, 5, 100), angle: 90);

    Cuboidf turned = ExOrientation.RotateBoxes([ShaftBox], 90)[0];
    BlockSelection? sel = scene.Down(
      (turned.X1 + turned.X2) / 2,
      (turned.Z1 + turned.Z2) / 2
    );

    Assert.Equal(
      ExOrientation.RotateOffset(new Vec3i(2, 0, 0), 90),
      new Vec3i(
        scene.Free.X - scene.Principal.X,
        scene.Free.Y - scene.Principal.Y,
        scene.Free.Z - scene.Principal.Z
      )
    );
    Assert.Equal(scene.Owner, sel?.Position);
    Assert.Equal("shaft", sel?.SelectionBoxId);
  }

  #endregion

  #region Index

  // Fails when the principal's block entity initialising does not index its structure.
  [Fact]
  public void A_principal_entity_initialising_indexes_its_reaches()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(20800, 5, 0), fillers: false);
    var entity = new PrincipalEntity();
    scene.World.Place(scene.Principal, scene.Host, entity);

    Assert.Empty(FreeCellReach.OwnersOf(scene.Free));
    scene.World.Initialize(entity);

    Assert.Equal([scene.Owner], FreeCellReach.OwnersOf(scene.Free));
  }

  // Fails when Forget leaves the structure's cells indexed.
  [Fact]
  public void Forgetting_a_principal_drops_its_reaches()
  {
    using var scene = new Scene(new BlockPos(20900, 5, 0));
    Assert.Equal([scene.Owner], FreeCellReach.OwnersOf(scene.Free));

    FreeCellReach.Forget(scene.Principal);

    Assert.Empty(FreeCellReach.OwnersOf(scene.Free));
  }

  // Fails when a principal is not indexed again under another block of the same angle.
  [Fact]
  public void A_principal_replaced_by_another_block_is_indexed_again()
  {
    using var scene = new Scene(new BlockPos(21000, 5, 0));
    scene.World.Place(scene.Principal, Scene.NewHost(0, 51, reachX: 2));

    FreeCellReach.Track(scene.World.Accessor, scene.Principal);

    Assert.Empty(FreeCellReach.OwnersOf(scene.Free));
    Assert.Equal(
      [scene.Owner],
      FreeCellReach.OwnersOf(scene.Principal.AddCopy(3, 0, 0))
    );
  }

  // Fails when a principal is not indexed again after its block turned.
  [Fact]
  public void A_principal_turned_under_the_same_block_is_indexed_again()
  {
    using var scene = new Scene(new BlockPos(21050, 5, 100));
    scene.Host.Variant["side"] = ExOrientation.SideFromAngle(90);

    FreeCellReach.Track(scene.World.Accessor, scene.Principal);

    Assert.Empty(FreeCellReach.OwnersOf(scene.Free));
    Assert.Single(
      FreeCellReach.OwnersOf(
        scene.Principal.AddCopy(
          ExOrientation.RotateOffset(new Vec3i(2, 0, 0), 90)
        )
      )
    );
  }

  #endregion

  #region Collision

  // Fails when a colliding test that found nothing does not try the reach boxes.
  [Fact]
  public void An_entity_over_the_free_cell_collides_with_the_reach_box()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(21100, 5, 0));
    var tester = new CachingCollisionTester();
    var feet = new Cuboidf(-0.1f, 0f, -0.1f, 0.1f, 1.8f, 0.1f);

    Block? inside = tester.GetCollidingBlock(
      scene.World.Accessor,
      feet,
      new Vec3d(scene.Free.X + 0.35, scene.Free.Y + 0.7, scene.Free.Z + 0.5)
    );
    Block? beside = tester.GetCollidingBlock(
      scene.World.Accessor,
      feet,
      new Vec3d(scene.Free.X + 0.75, scene.Free.Y + 0.7, scene.Free.Z + 0.5)
    );

    Assert.Same(scene.World.Filler, inside);
    Assert.Null(beside);
  }

  // Fails when the terrain box list leaves out a carrying cell outside the walked range.
  [Fact]
  public void A_falling_entity_lands_on_the_reach_box()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(21200, 5, 0));
    var tester = new CachingCollisionTester();
    var entity = new Walker
    {
      World = scene.World.World,
      CollisionBox = new Cuboidf(-0.1f, 0f, -0.1f, 0.1f, 1.8f, 0.1f),
    };
    var at = new EntityPos(
      scene.Free.X + 0.35,
      scene.Free.Y + 0.8,
      scene.Free.Z + 0.5
    );
    at.Motion.Set(0, -0.5, 0);
    tester.NewTick(at);

    var next = new Vec3d();
    tester.ApplyTerrainCollision(entity, at, 1f, ref next);

    Assert.Equal(scene.Free.Y + 0.75, next.Y, 3);
  }

  // Fails when the reach boxes are added again to a list vanilla kept.
  [Fact]
  public void An_unchanged_range_adds_no_reach_box_twice()
  {
    using var fixture = Patched();
    using var scene = new Scene(new BlockPos(21300, 5, 0));
    var tester = new CachingCollisionTester();
    var entity = new Walker
    {
      World = scene.World.World,
      CollisionBox = new Cuboidf(-0.1f, 0f, -0.1f, 0.1f, 1.8f, 0.1f),
    };
    var at = new EntityPos(
      scene.Free.X + 0.35,
      scene.Free.Y + 0.8,
      scene.Free.Z + 0.5
    );
    tester.NewTick(at);
    var next = new Vec3d();

    tester.ApplyTerrainCollision(entity, at, 1f, ref next);
    int first = tester.CollisionBoxList.Count;
    tester.ApplyTerrainCollision(entity, at, 1f, ref next);

    Assert.Equal(1, first);
    Assert.Equal(first, tester.CollisionBoxList.Count);
  }

  #endregion

  #region Fixture

  private static string Describe(BlockSelection? sel) =>
    sel == null
      ? "none"
      : $"{sel.Position} {sel.Face} {sel.SelectionBoxIndex} {sel.SelectionBoxId} "
        + $"{sel.HitPosition.X:F5} {sel.HitPosition.Y:F5} {sel.HitPosition.Z:F5}";

  private static Block Plain(int id, Cuboidf box)
  {
    Block block = TestBlocks.Configure(new Block(), $"test:plain{id}", id);
    block.SelectionBoxes = [box];
    block.CollisionBoxes = [box];
    return block;
  }

  private sealed class Scene : System.IDisposable
  {
    public readonly TestWorld World = new();
    public readonly BlockPos Principal;
    public readonly BlockPos Owner;
    public readonly BlockPos Free;
    public readonly HostBlock Host;
    private readonly IWorldIntersectionSupplier _supplier;

    public Scene(BlockPos principal, int angle = 0, bool fillers = true)
    {
      World.Air.SideSolid = new SmallBoolArray(0);
      Principal = principal;
      Host = NewHost(angle, 50);
      Vec3i owner = ExOrientation.RotateOffset(new Vec3i(1, 0, 0), angle);
      Vec3i free = ExOrientation.RotateOffset(new Vec3i(2, 0, 0), angle);
      Owner = principal.AddCopy(owner.X, owner.Y, owner.Z);
      Free = principal.AddCopy(free.X, free.Y, free.Z);
      if (fillers)
      {
        World.Place(Principal, Host);
        World.PlaceFiller(Owner, null, Principal);
      }
      World.Register(World.Filler);
      _supplier = Substitute.For<IWorldIntersectionSupplier>();
      _supplier.blockAccessor.Returns(World.Accessor);
      _supplier
        .GetBlock(Arg.Any<BlockPos>())
        .Returns(call => World.Accessor.GetBlock(call.Arg<BlockPos>()));
      _supplier
        .GetBlockIntersectionBoxes(Arg.Any<BlockPos>())
        .Returns(call =>
          World
            .Accessor.GetBlock(call.Arg<BlockPos>())
            .GetSelectionBoxes(World.Accessor, call.Arg<BlockPos>())
        );
    }

    public static HostBlock NewHost(int angle, int id, int reachX = 1)
    {
      HostBlock host = TestBlocks.Configure(
        new HostBlock(),
        $"test:reachhost-{angle}",
        id,
        ("side", ExOrientation.SideFromAngle(angle))
      );
      JArray rows = JArray.Parse(Offsets);
      rows[0]["reach"]![0]!["x"] = reachX;
      host.Attributes = new JsonObject(
        new JObject { ["fillerOffsets"] = rows }
      );
      return host;
    }

    public Block PlaceInFree(Cuboidf box)
    {
      Block block = Plain(60, box);
      World.Place(Free, block);
      return block;
    }

    /// <summary>A look straight down into the free cell from two cells above, at
    /// <paramref name="x"/>, <paramref name="z"/> in its units.</summary>
    public BlockSelection? Down(double x, double z = 0.5) =>
      Look(
        new Vec3d(Free.X + x, Free.Y + 2.5, Free.Z + z),
        new Vec3d(0, -1, 0)
      );

    public BlockSelection? Look(Vec3d from, Vec3d dir)
    {
      var test = new AABBIntersectionTest(_supplier);
      return test.GetSelectedBlock(from, from.AddCopy(dir.Normalize().Mul(6)));
    }

    public void Dispose()
    {
      FreeCellReach.Forget(Principal);
      World.Dispose();
    }
  }

  private sealed class HostBlock : Block, IFillerHost, IFillerInteractionTarget
  {
    public BlockSelection? Started;
    public BlockPos? Clicked;

    public JsonObject? FillerOffsets => Attributes?["fillerOffsets"];

    public int StructureAngle => ExOrientation.AngleFromSide(Variant?["side"]);

    public bool OnFillerInteractStart(
      IWorldAccessor world,
      IPlayer byPlayer,
      BlockSelection principalSel,
      BlockPos clickedCell
    )
    {
      Started = principalSel;
      Clicked = clickedCell;
      return true;
    }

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
  }

  private sealed class Walker : Entity
  {
    public Walker()
    {
      Properties = new EntityProperties();
    }
  }

  private sealed class PrincipalEntity : BlockEntity { }

  #endregion
}
#endif
