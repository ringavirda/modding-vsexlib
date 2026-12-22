using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Casting;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Testing;
using Newtonsoft.Json;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Casting;

/// <summary>What the sand station hands the client: the sand mesh it pools, the renderer of the impression's metal and the
/// feed surface. The client is a substitute whose mesh cache holds the meshes a tesselation would build.
/// Shares the process-wide <see cref="CastingStationRegistry.Shared"/>.</summary>
[Collection("WorldState")]
public class SandStationDrawTests : IDisposable {
  public void Dispose() => CastingStationRegistry.ResetForWorld();

  private sealed class FeedStation : BlockEntitySandStation {
    protected internal override IReadOnlyList<Cuboidf> FeedSurfaces =>
      [new Cuboidf(6f, 2f, 0f, 10f, 4f, 3f)];
  }

  private sealed class TwinTapStation : BlockEntitySandStation {
    protected internal override string? TapPrefix(int face) =>
      face == 1 ? "Tap2" : null;
  }

  private sealed class CountedStation : BlockEntitySandStation {
    public int Redraws;

    public override void MarkDirty(
      bool redrawOnClient = false,
      IPlayer? skipPlayer = null
    ) {
      if (redrawOnClient)
        Redraws++;
      base.MarkDirty(redrawOnClient, skipPlayer);
    }
  }

  private sealed class RunStation : BlockEntitySandStation {
    public float Fill;

    private static Cuboidf[] Row(float z) =>
      [
        new Cuboidf(0f, 2f, z, 4f, 3f, z + 1f),
        new Cuboidf(4f, 2f, z, 8f, 3f, z + 1f),
        new Cuboidf(8f, 2f, z, 12f, 3f, z + 1f),
      ];

    protected internal override IReadOnlyList<Cuboidf> FeedSurfacesOf(
      int face
    ) => Row(face * 4f);

    protected internal override string? TapPrefix(int face) =>
      face == 1 ? "Tap2" : null;

    protected internal override float FeedFill => Fill;

    protected internal override string? FeedMetalCode => SandStationScene.Metal;
  }

  private sealed class ForcedFeedStation : BlockEntitySandStation {
    protected internal override IReadOnlyList<Cuboidf> FeedSurfaces =>
      [new Cuboidf(6f, 2f, 0f, 10f, 4f, 3f)];

    protected internal override bool FeedShown => true;
    protected internal override string? FeedMetalCode => SandStationScene.Metal;
    protected internal override float FeedTemperature => 1100f;
  }

  private sealed class Client {
    public ICoreClientAPI Api { get; } = Substitute.For<ICoreClientAPI>();
    public Dictionary<string, object> Cache { get; } = [];
    public List<IRenderer> Renderers { get; } = [];
    public List<IRenderer> Unregistered { get; } = [];

    public Client(SandStationScene scene) {
      Api.Side.Returns(EnumAppSide.Client);
      ((ICoreAPI)Api).World.Returns(scene.World.World);
      ((ICoreAPI)Api).ObjectCache.Returns(Cache);
      Api.Event.When(e =>
          e.RegisterRenderer(
            Arg.Any<IRenderer>(),
            Arg.Any<EnumRenderStage>(),
            Arg.Any<string>()
          )
        )
        .Do(ci => Renderers.Add(ci.Arg<IRenderer>()));
      Api.Event.When(e =>
          e.UnregisterRenderer(Arg.Any<IRenderer>(), Arg.Any<EnumRenderStage>())
        )
        .Do(ci => Unregistered.Add(ci.Arg<IRenderer>()));
      scene.Entity.Api = Api;
    }

    public MeshData Seed(
      BlockEntitySandStation be,
      string shape,
      int pressed,
      string unjoined = ""
    ) {
      var mesh = new MeshData(4, 6);
      Cache[$"exlib:mesh:{be.Block.Code}|{shape}|{pressed}|{unjoined}"] = mesh;
      return mesh;
    }
  }

  private static (SandStationScene Scene, Client Client) Impressed(
    int units = 100,
    int share = 0,
    Func<BlockEntitySandStation>? make = null
  ) {
    var scene = SandStationScene.Build(make: make);
    Assert.True(
      scene.Interact(scene.PatternStack("plate", units, share: share))
    );
    return (scene, new Client(scene));
  }

