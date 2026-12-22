using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Rendering;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A surface file read into its regions and forms, each load-check failure, and the check of the
/// loaded blocks.</summary>
public class SurfaceLoaderTests {
  private const string Fixture = """
    {
      // a region of each kind and one form
      "schema": 1,
      "regions": [
        { "name": "channel", "boxes": [[7, 0, 0, 9, 16, 16]],
          "fill": { "value": "fill", "from": 14, "rise": 1 },
          "material": "metal", "temperature": "temperature" },
        { "name": "bath", "elements": ["Vessel/Bath/P0", "Vessel/Slag/*"],
          "fill": { "value": "fill", "travel": 13.5 } },
        { "name": "bowl", "elements": ["Vessel"],
          "fill": { "value": "fill", "levels": [0.9, 2.05, 3.15], "lift": 0.5 },
          "axis": { "x": 8, "z": 7, "pivot": 6.75, "tilt": 7.055 },
          "taper": { "radius": 3.468, "perVoxel": 0.0625 } },
        { "name": "pool", "fill": { "value": "fill", "steps": ["Vessel/Bath/*", "Vessel/Slag"] } }
      ],
      "forms": {
        "bits": { "tile": 4, "w": [2, 2, 3], "prefixes": ["nugget-"] }
      }
    }
    """;

  private static readonly SurfaceContext Context = new(
    ["fill", "metal", "temperature"],
    ["channel", "bath", "bowl", "pool"],
    ["Vessel", "Vessel/Bath", "Vessel/Bath/P0", "Vessel/Slag"],
    new Dictionary<string, SurfaceFormFields> {
      ["bits"] = new(["tile", "w"], ["prefixes"]),
    }
  );

  private static SurfaceAsset Load(
    string text = Fixture,
    SurfaceContext? context = null
  ) => SurfaceLoader.Load(text, "t:surfaces/one.json", context);

  private static SurfaceException Fails(
    string text = Fixture,
    SurfaceContext? context = null
  ) => Assert.Throws<SurfaceException>(() => Load(text, context ?? Context));

  private static string With(Action<JObject> change) {
    var root = JObject.Parse(Fixture);
    change(root);
    return root.ToString();
  }

  #region Reading

  // Fails when a region's boxes, fill numbers or names are not carried over, or a form's numbers and
  // words land in the wrong table.
  [Fact]
  public void The_fixture_reads_into_its_regions_and_forms() {
    SurfaceAsset asset = Load(context: Context);

    SurfaceRegion channel = asset.Region("channel");
    Assert.Equal(new Cuboidf(7, 0, 0, 9, 16, 16), channel.Boxes.Single());
    Assert.Equal(14f, channel.Fill!.From);
    Assert.Equal(1f, channel.Fill.Rise);
    Assert.Equal("metal", channel.Material);
    Assert.Equal("temperature", channel.Temperature);
    Assert.Equal(13.5f, asset.Region("bath").Fill!.Travel);
    SurfaceRegion bowl = asset.Region("bowl");
    Assert.Equal([0.9f, 2.05f, 3.15f], bowl.Fill!.Levels);
    Assert.Equal(0.5f, bowl.Fill.Lift);
    Assert.Equal(new SurfaceAxis(8, 7, 6.75f, 7.055f), bowl.Axis);
    Assert.Equal(new SurfaceTaper(3.468f, 0.0625f), bowl.Taper);
    Assert.Equal(
      ["Vessel/Bath/*", "Vessel/Slag"],
      asset.Region("pool").Fill!.Steps
    );
    Assert.Equal([2.0, 2.0, 3.0], asset.Form("bits").Numbers["w"]);
    Assert.Equal(4.0, asset.Form("bits").Number("tile"));
    Assert.Equal(["nugget-"], asset.Form("bits").Words["prefixes"]);
  }

  // Fails when a missing region or form is answered with null or a default.
  [Fact]
  public void An_unknown_region_or_form_is_refused() {
    SurfaceAsset asset = Load();

    Assert.Equal(
      "regions",
      Assert.Throws<SurfaceException>(() => asset.Region("cut")).Field
    );
    Assert.Equal(
      "forms",
      Assert.Throws<SurfaceException>(() => asset.Form("cut")).Field
    );
  }

  // Fails when a shape reference keeps its shapes/ folder or extension in the surface file's path.
  [Theory]
  [InlineData("iiex:molten/ladle")]
  [InlineData("iiex:shapes/molten/ladle.json")]
  public void A_shape_names_its_surface_file(string shape) =>
    Assert.Equal(
      new AssetLocation("iiex:surfaces/molten/ladle.json"),
      SurfaceLoader.Locate(new AssetLocation(shape))
    );

  #endregion

  #region Names, both ways

