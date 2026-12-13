using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Tests;

/// <summary>The words a process text test prints with: exlib's own English, a few machine and verb keys the
/// declaring mods supply, and display names from a table.</summary>
internal static class ProcessTextWords {
  private static readonly Dictionary<string, string> Lang = Load();

  private static Dictionary<string, string> Load() {
    var lang = JObject
      .Parse(
        File.ReadAllText(
          Path.Combine(RepoPaths.Assets("exlib"), "lang", "en.json")
        )
      )
      .Properties()
      .ToDictionary(p => "exlib:" + p.Name, p => (string)p.Value!);
    lang["exlib:processtext-machine-lathe"] = "lathe";
    lang["exlib:processtext-machine-shear"] = "shear";
    lang["exlib:processtext-machine-workbench-vice"] = "vice bench";
    lang["exlib:processtext-job-shear"] = "cut";
    return lang;
  }

  public static ProcessWords Of(Dictionary<string, string>? names = null) =>
    new(
      (key, args) => string.Format(Lang[key], args),
      code => (names ?? []).GetValueOrDefault(code, code),
      stack =>
        (names ?? []).GetValueOrDefault(stack.Collectible.Code.ToString(), "")
    );
}

/// <summary>A source that answers a fixed list of edges and counts its reads.</summary>
internal sealed class FakeTextSource(string id, params ProcessEdge[] edges)
  : IProcessTextSource {
  public int Reads { get; private set; }

  public string Id => id;

  public IEnumerable<ProcessEdge> Edges(
    Vintagestory.API.Common.IWorldAccessor world
  ) {
    Reads++;
    return edges;
  }

  public static ProcessEdge Edge(
    string input,
    string output,
    string process = "exlib:processtext-craft",
    string? station = null,
    bool hand = false,
    int outputCount = 1
  ) => new(input, 1, output, outputCount, "fake", process, station, hand, []);
}