  private static ITerrainMeshPool Pool(List<MeshData> added) {
    var pool = Substitute.For<ITerrainMeshPool>();
    pool.When(p => p.AddMeshData(Arg.Any<MeshData>(), Arg.Any<int>()))
      .Do(ci => added.Add(ci.Arg<MeshData>()));
    pool.When(p => p.AddMeshData(Arg.Any<MeshData>()))
      .Do(ci => added.Add(ci.Arg<MeshData>()));
    return pool;
  }

  // Fails when a rammed, unimpressed station draws anything but the kind's base sand.
  [Fact]
  public void A_rammed_station_tesselates_the_kinds_base_sand() {
    var scene = SandStationScene.Build();
    var client = new Client(scene);
    MeshData sand = client.Seed(scene.Entity, "test:casting/base", 0);
    var added = new List<MeshData>();

    scene.Entity.OnTesselation(Pool(added), Substitute.For<ITesselatorAPI>());

    Assert.Same(sand, Assert.Single(added.Distinct()));
  }

  // Fails when FillingShape returns the base after an imprint.
  [Fact]
  public void An_impressed_station_tesselates_the_impression_pruned_to_pressed() {
    var (scene, client) = Impressed();
    client.Seed(scene.Entity, "test:casting/base", 1);
    MeshData impression = client.Seed(scene.Entity, "test:casting/plate", 1);
    var added = new List<MeshData>();

    scene.Entity.OnTesselation(Pool(added), Substitute.For<ITesselatorAPI>());

    Assert.Same(impression, Assert.Single(added.Distinct()));
  }

  // Fails when the pressed count is left out of the mesh key: a second piece draws the first piece's mesh.
  [Fact]
  public void The_mesh_follows_the_pieces_pressed() {
    var scene = SandStationScene.Build();
    Assert.True(scene.Interact(scene.PatternStack("plate", pieces: 2)));
    Assert.True(scene.Interact(scene.PatternStack("plate", pieces: 2)));
    var client = new Client(scene);
    MeshData one = client.Seed(scene.Entity, "test:casting/plate", 1);
    MeshData two = client.Seed(scene.Entity, "test:casting/plate", 2);
    var added = new List<MeshData>();

    scene.Entity.OnTesselation(Pool(added), Substitute.For<ITesselatorAPI>());

    Assert.Same(two, Assert.Single(added.Distinct()));
    Assert.NotSame(one, two);
  }

  // Fails when the second tap is drawn with no molten cell across its launder face, or left out with one.
  [Fact]
  public void The_second_tap_is_drawn_only_across_a_molten_cell() {
    var scene = SandStationScene.Build(
      make: () => new TwinTapStation(),
      launderFaces: """[{ "z": -4, "turns": 2 }]"""
    );
    Assert.True(scene.Interact(scene.PatternStack("plate", 100)));
    var client = new Client(scene);
    MeshData alone = client.Seed(scene.Entity, "test:casting/plate", 1, "Tap2");
    MeshData joined = client.Seed(scene.Entity, "test:casting/plate", 1);
    var added = new List<MeshData>();

    scene.Tick();
    scene.Entity.OnTesselation(Pool(added), Substitute.For<ITesselatorAPI>());
    Assert.Same(alone, Assert.Single(added.Distinct()));

    added.Clear();
    scene.Launder(60, 1300f, BlockFacing.NORTH, new Vec3i(0, 0, -4));
    scene.Tick();
    scene.Entity.OnTesselation(Pool(added), Substitute.For<ITesselatorAPI>());
    Assert.Same(joined, Assert.Single(added.Distinct()));
  }

  // Fails when a sync of cooling metal or a longer feed gap redraws the chunk (mutant: MarkDirty(true) on every sync),
  // and when a newly seated piece does not (mutant: Pressed left out of DrawnState).
  [Fact]
  public void A_sync_redraws_only_when_the_mesh_changed() {
    var scene = SandStationScene.Build(make: () => new CountedStation());
    Assert.True(scene.Interact(scene.PatternStack("plate", pieces: 2)));
    var station = (CountedStation)scene.Entity;
    var tree = new TreeAttribute();
    station.ToTreeAttributes(tree);
    station.Initialize(new Client(scene).Api);
    station.Redraws = 0;

    for (int second = 1; second <= 20; second++) {
      tree.SetInt("mc_amount", 50);
      tree.SetString("mc_type", SandStationScene.Metal);
      tree.SetFloat("mc_temp", 1300f - 7f * second);
      tree.SetFloat("cc_feedgap", second);
      station.FromTreeAttributes(tree, scene.World.World);
    }
    Assert.Equal(1300f - 140f, scene.Molten.CellTemperature);
    Assert.Equal(0, station.Redraws);

    tree.SetInt("cc_pressed", 2);
    station.FromTreeAttributes(tree, scene.World.World);
    Assert.Equal(1, station.Redraws);
  }