  // Fails when element paths are not checked against the shape.
  [Theory]
  [InlineData("bath", "elements", "Vessel/Bath/P9", "Vessel/Bath/P9")]
  [InlineData("bath", "elements", "Vessel/Slgg/*", "Vessel/Slgg")]
  [InlineData("pool", "fill.steps", "Vessel/Bsth/*", "Vessel/Bsth")]
  public void A_misspelt_element_fails(
    string region,
    string key,
    string path,
    string named
  ) {
    string text = With(root => {
      JToken row = root["regions"]!.First(r => (string)r["name"]! == region);
      row.SelectToken(key)![0] = path;
    });

    SurfaceException failure = Fails(text);

    Assert.Contains($"no element '{named}'", failure.Message);
    Assert.EndsWith(key, failure.Field);
  }

  // Fails when a value the code does not supply is accepted in any of the three places.
  [Theory]
  [InlineData("fill.value")]
  [InlineData("material")]
  [InlineData("temperature")]
  public void A_value_nobody_supplies_fails(string key) {
    string text = With(root =>
      root["regions"]![0]!.SelectToken(key)!.Replace("heat")
    );

    Assert.Equal($"regions[0].{key}", Fails(text).Field);
  }

  // Fails when a supplied value no region names is let through.
  [Fact]
  public void A_supplied_value_nothing_uses_fails() {
    SurfaceException failure = Fails(
      context: Context with {
        Values = [.. Context.Values, "cover"],
      }
    );

    Assert.Contains("no region uses the value 'cover'", failure.Message);
  }

  // Fails when a region the code never asks for is accepted.
  [Fact]
  public void A_region_nobody_asks_for_fails() =>
    Assert.Equal(
      "regions[0].name",
      Fails(With(root => root["regions"]![0]!["name"] = "chanel")).Field
    );

  // Fails when a region the code asks for may be absent.
  [Fact]
  public void A_region_the_code_asks_for_and_the_file_lacks_fails() {
    SurfaceException failure = Fails(
      context: Context with {
        Regions = [.. Context.Regions, "cut"],
      }
    );

    Assert.Contains("the region 'cut' is missing", failure.Message);
  }

  // Fails when a form or a field is checked one way only.
  [Theory]
  [InlineData("lumps", null, "the form 'lumps' is missing")]
  [InlineData("bits", "h", "the number field 'h' is missing")]
  [InlineData(null, null, "the code reads no such form")]
  public void Forms_are_checked_both_ways(
    string? form,
    string? field,
    string message
  ) {
    var forms = new Dictionary<string, SurfaceFormFields>(Context.Forms!);
    if (form == null)
      forms.Clear();
    else
      forms[form] = new(
        field == null ? ["tile", "w"] : ["tile", "w", field],
        ["prefixes"]
      );

    Assert.Contains(
      message,
      Fails(context: Context with { Forms = forms }).Message
    );
  }

  // Fails when a field the code does not read is accepted.
  [Fact]
  public void A_form_field_nothing_reads_fails() =>
    Assert.Equal(
      "forms.bits.tail",
      Fails(With(root => root["forms"]!["bits"]!["tail"] = 3)).Field
    );

  private const string PieceFile = """
    { "schema": 1, "regions": [
      { "name": "piece", "elements": ["Metal/Piece{n}/*"], "fill": { "value": "fill", "travel": 2 } } ] }
    """;

  // Fails when the index is read as a letter of the name, or a number is lost or taken from another path.
  [Theory]
  [InlineData(
    new[]
    {
      "Metal/Piece0",
      "Metal/Piece1",
      "Metal/Pieces",
      "Metal/Piece1/Lip",
    },
    new[] { 0, 1 }
  )]
  [InlineData(
    new[] { "Metal/Piece3", "Metal/Piece12", "Slag/Piece4" },
    new[] { 3, 12 }
  )]
  public void An_indexed_path_names_one_element_per_number(
    string[] elements,
    int[] numbers
  ) {
    var found = SurfaceLoader.Expand("Metal/Piece{n}/*", elements);

    Assert.Equal(numbers, found.Keys);
    Assert.Equal(numbers.Select(n => $"Metal/Piece{n}/*"), found.Values);
    Load(PieceFile, new SurfaceContext(["fill"], ["piece"], elements));
  }

  // Fails when an index nothing matches, or a second index, passes the check.
  [Theory]
  [InlineData("Metal/Core{n}")]
  [InlineData("Metal{n}/Piece{n}")]
  public void An_index_that_matches_nothing_fails(string path) {
    string text = PieceFile.Replace("Metal/Piece{n}/*", path);

    SurfaceException failure = Fails(
      text,
      new SurfaceContext(["fill"], ["piece"], ["Metal", "Metal/Piece0"])
    );

    Assert.Contains($"no element '{path}'", failure.Message);
  }

