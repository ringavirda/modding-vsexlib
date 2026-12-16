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
    return lang;
  }

  public static ProcessWords Of(
    Dictionary<string, string>? names = null,
    Dictionary<string, string>? extra = null,
    Dictionary<string, string>? layouts = null
  ) {
    string? Say(string key, object[] args) {
      string? text =
        extra != null && extra.TryGetValue(key, out string? held)
          ? held
          : Lang.GetValueOrDefault(key);
      if (text == null)
        return null;
      return text.Contains("{p", StringComparison.Ordinal)
        ? Plural.Instance.Apply(text, args)
        : string.Format(text, args);
    }
    return new(
      (key, args) => Say(key, args)!,
      code => (names ?? []).GetValueOrDefault(code, code),
      stack =>
        (names ?? []).GetValueOrDefault(stack.Collectible.Code.ToString(), ""),
      Say,
      layouts == null ? null : code => layouts.GetValueOrDefault(code, code)
    );
  }

  private sealed class Plural()
    : Vintagestory.API.Config.TranslationService("en", null!) {
    public static readonly Plural Instance = new();

    public string Apply(string text, object[] args) => Format(text, args);
  }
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
    int outputCount = 1,
    string? action = null
  ) =>
    new(
      input,
      1,
      output,
      outputCount,
      "fake",
      process,
      station,
      hand,
      [],
      null,
      action
    );
}