  // The fill ratio of a full piece of the 3-voxel cavity the plate pattern presses: its metal stands at the brim.
  private const float FullRatio = (3f - MoldFeedRun.Freeboard) / 3f;

  private static MoltenSurfaceRenderer Surface(Client client) =>
    Assert.IsType<MoltenSurfaceRenderer>(Assert.Single(client.Renderers));

  // Fails when the feed renderer ignores the FeedShown, FeedMetalCode and FeedTemperature overrides.
  [Fact]
  public void A_subclass_drives_the_feed_surface_through_the_feed_state() {
    var (scene, client) = Impressed(
      share: 10,
      make: () => new ForcedFeedStation()
    );

    scene.Entity.Initialize(client.Api);

    MoltenSurfaceRenderer feed = Assert.IsType<MoltenSurfaceRenderer>(
      client.Renderers[^1]
    );
    Assert.Equal(1f, feed.FillRatio);
    Assert.Equal(1100f, feed.Temperature);
    Assert.Equal(
      SandStationScene.Metal,
      feed.MetalStack!.Collectible.Code.ToString()
    );
  }

  private static ShapeElement Group(string name, params ShapeElement[] kids) =>
    new() { Name = name, Children = kids };

  // The element paths of the shape the station of one pressed plate of two hands the tesselator for the filling.
  private static string[] Tesselated(params ShapeElement[] filling) {
    var scene = SandStationScene.Build();
    Assert.True(scene.Interact(scene.PatternStack("plate", pieces: 2)));
    var client = new Client(scene);
    scene.Entity.Block.Shape = new CompositeShape();
    var asset = Substitute.For<IAsset>();
    asset
      .ToObject<Shape>(Arg.Any<JsonSerializerSettings?>())
      .Returns(new Shape { Elements = filling });
    client
      .Api.Assets.TryGet(
        Arg.Is<AssetLocation>(l =>
          l.ToString() == "test:shapes/casting/plate.json"
        )
      )
      .Returns(asset);
    Shape? tesselated = null;
    var tesselator = Substitute.For<ITesselatorAPI>();
    tesselator
      .When(t =>
        t.TesselateShape(
          Arg.Any<string>(),
          Arg.Any<Shape>(),
          out Arg.Any<MeshData>(),
          Arg.Any<ITexPositionSource>(),
          Arg.Any<Vec3f>(),
          Arg.Any<int>(),
          Arg.Any<byte>(),
          Arg.Any<byte>(),
          Arg.Any<int?>(),
          Arg.Any<string[]>()
        )
      )
      .Do(ci => {
        tesselated = ci.ArgAt<Shape>(1);
        ci[2] = new MeshData(4, 6);
      });

    scene.Entity.OnTesselation(Pool([]), tesselator);

    Assert.NotNull(tesselated);
    return [.. ExShapeElements.AllPaths(tesselated)];
  }

  // Fails when BuildFillingMesh hands the tesselator the whole shape instead of the one pruned to the pressed pieces.
  [Fact]
  public void An_uncached_impression_is_tesselated_pruned_to_the_pressed_pieces() {
    string[] paths = Tesselated(
      Group("Piece1", Group("Bedded", new ShapeElement { Name = "Core1" })),
      Group("Piece2", Group("Bedded", new ShapeElement { Name = "Core2" }))
    );

    Assert.Contains("Piece1/Bedded/Core1", paths);
    Assert.DoesNotContain("Piece2/Bedded/Core2", paths);
  }

  // Fails when the filling's metal reaches the tesselator: with faces of its own it stands in the open mould as a solid.
  [Fact]
  public void The_metal_of_a_filling_is_never_tesselated() {
    var piece = new ShapeElement {
      Name = "Piece1",
      From = [2, 1, 2],
      To = [14, 3, 14],
      FacesResolved =
      [
        .. Enumerable.Range(0, 6).Select(_ => new ShapeElementFace()),
      ],
    };

    string[] paths = Tesselated(
      new ShapeElement { Name = "Bed" },
      Group(FillingShape.MetalGroup, piece)
    );

    Assert.Equal(["Bed"], paths);
  }