  #endregion

  #region The file's form

  // Fails when the named check of the file's form is dropped.
  [Theory]
  [InlineData("schema", "2", "schema")]
  [InlineData("extra", "1", "extra")]
  [InlineData("regions", "{}", "regions")]
  [InlineData("regions[0].boxes", "[[7, 0, 0, 9, 16]]", "regions[0].boxes[0]")]
  [InlineData(
    "regions[0].boxes",
    "[[9, 0, 0, 7, 16, 16]]",
    "regions[0].boxes[0]"
  )]
  [InlineData("regions[0].elements", "[\"Vessel\"]", "regions[0]")]
  [InlineData("regions[0].fill", "{ \"value\": \"fill\" }", "regions[0].fill")]
  [InlineData("regions[0].fill.travel", "1", "regions[0].fill")]
  [InlineData("regions[1].fill.from", "1", "regions[1].fill")]
  [InlineData("regions[1].fill.lift", "1", "regions[1].fill")]
  [InlineData("regions[2].fill.levels", "[1]", "regions[2].fill.levels")]
  [InlineData("regions[1].name", "\"channel\"", "regions[1]")]
  [InlineData("forms.bits.tile", "[1, \"a\"]", "forms.bits.tile")]
  public void A_file_of_the_wrong_form_fails(
    string path,
    string value,
    string field
  ) {
    string text = With(root => {
      int dot = path.LastIndexOf('.');
      var owner = (JObject)(dot < 0 ? root : root.SelectToken(path[..dot])!);
      owner[path[(dot + 1)..]] = JToken.Parse(value);
    });

    Assert.Equal(
      field,
      Assert.Throws<SurfaceException>(() => Load(text)).Field
    );
  }

  // Fails when broken JSON escapes as a Newtonsoft exception.
  [Fact]
  public void Text_that_is_not_JSON_fails_with_the_file_named() =>
    Assert.Equal(
      "t:surfaces/one.json",
      Assert.Throws<SurfaceException>(() => Load("{")).File
    );

  private static string[] Keys(JToken? properties) =>
    [.. ((JObject)properties!).Properties().Select(p => p.Name).Order()];

  // Fails when the loader accepts a key the schema file lacks, or the other way round.
  [Fact]
  public void Schema_file_holds_the_keys_the_loader_accepts() {
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (
      dir != null
      && !System.IO.File.Exists(Path.Combine(dir.FullName, "ExpandedLib.sln"))
    )
      dir = dir.Parent;
    var schema = JObject.Parse(
      System.IO.File.ReadAllText(
        Path.Combine(dir!.FullName, "build", "schemas", "surfaces.1.json")
      )
    );

    Assert.Equal(
      [.. SurfaceLoader.RootKeys.Order()],
      Keys(schema["properties"])
    );
    Assert.Equal(
      [.. SurfaceLoader.RegionKeys.Order()],
      Keys(schema["$defs"]!["region"]!["properties"])
    );
    Assert.Equal(
      [.. SurfaceLoader.FillKeys.Order()],
      Keys(schema["$defs"]!["fill"]!["properties"])
    );
    Assert.Equal(
      [.. SurfaceLoader.AxisKeys.Order()],
      Keys(schema["$defs"]!["region"]!["properties"]!["axis"]!["properties"])
    );
    Assert.Equal(
      [.. SurfaceLoader.TaperKeys.Order()],
      Keys(schema["$defs"]!["region"]!["properties"]!["taper"]!["properties"])
    );
    Assert.Equal(1, (int)schema["properties"]!["schema"]!["const"]!);
  }

  #endregion

  #region The loaded world

  private sealed class Pool : Block, ISurfaceSource {
    public IEnumerable<SurfaceUse> SurfaceUses() =>
      [
        new(
          new AssetLocation("surfaceworld:pool"),
          new SurfaceContext(["fill"], ["pool"])
        ),
      ];
  }

  private const string PoolFile = """
    { "schema": 1, "regions": [
      { "name": "pool", "elements": ["Pool"], "fill": { "value": "fill", "travel": 2 } } ] }
    """;

  private static IAsset File(string at, string text) {
    IAsset asset = Substitute.For<IAsset>();
    asset.Location.Returns(new AssetLocation(at));
    asset.ToText().Returns(text);
    asset
      .ToObject<Shape>()
      .ReturnsForAnyArgs(_ =>
        Newtonsoft.Json.JsonConvert.DeserializeObject<Shape>(text)!
      );
    return asset;
  }

