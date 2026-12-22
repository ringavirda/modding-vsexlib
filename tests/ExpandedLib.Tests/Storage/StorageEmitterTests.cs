using System;
using System.IO;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="ShapeExtents.Measure"/> and <see cref="StorageEmitter"/>: the table's rows, their
/// fill, and the drift check.
/// </summary>
public class StorageEmitterTests : IDisposable {
  private readonly string _dir = Directory
    .CreateTempSubdirectory("storage")
    .FullName;

  public void Dispose() => Directory.Delete(_dir, true);

  private string Shape(string name, params string[] elements) {
    string path = Path.Combine(_dir, name + ".json");
    File.WriteAllText(path, $"{{\"elements\":[{string.Join(",", elements)}]}}");
    return path;
  }

  private static string Box(string name, int[] from, int[] to, int rotY = 0) =>
    $"{{\"name\":\"{name}\",\"from\":[{string.Join(",", from)}],\"to\":[{string.Join(",", to)}],"
    + $"\"rotationOrigin\":[8,0,8],\"rotationY\":{rotY}}}";

  private string Resolve(string shapeBase) =>
    Path.Combine(_dir, shapeBase.Split(':')[1] + ".json");

  private static JObject Item(string json) => JObject.Parse(json);

  // Fails when the extents are not sorted (mutant: returned in x, y, z order) or the fill is not
  // the covered share (mutant: fill fixed at 1).
  [Fact]
  public void Measure_sorts_the_extents_and_counts_the_fill() {
    string path = Shape(
      "ell",
      Box("long", [0, 0, 0], [2, 3, 12]),
      Box("foot", [2, 0, 0], [4, 1, 3])
    );
    var m = ShapeExtents.Measure(path);
    Assert.Equal([12, 4, 3], [m.A, m.B, m.C]);
    Assert.Equal(
      Math.Round((2 * 3 * 12 + 2 * 1 * 3) / (4.0 * 3 * 12), 3),
      m.Fill
    );
  }

  // Fails when a cell two elements share is counted for each (mutant: the filled cells not remembered).
  [Fact]
  public void Measure_counts_a_shared_cell_once() {
    string path = Shape(
      "cross",
      Box("bar", [0, 0, 0], [12, 1, 4]),
      Box("post", [4, 0, 0], [8, 1, 4])
    );
    Assert.Equal(1, ShapeExtents.Measure(path).Fill);
  }

  // Fails when a rotated element is counted as its unrotated box (mutant: the inverse transform
  // replaced by the identity).
  [Fact]
  public void Measure_follows_a_rotated_element() {
    string path = Shape("turned", Box("bar", [4, 0, 6], [12, 2, 10], 90));
    var m = ShapeExtents.Measure(path);
    Assert.Equal([8, 4, 2], [m.A, m.B, m.C]);
    Assert.Equal(1, m.Fill);
  }

  // Fails when selectiveElements is ignored (mutant: every element drawn).
  [Fact]
  public void Measure_draws_only_the_selected_elements() {
    string path = Shape(
      "two",
      Box("pile1", [0, 0, 0], [4, 2, 4]),
      Box("other", [0, 0, 0], [16, 16, 16])
    );
    var m = ShapeExtents.Measure(path, ["pile*"]);
    Assert.Equal([4, 4, 2], [m.A, m.B, m.C]);
  }

  // Fails when a def is measured once for all its variants (mutant: only the first variant's
  // shape read) or the variant's own texture is lost.
  [Fact]
  public void Emit_writes_one_row_a_variant() {
    Shape("short", Box("e", [0, 0, 0], [8, 2, 2]));
    Shape("long", Box("e", [0, 0, 0], [12, 2, 2]));
    string source = StorageEmitter.Emit(
      "test",
      [
        Item(
          """
          {"code":"bar","variantgroups":[{"code":"size","states":["s","l"]}],
           "shapeByType":{"*-s":{"base":"test:short"},"*-l":{"base":"test:long"}},
           "texturesByType":{"*-s":{"all":{"base":"item/s"}},"*-l":{"all":{"base":"test:item/l"}}}}
          """
        ),
      ],
      "TestStorage",
      "Test",
      Resolve
    );
    Assert.Contains(
      "[\"test:bar-l\"] = new(12, 2, 2, 1, \"test:item/l\")",
      source
    );
    Assert.Contains(
      "[\"test:bar-s\"] = new(8, 2, 2, 1, \"test:item/s\")",
      source
    );
  }

  // Fails when an item with no shape gets a row (mutant: skipped check removed).
  [Fact]
  public void An_item_without_a_shape_has_no_row() {
    string source = StorageEmitter.Emit(
      "test",
      [Item("""{"code":"flat"}""")],
      "TestStorage",
      "Test",
      Resolve
    );
    Assert.DoesNotContain("test:flat", source);
  }

  // Fails when the check compares only the codes (mutant: the row text ignored) or a missing file
  // passes.
  [Fact]
  public void Drift_names_the_changed_row() {
    Shape("a", Box("e", [0, 0, 0], [8, 2, 2]));
    JObject item = Item("""{"code":"bar","shape":{"base":"test:a"}}""");
    string file = Path.Combine(_dir, "table.g.cs");
    string before = StorageEmitter.Emit("test", [item], "T", "N", Resolve);
    Assert.False(StorageEmitter.Compare(before, file, "table").ok);
    File.WriteAllText(file, before);
    Assert.True(StorageEmitter.Compare(before, file, "table").ok);

    Shape("a", Box("e", [0, 0, 0], [9, 2, 2]));
    string after = StorageEmitter.Emit("test", [item], "T", "N", Resolve);
    var (ok, message) = StorageEmitter.Compare(after, file, "table");
    Assert.False(ok);
    Assert.Contains("test:bar", message);
    Assert.Contains("new(9, 2, 2", message);
  }
}
