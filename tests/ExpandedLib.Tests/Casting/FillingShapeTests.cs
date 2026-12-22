using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.Casting;
using Xunit;

namespace ExpandedLib.Tests.Casting;

/// <summary>The metal of a filling read from the <c>Metal</c> group of its shape, and each message about a group that cannot be read.</summary>
public class FillingShapeTests {
  private static string Part(
    string name,
    string from = "2, 1, 2",
    string to = "4, 3, 6",
    string extra = ""
  ) =>
    $$"""{ "name": "{{name}}", "from": [{{from}}], "to": [{{to}}]{{extra}} }""";

  private static string Shape(string group, params string[] parts) =>
    $$"""
      { "textures": {}, "elements": [
        { "name": "Sand1", "from": [0, 0, 0], "to": [16, 1, 16], "faces": {
          "up": { "texture": "#andesite", "uv": [0, 0, 1, 1] },
          "down": { "texture": "#null", "uv": [0, 0, 1, 1], "enabled": false } } },
        { "name": "Metal", {{group}}"children": [ {{string.Join(
        ", ",
        parts
      )}} ] } ] }
      """;

  private const string AtOrigin = "\"from\": [0, 0, 0], \"to\": [0, 0, 0], ";

  private static FillingShape Read(string text) {
    Assert.True(
      FillingShape.TryRead(text, "test:f.json", out var read, out var error),
      error
    );
    return read!;
  }

  // Fails when a suffixed box starts a part of its own, the group's corner is left out of its children's, or the
  // second face's tap comes first.
  [Fact]
  public void The_group_gives_pieces_and_cuts() {
    FillingShape read = Read(
      Shape(
        "\"from\": [0, -16, 0], \"to\": [0, -16, 0], ",
        Part("Piece2"),
        Part("Piece1"),
        Part("Piece1_b", "4, 2, 2", "5, 3, 3"),
        Part("Tap2"),
        Part("Tap"),
        Part("Tap_b"),
        Part("Runner1"),
        Part("Gate1Into2"),
        Part("Sprue"),
        Part("Riser1")
      )
    );

    Assert.Equal([2, 1], read.Pieces.Select(p => p.Length));
    Assert.Equal((-14f, -13f), (read.Pieces[0][1].Y1, read.Pieces[0][1].Y2));
    Assert.Equal(
      [
        (MoldFeedKind.Tap, 0, 2),
        (MoldFeedKind.Tap, 0, 1),
        (MoldFeedKind.Runner, 0, 1),
        (MoldFeedKind.Gate, 2, 1),
        (MoldFeedKind.Sprue, 0, 1),
        (MoldFeedKind.Riser, 0, 1),
      ],
      read.Feeds.Select(f => (f.Kind, f.Into, f.Boxes.Length))
    );
    Assert.Equal(2, read.Taps.Count());
  }

  // Fails when a face that is not drawn, or a face of the metal, lends its texture.
  [Fact]
  public void The_textures_are_those_of_the_drawn_faces() {
    FillingShape read = Read(
      Shape(
        AtOrigin,
        Part(
          "Piece1",
          extra: """, "faces": { "up": { "texture": "#iron", "uv": [0, 0, 1, 1] } }"""
        )
      )
    );

    Assert.Equal(
      new Dictionary<string, string> { ["andesite"] = "Sand1" },
      read.Textures
    );
  }

  // Fails when the group is looked for under its name standing first only.
  [Fact]
  public void The_name_may_stand_behind_the_children() {
    FillingShape read = Read(
      $$"""{ "elements": [ { {{AtOrigin}}"children": [ {{Part("Piece1")}} ], "name": "Metal" } ] }"""
    );

    Assert.Single(read.Pieces);
  }

  [Fact]
  public void A_shape_without_the_group_has_no_pieces() =>
    Assert.Empty(
      Read("""{ "elements": [ { "name": "Sand1" } ] }""").Pieces
    );

  // Fails when the rule the message states is not checked.
  [Theory]
  [InlineData("Ingate1", "Metal/Ingate1", "is not one of")]
  [InlineData("Piece0", "Metal/Piece0", "is not one of")]
  [InlineData("Piece1", "Metal/Piece1", "appears twice")]
  [InlineData("Piece3", "Metal/Piece2", "is missing")]
  [InlineData("Gate1Into2", "Metal/Gate1Into2", "enters piece 2 of 1")]
  [InlineData("Tap2", "Metal/Tap2", "stands without")]
  public void A_part_that_does_not_fit_is_named(
    string name,
    string element,
    string problem
  ) => Fails(Shape(AtOrigin, Part("Piece1"), Part(name)), element, problem);

  // Fails when the shape of one box is not checked.
  [Fact]
  public void A_box_that_cannot_hold_metal_is_named() {
    Fails(
      Shape(AtOrigin, Part("Piece1"), Part("Piece2", "2, 0, 2")),
      "Metal/Piece2",
      "one floor and one top"
    );
    Fails(
      Shape(AtOrigin, Part("Piece1"), Part("Piece2", to: "4, 4, 6")),
      "Metal/Piece2",
      "one floor and one top"
    );
    Fails(
      Shape(AtOrigin, Part("Piece1", "2, 3, 2")),
      "Metal/Piece1",
      "no volume"
    );
    Fails(
      Shape(AtOrigin, Part("Piece1", extra: ", \"rotationY\": 45")),
      "Metal/Piece1",
      "turned by rotationY"
    );
    Fails(
      Shape(
        AtOrigin,
        Part("Piece1", extra: $", \"children\": [ {Part("Lip")} ]")
      ),
      "Metal/Piece1",
      "has children"
    );
    Fails(
      Shape(AtOrigin + "\"rotationX\": 90, ", Part("Piece1")),
      "'Metal'",
      "turned by rotationX"
    );
    Fails(Shape(AtOrigin), "Metal/Piece1", "is missing");
  }

  private static void Fails(string text, string element, string problem) {
    Assert.False(
      FillingShape.TryRead(text, "test:f.json", out _, out string? error)
    );
    Assert.StartsWith("test:f.json: ", error);
    Assert.Contains(element, error);
    Assert.Contains(problem, error);
  }
}