  // Fails when the fill ratio is fixed instead of the cell's amount over its capacity.
  [Fact]
  public void The_impression_surface_fills_with_the_cell_amount_over_its_capacity() {
    var (scene, client) = Impressed();
    scene.Pour(50, 1300f);

    scene.Entity.Initialize(client.Api);

    MoltenSurfaceRenderer surface = Surface(client);
    Assert.Equal(0.5f * FullRatio, surface.FillRatio, 0.001f);
    Assert.Equal(1300f, surface.Temperature);
    Assert.Equal(
      SandStationScene.Metal,
      surface.MetalStack!.Collectible.Code.ToString()
    );
  }

  // Fails when the renderer is built over one box: the first piece's metal drops out once two are pressed.
  [Fact]
  public void The_surface_covers_every_pressed_piece() {
    var scene = SandStationScene.Build();
    Assert.True(scene.Interact(scene.PatternStack("plate", pieces: 2)));
    Assert.True(scene.Interact(scene.PatternStack("plate", pieces: 2)));
    var client = new Client(scene);
    var meshes = new List<MeshData>();
    client
      .Api.Render.When(r => r.UploadMesh(Arg.Any<MeshData>()))
      .Do(ci => meshes.Add(ci.Arg<MeshData>()));

    scene.Entity.Initialize(client.Api);

    Assert.Equal(2, meshes.Count);
    Assert.All(meshes, m => Assert.Equal(4, m.VerticesCount));
  }

  // Fails when every piece shares one level (the cell's amount over its capacity) instead of its own fill.
  [Fact]
  public void Each_pressed_piece_draws_its_own_fill() {
    var scene = SandStationScene.Build();
    Assert.True(scene.Interact(scene.PatternStack("plate", 100, pieces: 2)));
    Assert.True(scene.Interact(scene.PatternStack("plate", 100, pieces: 2)));
    var client = new Client(scene);
    scene.Pour(150, 1300f);

    scene.Entity.Initialize(client.Api);

    MoltenSurfaceRenderer[] pieces =
    [
      .. client.Renderers.Cast<MoltenSurfaceRenderer>(),
    ];
    Assert.Equal(2, pieces.Length);
    Assert.Equal(FullRatio, pieces[0].FillRatio, 0.001f);
    Assert.Equal(0.5f * FullRatio, pieces[1].FillRatio, 0.001f);
  }

  private static RunStation RunScene(
    out SandStationScene scene,
    out Client client
  ) {
    scene = SandStationScene.Build(
      make: () => new RunStation(),
      launderFaces: """[{ "z": -4, "turns": 2 }]"""
    );
    Assert.True(scene.Interact(scene.PatternStack("plate", 100)));
    client = new Client(scene);
    scene.Entity.Initialize(client.Api);
    return (RunStation)scene.Entity;
  }

  private static void Redraw(BlockEntitySandStation be) =>
    ReflectionHelpers.Invoke(be, "UpdateFeedRenderer");

  private static float[] Ratios(Client client) =>
    [
      .. client
        .Renderers.Skip(1)
        .Cast<MoltenSurfaceRenderer>()
        .Select(r => r.FillRatio),
    ];

  // Fails when a tap's feed surfaces are drawn while the tap is not: the unjoined face keeps its metal.
  [Fact]
  public void A_feed_face_is_drawn_only_with_its_tap() {
    var station = RunScene(out var scene, out var client);
    station.Fill = 1f;

    Redraw(station);
    Assert.Equal([1f, 1f, 1f, 0f, 0f, 0f], Ratios(client));

    scene.Launder(60, 1300f, BlockFacing.NORTH, new Vec3i(0, 0, -4));
    scene.Tick();
    Redraw(station);
    Assert.Equal([1f, 1f, 1f, 1f, 1f, 1f], Ratios(client));
  }

  // Fails when the surfaces of a face fill together instead of one after another in flow order.
  [Theory]
  [InlineData(0f, 0f, 0f, 0f)]
  [InlineData(0.5f, 1f, 0.5f, 0f)]
  [InlineData(0.75f, 1f, 1f, 0.25f)]
  [InlineData(1f, 1f, 1f, 1f)]
  public void A_feed_face_fills_its_surfaces_in_order(
    float fill,
    float first,
    float second,
    float third
  ) {
    var station = RunScene(out _, out var client);
    station.Fill = fill;

    Redraw(station);

    Assert.Equal(
      [first, second, third],
      Ratios(client).Take(3).Select(r => MathF.Round(r, 2))
    );
  }

