using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using ExpandedLib.Testing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <c>LayoutNamesGenerator</c> output: control ids and stage names of a schema 1 layout as constants.</summary>
public class LayoutNamesGeneratorTests {
  private sealed class FakeAdditionalText(string path, string content)
    : AdditionalText {
    public override string Path { get; } = path;

    public override SourceText GetText(
      CancellationToken cancellationToken = default
    ) => SourceText.From(content, Encoding.UTF8);
  }

  private sealed class FakeAnalyzerConfigOptions(
    Dictionary<string, string> values
  ) : AnalyzerConfigOptions {
    public override bool TryGetValue(string key, out string value) =>
      values.TryGetValue(key, out value!);
  }

  private sealed class FakeOptionsProvider(AnalyzerConfigOptions global)
    : AnalyzerConfigOptionsProvider {
    public override AnalyzerConfigOptions GlobalOptions { get; } = global;

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
      GlobalOptions;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
      GlobalOptions;
  }

  private static GeneratorDriverRunResult Run(
    params (string Path, string Json)[] files
  ) {
    var compilation = CSharpCompilation.Create(
      "LayoutNamesTest",
      Array.Empty<SyntaxTree>(),
      Array.Empty<MetadataReference>(),
      new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
    );
    var options = new FakeOptionsProvider(
      new FakeAnalyzerConfigOptions(
        new() { ["build_property.RootNamespace"] = "Mod.Gen" }
      )
    );
    GeneratorDriver driver = CSharpGeneratorDriver.Create(
      [GeneratorLoader.Load("LayoutNamesGenerator").AsSourceGenerator()],
      files
        .Select(f => (AdditionalText)new FakeAdditionalText(f.Path, f.Json))
        .ToArray(),
      CSharpParseOptions.Default,
      options
    );
    return driver.RunGenerators(compilation).GetRunResult();
  }

  private static string Source(GeneratorDriverRunResult run, string name) =>
    run
      .GeneratedTrees.Single(t => t.FilePath.EndsWith(name + ".g.cs"))
      .ToString();

  private const string Shaper = """
    { "schema": 1,
      "controls": [{ "id": "window" }, { "id": "stock-rest" }, { "id": "window" }],
      "stages": [{ "name": "frame", "elements": [] }, { "name": "2nd", "elements": [] }],
      "cells": [] }
    """;

  // Fails when a control id or stage name is not emitted under its sanitised name, or lands in the wrong class.
  [Fact]
  public void Controls_and_stages_become_constants() {
    string source = Source(
      Run(("/p/assets/iiex/layouts/forming/shaper.json", Shaper)),
      "ShaperLayout"
    );

    Assert.Contains("namespace Mod.Gen;", source);
    Assert.Contains("public static class ShaperLayout", source);
    Assert.Contains("public static class Controls", source);
    Assert.Contains("public const string Window = \"window\";", source);
    Assert.Contains("public const string StockRest = \"stock-rest\";", source);
    Assert.Contains("public const string Window_2 = \"window\";", source);
    Assert.Contains("public static class Stages", source);
    Assert.Contains("public const string Frame = \"frame\";", source);
    Assert.Contains("public const string _2nd = \"2nd\";", source);
    Assert.True(source.IndexOf("Window =") < source.IndexOf("class Stages"));
  }

  // Fails when a file of another schema, malformed or outside a layouts folder emits a class.
  [Fact]
  public void Only_schema_one_layouts_emit() {
    GeneratorDriverRunResult run = Run(
      (
        "/p/assets/iiex/layouts/forming/two.json",
        """{ "schema": 2, "cells": [] }"""
      ),
      ("/p/assets/iiex/layouts/forming/broken.json", "{ \"schema\": "),
      ("/p/assets/iiex/config/shaper.json", Shaper)
    );

    Assert.Empty(run.GeneratedTrees);
  }

  // Fails when two layouts of one file name both emit or the collision is not reported.
  [Fact]
  public void Class_name_collision_reports_and_skips_the_later_file() {
    GeneratorDriverRunResult run = Run(
      ("/p/assets/iiex/layouts/forming/shaper.json", Shaper),
      ("/p/assets/iiex/layouts/other/shaper.json", Shaper)
    );

    Assert.Single(run.GeneratedTrees);
    Diagnostic diagnostic = Assert.Single(run.Diagnostics);
    Assert.Equal("EXLIB0005", diagnostic.Id);
    Assert.Contains("other/shaper.json", diagnostic.GetMessage());
  }
}
