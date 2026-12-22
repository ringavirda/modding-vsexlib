using System;
using System.Collections.Generic;
using ExpandedLib.Industry;
using ExpandedLib.Industry.Casting;
using ExpandedLib.Rendering;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests.Casting;

/// <summary>The surfaces file of fillings: the shipped one draws metal at its level, a changed one moves it, and one that cannot be read is named while the metal keeps its level. Shares the process-wide files of <see cref="ShapeSurfaces"/>.</summary>
[Collection("WorldState")]
public class FillingSurfacesTests : IDisposable {
  public void Dispose() {
    ShapeSurfaces.ResetForWorld();
    FillingSurfaces.ResetForWorld();
  }

  private static string Shipped =>
    ShapeSurfaces.Fallback!(FillingSurfaces.File)!;

  private static string? Load(string? text) {
    var world = new TestWorld();
    if (text != null) {
      var asset = Substitute.For<IAsset>();
      asset.Location.Returns(FillingSurfaces.File);
      asset.ToText().Returns(text);
      world.Api.Assets.GetMany("surfaces/").Returns([asset]);
    }
    ShapeSurfaces.Load(world.Api);
    return FillingSurfaces.Load();
  }

  // Fails when the shipped file names a region, an element or a value the code has not, or draws metal off its level.
  [Fact]
  public void The_shipped_file_draws_metal_at_its_level() {
    Assert.Null(Load(Shipped));

    Assert.Equal(5.5f, FillingSurfaces.Stand(FillingSurfaces.Piece, 5.5f));
    Assert.Equal(5.5f, FillingSurfaces.Stand(FillingSurfaces.Feed, 5.5f));
  }

  // Fails when a region's fill is not read, or one region is drawn by the other's.
  [Fact]
  public void Each_region_stands_by_its_own_fill() {
    var file = JObject.Parse(Shipped);
    file["regions"]![0]!["fill"] = new JObject {
      ["value"] = "level",
      ["from"] = 1,
      ["rise"] = 0.5,
    };

    Assert.Null(Load(file.ToString()));

    Assert.Equal(6f, FillingSurfaces.Stand(FillingSurfaces.Piece, 10f));
    Assert.Equal(10f, FillingSurfaces.Stand(FillingSurfaces.Feed, 10f));
  }

  public static IEnumerable<object[]> Broken() =>
    [
      ["\"name\": \"feed\"", "\"name\": \"cuts\"", "'cuts'"],
      ["Metal/Piece{n}", "Metal/Casting{n}", "'Metal/Casting{n}'"],
      ["\"value\": \"level\"", "\"value\": \"height\"", "'height'"],
    ];

  // Fails when a name with no counterpart passes, or a broken file leaves the metal off its level.
  [Theory]
  [MemberData(nameof(Broken))]
  public void A_broken_file_is_named_and_metal_keeps_its_level(
    string from,
    string to,
    string named
  ) {
    string? fault = Load(Shipped.Replace(from, to));

    Assert.NotNull(fault);
    Assert.Contains(FillingSurfaces.File.ToString(), fault);
    Assert.Contains(named, fault);
    Assert.Equal(5.5f, FillingSurfaces.Stand(FillingSurfaces.Piece, 5.5f));
    Assert.Equal(5.5f, FillingSurfaces.Stand(FillingSurfaces.Feed, 5.5f));
  }

  // Fails when a missing file throws at load or passes unnamed.
  [Fact]
  public void A_missing_file_is_named_and_metal_keeps_its_level() {
    var repository = ShapeSurfaces.Fallback;
    ShapeSurfaces.Fallback = null;
    try {
      string? fault = Load(null);

      Assert.Contains($"{FillingSurfaces.File}", fault);
      Assert.Contains("is missing", fault);
      Assert.Equal(5.5f, FillingSurfaces.Stand(FillingSurfaces.Piece, 5.5f));
    } finally {
      ShapeSurfaces.Fallback = repository;
    }
  }

  // Fails when the load of a world passes the broken file unlogged.
  [Fact]
  public void The_module_logs_a_broken_file_at_load() {
    var world = new TestWorld();
    Load(Shipped.Replace("\"rise\"", "\"risen\""));
    world.Log.Expect(EnumLogType.Error, "invalid surfaces of fillings");

    new IndustryModule().AssetsFinalize(world.Api);

    Assert.Single(
      world.Log.Errors,
      e => e.Contains("invalid surfaces of fillings")
    );
  }
}