  private const string Boxes = """
    { "x1": 1, "y1": 1, "z1": 3, "x2": 3, "y2": 4, "z2": 13 },
    { "x1": 6, "y1": 1, "z1": 3, "x2": 8, "y2": 4, "z2": 13 },
    { "x1": 11, "y1": 1, "z1": 3, "x2": 13, "y2": 4, "z2": 13 }
    """;

  private static (
    SandStationScene Scene,
    Client Client,
    List<MeshData> Meshes
  ) Grouped(string cavity, int pieces, int presses) {
    var scene = SandStationScene.Build();
    for (int i = 0; i < presses; i++)
      Assert.True(
        scene.Interact(
          scene.PatternStack("plate", pieces: pieces, cavityJson: cavity)
        )
      );
    var client = new Client(scene);
    var meshes = new List<MeshData>();
    client
      .Api.Render.When(r => r.UploadMesh(Arg.Any<MeshData>()))
      .Do(ci => meshes.Add(ci.Arg<MeshData>()));
    return (scene, client, meshes);
  }

  // Fails when the bounds box is drawn in place of the piece's three boxes: four vertices, one quad across the gaps.
  [Fact]
  public void The_surface_of_a_three_box_piece_is_three_quads_with_none_between() {
    var (scene, client, meshes) = Grouped($"[{Boxes}]", 1, 1);
    scene.Pour(50, 1300f);

    scene.Entity.Initialize(client.Api);

    MeshData mesh = Assert.Single(meshes);
    Assert.Equal(12, mesh.VerticesCount);
    float[] xs = [.. Enumerable.Range(0, 12).Select(i => mesh.xyz[i * 3])];
    Assert.Equal(
      [1f, 3f, 6f, 8f, 11f, 13f],
      xs.Select(x => x * 16f).Select(x => MathF.Round(x)).Distinct().Order()
    );
    Assert.DoesNotContain(xs, x => x * 16f > 3.5f && x * 16f < 5.5f);
    Assert.Equal(0.5f * FullRatio, Surface(client).FillRatio, 0.001f);
  }

  // Fails when a pressed piece's boxes are cut to its bounds: the second press adds one quad and the first stays one quad.
  [Fact]
  public void Every_box_of_a_pressed_piece_takes_metal() {
    string cavity =
      $"[{Boxes}], {{ \"x1\": 1, \"y1\": 5, \"z1\": 1, \"x2\": 13, \"y2\": 8, \"z2\": 2 }}";
    var (scene, client, meshes) = Grouped(cavity, 2, 2);

    scene.Entity.Initialize(client.Api);

    Assert.Equal([12, 4], meshes.Select(m => m.VerticesCount));
  }

  // Fails when the feed surface shows with no metal in the pieces or stays drawn once they are full, the head included.
  [Fact]
  public void The_feed_surface_shows_only_while_the_pieces_fill() {
    var (scene, client) = Impressed(share: 10, make: () => new FeedStation());
    scene.Entity.Initialize(client.Api);
    MoltenSurfaceRenderer feed = Assert.IsType<MoltenSurfaceRenderer>(
      client.Renderers[^1]
    );
    Assert.Equal(0f, feed.FillRatio);

    scene.Pour(40, 1300f);
    ReflectionHelpers.Invoke(scene.Entity, "UpdateFeedRenderer");
    Assert.Equal(1f, feed.FillRatio);

    scene.Pour(60, 1300f);
    ReflectionHelpers.Invoke(scene.Entity, "UpdateFeedRenderer");
    Assert.Equal(0f, feed.FillRatio);

    scene.Pour(5, 1300f);
    ReflectionHelpers.Invoke(scene.Entity, "UpdateFeedRenderer");
    Assert.Equal(0f, feed.FillRatio);
  }

  private static (
    SandStationScene Scene,
    Client Client,
    MoltenSurfaceRenderer Feed
  ) Standing(out SandStationScene.LaunderCell canal) {
    var (scene, client) = Impressed(share: 10, make: () => new FeedStation());
    canal = scene.Launder(30, 1250f);
    scene.Entity.Initialize(client.Api);
    return (
      scene,
      client,
      Assert.IsType<MoltenSurfaceRenderer>(client.Renderers[^1])
    );
  }

