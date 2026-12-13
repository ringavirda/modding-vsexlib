using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The wiki's process text file: what it holds and that the committed file is what the generator writes.</summary>
public sealed class ProcessTextExportTests {
  private static readonly Dictionary<string, string> Names = new() {
    ["t:blank"] = "Blank",
    ["t:plate"] = "Plate",
    ["u:plate"] = "Second plate",
  };

  private static ProcessText Built(params ProcessEdge[] edges) {
    var text = new ProcessText();
    text.Register(new FakeTextSource("a", edges));
    using var world = new TestWorld();
    text.Build(world.World);
    return text;
  }

  // Fails when the file holds the collectibles of every domain, or leaves a route out.
  [Fact]
  public void The_export_holds_the_domains_collectibles_with_both_lists() {
    ProcessText text = Built(
      FakeTextSource.Edge("t:blank", "t:plate"),
      FakeTextSource.Edge("u:plate", "t:blank")
    );

    JObject built = ProcessTextExport.Build(
      text,
      ProcessTextWords.Of(Names),
      "t"
    );

    Assert.Equal("t", (string?)built["domain"]);
    Assert.Equal(
      ["t:blank", "t:plate"],
      ((JObject)built["items"]!).Properties().Select(p => p.Name)
    );
    Assert.Equal(
      "worked, into a plate",
      (string?)built["items"]!["t:blank"]!["ingredientFor"]![0]!["head"]
    );
    Assert.Equal(
      "a second plate, worked",
      (string?)built["items"]!["t:blank"]!["createdBy"]![0]!["head"]
    );
  }

  // Fails when a file whose line was edited passes.
  [Fact]
  public void An_edited_line_in_the_file_is_reported() {
    ProcessText text = Built(FakeTextSource.Edge("t:blank", "t:plate"));
    JObject built = ProcessTextExport.Build(
      text,
      ProcessTextWords.Of(Names),
      "t"
    );
    string path = Path.Combine(
      Path.GetTempPath(),
      $"process-text-{System.Guid.NewGuid():N}.json"
    );
    try {
      File.WriteAllText(
        path,
        built.ToString(Newtonsoft.Json.Formatting.Indented) + "\n"
      );
      Assert.Null(ProcessTextExport.Compare(path, built));

      File.WriteAllText(
        path,
        File.ReadAllText(path).Replace("into a plate", "into a sheet")
      );

      Assert.Contains("differs", ProcessTextExport.Compare(path, built));
    } finally {
      File.Delete(path);
    }
  }

  // Fails when the committed file differs from what exlib's own generator writes, or is missing.
  [Fact]
  public void Export_equals_the_generator() {
    var text = new ProcessText();
    text.Register(new ProcessJobTextSource());
    text.Register(new ConstructionTextSource());
    text.Register(new CraftSequenceTextSource());
    text.Register(new RecipeDiagramTextSource());
    using var world = new TestWorld();
    text.Build(world.World);

    JObject built = ProcessTextExport.Build(
      text,
      ProcessTextWords.Of(),
      "exlib"
    );

    Assert.Null(
      ProcessTextExport.Check(ProcessTextExport.PathOf("exlib"), built)
    );
  }
}
