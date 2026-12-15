#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Newtonsoft.Json.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Boundary guard: the dev tools folder compiles alone, with the game and its libraries but none of
/// exlib, so the folder can move to a mod of its own.</summary>
public class DevToolsBoundaryTests
{
  private static readonly string[] Symbols =
  [
    "GAME_GE_1_20",
    "GAME_GE_1_21",
    "GAME_GE_1_22",
  ];

  private static readonly Lazy<MetadataReference[]> References = new(
    BuildReferences
  );

  private static string DevToolsFolder() =>
    Path.Combine(RepoPaths.Src("exlib"), "DevTools");

  private static MetadataReference[] BuildReferences()
  {
    string[] platform = (
      (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!
    ).Split(Path.PathSeparator);

    List<string> paths =
    [
      .. platform.Where(File.Exists).Where(p => !IsExlib(Path.GetFileName(p))),
      Anchor(typeof(Vintagestory.API.Common.ICoreAPI), "VintagestoryAPI"),
      Anchor(typeof(Vintagestory.Common.ChatCommandApi), "VintagestoryLib"),
      Anchor(
        typeof(Vintagestory.ServerMods.DepositGeneratorRegistry),
        "VSEssentials"
      ),
      Anchor(
        typeof(Vintagestory.GameContent.Mechanics.BEBehaviorMPBase),
        "VSSurvivalMod"
      ),
      Anchor(typeof(JObject), "Newtonsoft.Json"),
      Anchor(typeof(HarmonyLib.Harmony), "0Harmony"),
      Anchor(typeof(SkiaSharp.SKBitmap), "SkiaSharp"),
      Anchor(typeof(ProtoBuf.ProtoContractAttribute), "protobuf-net"),
    ];
    return paths
      .Distinct()
      .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
      .ToArray();
  }

  private static bool IsExlib(string fileName) =>
    fileName.StartsWith("ExpandedLib", StringComparison.OrdinalIgnoreCase)
    || fileName.StartsWith("exlib", StringComparison.OrdinalIgnoreCase);

  private static string Anchor(Type type, string assemblyName)
  {
    string? actual = type.Assembly.GetName().Name;
    if (actual != assemblyName)
      throw new InvalidOperationException(
        $"{type} lives in {actual}, not {assemblyName}"
      );
    return type.Assembly.Location;
  }

  /// <summary>The error diagnostics of <paramref name="sources"/> compiled alone against the allowed references,
  /// each as <c>path:line: CSnnnn message</c>.</summary>
  /// <returns>One message per error; empty when the sources compile.</returns>
  public static IReadOnlyList<string> ExlibTies(
    IReadOnlyList<(string Path, string Text)> sources
  )
  {
    var options = CSharpParseOptions
      .Default.WithLanguageVersion(LanguageVersion.Preview)
      .WithPreprocessorSymbols(Symbols);
    var trees = sources
      .Select(s => CSharpSyntaxTree.ParseText(s.Text, options, s.Path))
      .ToList();
    var compilation = CSharpCompilation.Create(
      "DevToolsAlone",
      trees,
      References.Value,
      new CSharpCompilationOptions(
        OutputKind.DynamicallyLinkedLibrary,
        nullableContextOptions: NullableContextOptions.Enable
      )
    );
    return compilation
      .GetDiagnostics()
      .Where(d => d.Severity == DiagnosticSeverity.Error)
      .Select(d =>
      {
        var line = d.Location.GetLineSpan();
        return $"{line.Path}:{line.StartLinePosition.Line + 1}: {d.Id} {d.GetMessage()}";
      })
      .ToList();
  }

  [Fact]
  public void The_dev_tools_folder_compiles_without_exlib()
  {
    var sources = Directory
      .EnumerateFiles(DevToolsFolder(), "*.cs", SearchOption.AllDirectories)
      .Select(p => (p, File.ReadAllText(p)))
      .ToList();
    Premise.NotEmpty(sources, "dev tools sources");

    IReadOnlyList<string> ties = ExlibTies(sources);

    Assert.True(ties.Count == 0, string.Join("\n", ties));
  }

  // Fails when ExlibTies misses a tie through an alias, a qualified name or the parent namespace, or
  // names one in a file that uses only game and library types.
  [Fact]
  [PlantedDefect(typeof(DevToolsBoundaryTests), nameof(ExlibTies))]
  public void An_exlib_tie_is_named()
  {
    Assert.NotEmpty(
      ExlibTies([
        (
          "alias.cs",
          "using H = ExpandedLib.Registries.ExHarmony;\nnamespace ExpandedLib.DevTools;\nclass A { object F() => typeof(H); }"
        ),
      ])
    );
    Assert.NotEmpty(
      ExlibTies([
        (
          "qualified.cs",
          "class A { bool F() => ExpandedLib.ExlibValues.AllowPlayRecorder; }"
        ),
      ])
    );
    Assert.NotEmpty(
      ExlibTies([
        (
          "bare.cs",
          "namespace ExpandedLib.DevTools;\nclass A { bool F() => ExlibValues.AllowPlayRecorder; }"
        ),
      ])
    );
    Assert.Empty(
      ExlibTies([
        (
          "clean.cs",
          "using HarmonyLib;\nusing Newtonsoft.Json.Linq;\nusing Vintagestory.API.Common;\nclass A { object F(ICoreAPI api) => new JObject(); Harmony? H; }"
        ),
      ])
    );
  }
}
#endif