  // Fails when the tap draws nothing of the metal standing in the canal across its face: the inlet stays dark
  // beside a lit canal, or keeps drawing once the canal has drained.
  [Fact]
  public void The_tap_shows_the_canals_standing_metal_while_it_holds_metal() {
    var (scene, _, feed) = Standing(out SandStationScene.LaunderCell canal);

    Assert.Equal(1f, feed.FillRatio);
    Assert.Equal(1250f, feed.Temperature);
    Assert.Equal(
      SandStationScene.Metal,
      feed.MetalStack!.Collectible.Code.ToString()
    );
    Assert.Equal(0, scene.Molten.CellAmount);

    canal.CellAmount = 0;
    Redraw(scene.Entity);
    Assert.Equal(0f, feed.FillRatio);
  }

  // Fails when the standing metal is drawn at the pour's temperature or from the pour's metal instead of the canal's.
  [Fact]
  public void The_standing_metal_glows_at_the_canals_temperature_not_the_stations() {
    var (scene, _, feed) = Standing(out SandStationScene.LaunderCell canal);

    canal.CellTemperature = 900f;
    Redraw(scene.Entity);

    Assert.Equal(900f, feed.Temperature);
  }

  // Fails when a plated canal arm keeps feeding the flask or keeps lighting the inlet: the plate closes the joint.
  [Fact]
  public void A_plated_canal_arm_feeds_nothing_and_draws_no_standing_metal() {
    var (scene, _, feed) = Standing(out SandStationScene.LaunderCell canal);
    canal.Plated = true;

    scene.Tick();
    Redraw(scene.Entity);

    Assert.Equal(30, canal.CellAmount);
    Assert.Equal(0, scene.Molten.CellAmount);
    Assert.Equal(0f, feed.FillRatio);
  }

  // Fails when the standing metal of one face's canal is drawn on every face: the box with no canal across it lights.
  [Fact]
  public void Each_face_draws_the_metal_standing_in_its_own_canal() {
    var scene = SandStationScene.Build(
      make: () => new RunStation(),
      launderFaces: """[{ "z": -4, "turns": 2 }]"""
    );
    Assert.True(scene.Interact(scene.PatternStack("plate", 100)));
    var client = new Client(scene);
    scene.Launder(500, 1250f, BlockFacing.NORTH, new Vec3i(0, 0, -4));
    scene.Tick();
    scene.Entity.Initialize(client.Api);

    Assert.Equal([0f, 0f, 0f, 1f, 1f, 1f], Ratios(client));
  }

  // Fails when removing the block leaves its renderers registered.
  [Fact]
  public void Removing_the_block_unregisters_its_renderers() {
    var (scene, client) = Impressed(share: 10, make: () => new FeedStation());
    scene.Entity.Initialize(client.Api);
    IRenderer[] drawn = [.. client.Renderers];
    Assert.Equal(2, drawn.Length);

    scene.Entity.OnBlockRemoved();

    Assert.Equal(
      drawn.Order(new RefOrder()),
      client.Unregistered.Order(new RefOrder())
    );
  }

  // Fails when OnExchanged does not rebuild the renderers for the new facing.
  [Fact]
  public void An_exchange_rebuilds_the_renderers_for_the_new_facing() {
    var (scene, client) = Impressed(share: 10, make: () => new FeedStation());
    scene.Entity.Initialize(client.Api);
    IRenderer[] drawn = [.. client.Renderers];
    Assert.Equal(2, drawn.Length);

    var turned = TestBlocks.Configure(
      new BlockSandStation(),
      "test:station-turned",
      141
    );
    turned.Shape = new CompositeShape { rotateY = 90 };
    scene.Entity.OnExchanged(turned);

    Assert.Equal(
      drawn.Order(new RefOrder()),
      client.Unregistered.Order(new RefOrder())
    );
    IRenderer[] rebuilt = [.. client.Renderers.Skip(drawn.Length)];
    Assert.Equal(2, rebuilt.Length);
    Assert.DoesNotContain(rebuilt, r => drawn.Contains(r));
  }

  private sealed class RefOrder : IComparer<IRenderer> {
    public int Compare(IRenderer? a, IRenderer? b) =>
      System
        .Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a)
        .CompareTo(
          System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b)
        );
  }
}
