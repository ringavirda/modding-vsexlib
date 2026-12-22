using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.Casting;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Casting;

/// <summary>The <c>mold</c> attribute parser against a registry of station kinds.</summary>
public class MoldSpecTests {
  private const string TwoMouldFlask = """
    { "stations": [ { "code": "shutflask", "moulds": ["open", "closed"],
      "sand": { "base": "test:b", "half": "test:h", "item": "test:sand" } } ] }
    """;

  // Fails when the station lookup reads a fixed list of names in place of the registry.
  [Fact]
  public void A_pattern_naming_a_json_declared_station_parses() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );

    bool ok = MoldSpec.TryParse(
      CastingTestData.Mold("testflask"),
      "testflask",
      out MoldSpec? spec,
      out string? error,
      registry
    );

    Assert.True(ok, error);
    Assert.Equal("testflask", spec!.Station);
    Assert.Equal(100, spec.Capacity);
    Assert.Equal(MouldKind.Open, spec.Mould);
  }

  [Fact]
  public void An_unknown_station_code_is_named_in_the_error() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );

    bool ok = MoldSpec.TryParseAll(
      CastingTestData.Mold("smallflask"),
      out _,
      out string? error,
      registry
    );

    Assert.False(ok);
    Assert.Contains("'smallflask'", error);
    Assert.Contains("'testflask'", error);
  }

  // Fails when the mould is not checked against the kind's list.
  [Fact]
  public void A_closed_mould_at_a_station_that_does_not_take_it_is_refused() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );

    bool ok = MoldSpec.TryParseAll(
      CastingTestData.Mold("testflask", ", \"mould\": \"closed\""),
      out _,
      out string? error,
      registry
    );

    Assert.False(ok);
    Assert.Contains("'closed'", error);
    Assert.Contains("'testflask'", error);
  }

  [Fact]
  public void A_closed_mould_at_a_station_that_takes_it_parses() {
    CastingStationRegistry registry = CastingTestData.Registry(TwoMouldFlask);

    bool ok = MoldSpec.TryParse(
      CastingTestData.Mold("shutflask", ", \"mould\": \"closed\""),
      "SHUTFLASK",
      out MoldSpec? spec,
      out string? error,
      registry
    );

    Assert.True(ok, error);
    Assert.Equal(MouldKind.Closed, spec!.Mould);
  }

  [Fact]
  public void A_pattern_not_cast_at_the_asked_station_names_it() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile,
      TwoMouldFlask
    );

    bool ok = MoldSpec.TryParse(
      CastingTestData.Mold("testflask"),
      "shutflask",
      out _,
      out string? error,
      registry
    );

    Assert.False(ok);
    Assert.Equal("not cast at shutflask", error);
  }

  private const string ThreeBoxPiece = """
    , "cavity": [ [
      { "x1": 1, "y1": 1, "z1": 3, "x2": 3, "y2": 4, "z2": 13 },
      { "x1": 6, "y1": 1, "z1": 3, "x2": 8, "y2": 4, "z2": 13 },
      { "x1": 11, "y1": 1, "z1": 3, "x2": 13, "y2": 4, "z2": 13 }
    ] ]
    """;

  private static MoldSpec Parse(string extra) {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );
    Assert.True(
      MoldSpec.TryParse(
        CastingTestData.Mold("testflask", extra),
        "testflask",
        out MoldSpec? spec,
        out string? error,
        registry
      ),
      error
    );
    return spec!;
  }

  // Fails when a nested cavity entry is read as three pieces: Pieces and Capacity triple.
  [Fact]
  public void A_piece_of_three_boxes_parses_as_one_piece() {
    MoldSpec spec = Parse(ThreeBoxPiece);

    Assert.Equal(1, spec.Pieces);
    Assert.Equal(100, spec.Capacity);
    Assert.Equal(100, spec.UnitsPerPiece);
    Cuboidf[] boxes = Assert.Single(spec.BoxesPerPiece);
    Assert.Equal([1f, 6f, 11f], boxes.Select(b => b.X1));
    Cuboidf bounds = Assert.Single(spec.Cavity);
    Assert.Equal((1f, 13f), (bounds.X1, bounds.X2));
  }

  private const string Box =
    """{ "x1": 1, "y1": 1, "z1": 3, "x2": 3, "y2": 4, "z2": 13 }""";

  // Fails when a filling with another number of pieces than the entry's is accepted, or the report drops the file,
  // the element or the entry's number.
  [Theory]
  [InlineData(
    $$""", "cavity": [ {{Box}}, {{Box}} ]""",
    "test:shapes/casting/piece.json: element 'Metal/Piece2' is one too many: the pattern says 1 piece"
  )]
  [InlineData(
    $$""", "pieces": 2, "cavity": [ [ {{Box}}, {{Box}} ] ]""",
    "test:shapes/casting/piece.json: element 'Metal/Piece2' is missing: the pattern says 2 pieces"
  )]
  [InlineData(
    $$""", "right": { "cavity": [ {{Box}}, {{Box}} ] }""",
    "right: test:shapes/casting/piece-right.json: element 'Metal/Piece2' is one too many: the pattern says 1 piece"
  )]
  [InlineData(
    """, "right": { "pieces": 2 }""",
    "right: test:shapes/casting/piece-right.json: element 'Metal/Piece2' is missing: the pattern says 2 pieces"
  )]
  public void A_filling_that_disagrees_with_pieces_is_reported(
    string extra,
    string fault
  ) {
    List<string> errors = CastingPatterns.Validate(
      [
        CastingTestData.Collectible(
          "test:pattern",
          CastingTestData.Mold("testflask", extra)
        ),
      ],
      CastingTestData.Registry(CastingTestData.TestFlaskFile)
    );

    Assert.Equal($"test:pattern: {fault}", Assert.Single(errors));
  }

  // Fails when a one-box declaration gains PieceBoxes or its Cavity box changes.
  [Fact]
  public void A_one_box_piece_keeps_its_cavity_and_declares_no_groups() {
    MoldSpec spec = Parse("");

    Assert.Null(spec.PieceBoxes);
    Assert.Same(
      spec.Cavity[0],
      Assert.Single(Assert.Single(spec.BoxesPerPiece))
    );
  }

  // Fails when an empty piece array is accepted.
  [Fact]
  public void A_piece_with_no_boxes_is_refused() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );

    bool ok = MoldSpec.TryParseAll(
      CastingTestData.Mold("testflask", ", \"cavity\": [ [] ]"),
      out _,
      out string? error,
      registry
    );

    Assert.False(ok);
    Assert.Contains("'Metal/Piece1' is missing", error);
  }

  // Fails when an entry that still types its boxes is read without them, or the line does not say where they stand now.
  [Theory]
  [InlineData("cavity", false)]
  [InlineData("feeds", false)]
  [InlineData("cavity", true)]
  [InlineData("feeds", true)]
  public void Boxes_in_the_pattern_are_refused(string key, bool right) {
    JsonObject mold = CastingTestData.Mold("testflask");
    var entry = (JObject)mold.Token["stations"]![0]!;
    var typed = new JObject { [key] = new JArray() };
    if (right)
      entry["right"] = typed;
    else
      entry.Merge(typed);

    Assert.False(
      MoldSpec.TryParseAll(
        mold,
        out _,
        out string? error,
        CastingTestData.Registry(CastingTestData.TestFlaskFile)
      )
    );
    Assert.Equal(
      $"{(right ? "right: " : "")}'{key}' is not read: the boxes of the metal stand in the filling's shape, under its top-level group 'Metal'",
      error
    );
  }

  // Fails when a pattern whose filling has no file, or no metal, is accepted, or the line does not name it.
  [Fact]
  public void A_filling_with_no_file_or_no_metal_is_named() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );
    JsonObject mold = CastingTestData.Mold("testflask");

    FillingShapes.Declare("test:casting/piece", null);
    Assert.False(
      MoldSpec.TryParseAll(mold, out _, out string? missing, registry)
    );
    Assert.Equal("the filling 'test:casting/piece' is missing", missing);

    FillingShapes.Declare("test:casting/piece", """{ "elements": [] }""");
    Assert.False(
      MoldSpec.TryParseAll(mold, out _, out string? empty, registry)
    );
    Assert.Contains("element 'Metal' is missing", empty);
  }

  private static MoldSpec CoredSpec(string extra) {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );
    Assert.True(
      MoldSpec.TryParse(
        CastingTestData.Mold("testflask", extra),
        "testflask",
        out MoldSpec? spec,
        out string? error,
        registry
      ),
      error
    );
    return spec!;
  }

  // Fails when a station entry without a core is refused or reads a core from elsewhere.
  [Fact]
  public void Absent_core_is_uncored() {
    Assert.Null(CoredSpec("").Core);
  }

  // Fails when the core is not read from the station entry.
  [Fact]
  public void A_named_core_is_read() {
    Assert.Equal(
      "test:drycore",
      CoredSpec(", \"core\": \"test:drycore\"").Core
    );
  }

  // Fails when a blank core is taken as a core.
  [Fact]
  public void A_blank_core_is_refused() {
    CastingStationRegistry registry = CastingTestData.Registry(
      CastingTestData.TestFlaskFile
    );

    bool ok = MoldSpec.TryParseAll(
      CastingTestData.Mold("testflask", ", \"core\": \" \""),
      out _,
      out string? error,
      registry
    );

    Assert.False(ok);
    Assert.Contains("'core'", error);
  }
}