  private static (ICoreAPI Api, RecordingLogger Logger) World(
    string? surfaces,
    string? shape = null
  ) {
    var api = Substitute.For<ICoreAPI>();
    var logger = new RecordingLogger();
    api.Logger.Returns(logger);
    List<IAsset> files =
      surfaces == null
        ? []
        : [File("surfaceworld:surfaces/pool.json", surfaces)];
    api.Assets.GetMany("surfaces/", Arg.Any<string>(), Arg.Any<bool>())
      .Returns(files);
    if (shape != null) {
      IAsset held = File("surfaceworld:shapes/pool.json", shape);
      api.Assets.TryGet(held.Location, Arg.Any<bool>()).Returns(held);
    }
    var block = new Pool { Code = new AssetLocation("surfaceworld:pool") };
    api.World.Blocks.Returns([block, block]);
    return (api, logger);
  }

  private static void Expect(RecordingLogger logger, int errors) {
    if (errors > 0)
      logger.Expect(EnumLogType.Error, "surfaces 'surfaceworld:surfaces/");
  }

  private static void InWorld(ICoreAPI api, Action test) {
    try {
      ShapeSurfaces.Load(api);
      test();
    } finally {
      ShapeSurfaces.ResetForWorld();
    }
  }

  // Fails when the loaded files are not kept, read again each call, or survive the world's reset.
  [Fact]
  public void The_world_s_file_is_read_once_and_forgotten_with_the_world() {
    var (api, _) = World(PoolFile);
    var shape = new AssetLocation("surfaceworld:pool");

    InWorld(
      api,
      () => Assert.Same(ShapeSurfaces.For(shape), ShapeSurfaces.For(shape))
    );

    Assert.Throws<SurfaceException>(() => ShapeSurfaces.For(shape));
  }

  // Fails when the loaded blocks go unchecked, a failure is logged once per variant, or a good file is
  // logged.
  [Theory]
  [InlineData(null, 1)]
  [InlineData(PoolFile, 0)]
  [InlineData("""{ "schema": 1 }""", 1)]
  public void Each_surface_block_is_checked(string? file, int errors) {
    var (api, logger) = World(file);
    Expect(logger, errors);

    InWorld(api, () => ShapeSurfaces.Check(api));

    Assert.Equal(errors, logger.Errors.Count());
  }

  private sealed class Flask : Block, ISurfaceSource {
    public IEnumerable<SurfaceUse> SurfaceUses() =>
      [
        new(
          new AssetLocation(Code.Domain, Code.Path),
          new SurfaceContext(["fill"], ["piece"]),
          new AssetLocation("surfaceworld:surfaces/filling.json")
        ),
      ];
  }

  // Fails when a named surfaces file is passed over for the shape's own path, or when one shape's
  // elements stand for another's.
  [Fact]
  public void One_named_file_serves_two_shapes() {
    var api = Substitute.For<ICoreAPI>();
    var logger = new RecordingLogger();
    api.Logger.Returns(logger);
    Expect(logger, 1);
    List<IAsset> files =
    [
      File("surfaceworld:surfaces/filling.json", PieceFile),
    ];
    api.Assets.GetMany("surfaces/", Arg.Any<string>(), Arg.Any<bool>())
      .Returns(files);
    foreach (
      (string shape, string element) in new[]
      {
        ("one", "Piece0"),
        ("two", "Piece7"),
        ("bare", "Gate"),
      }
    ) {
      IAsset held = File(
        $"surfaceworld:shapes/{shape}.json",
        $$"""{ "elements": [ { "name": "Metal", "children": [ { "name": "{{element}}" } ] } ] }"""
      );
      api.Assets.TryGet(held.Location, Arg.Any<bool>()).Returns(held);
    }
    Block Flaskful(string code) =>
      new Flask { Code = new AssetLocation("surfaceworld", code) };
    api.World.Blocks.Returns([Flaskful("one"), Flaskful("two")]);

    InWorld(
      api,
      () => {
        ShapeSurfaces.Check(api);
        Assert.Empty(logger.Errors);
        AssetLocation file = new("surfaceworld:surfaces/filling.json");
        Assert.Same(
          ShapeSurfaces.For(new("surfaceworld:one"), file),
          ShapeSurfaces.For(new("surfaceworld:two"), file)
        );
        api.World.Blocks.Returns([Flaskful("bare")]);
        ShapeSurfaces.Check(api);
        Assert.Single(logger.Errors);
      }
    );
  }

  // Fails when the check leaves the shape's elements out of the context.
  [Theory]
  [InlineData("""{ "elements": [ { "name": "Pool" } ] }""", 0)]
  [InlineData("""{ "elements": [ { "name": "Pond" } ] }""", 1)]
  public void The_check_reads_the_shape_s_elements(string shape, int errors) {
    var (api, logger) = World(PoolFile, shape);
    Expect(logger, errors);

    InWorld(api, () => ShapeSurfaces.Check(api));

    Assert.Equal(errors, logger.Errors.Count());
  }

  #endregion
}
