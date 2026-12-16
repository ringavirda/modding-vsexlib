#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.DevTools;

/// <summary>Builds the header both halves write: what the game and the mods were when the recording began.</summary>
internal static class RecorderHeaders
{
  private static readonly string[] Reserved =
  [
    "game",
    "side",
    "start",
    "choice",
    "mods",
    "builds",
    "runtime",
    "harmony",
    "jsonPatches",
    "state",
    "settings",
    "keys",
  ];

  /// <summary>The header of one half.</summary>
  /// <param name="api">The half's API; its side, mods, assets and logger are read.</param>
  /// <param name="choice"><c>all</c> or <c>touched</c>.</param>
  /// <param name="startUtc">The moment the recording began.</param>
  /// <param name="at">Where the player stands; null leaves <c>state</c> out.</param>
  /// <returns>An object with <c>game</c>, <c>side</c>, <c>start</c>, <c>choice</c>, <c>mods</c>, <c>builds</c>, <c>runtime</c> (the collector mode and debugger),
  /// the sections of the header providers, <c>harmony</c>, <c>jsonPatches</c> and <c>state</c>, the <see cref="RecorderWorld.State"/> at
  /// <paramref name="at"/>; on a client <c>settings</c> (<see cref="RecorderClientSettings"/>) and <c>keys</c>
  /// (every hotkey code to its bound combination, code-sorted); a section that threw holds <c>{"error": message}</c> in place of its value.</returns>
  public static JObject Build(
    ICoreAPI api,
    string choice,
    DateTime startUtc,
    BlockPos? at
  )
  {
    IReadOnlyList<IRecordingHeaderProvider> providers =
      RecordingProviders.Headers(api);
    IReadOnlyCollection<string> family = Family(api, providers);
    var header = new JObject
    {
      ["game"] = GameVersion.ShortGameVersion,
      ["side"] = api.Side.ToString(),
      ["start"] = startUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
      ["choice"] = choice,
      ["mods"] = Section(() => Mods(api)),
      ["builds"] = Section(() => Builds(api, family)),
      ["runtime"] = Section(RecorderStalls.Runtime),
    };
    AddProviderSections(api, providers, header);
    header["harmony"] = Section(() => Patches(family));
    header["jsonPatches"] = Section(() => JsonPatches(api, family));
    if (at != null)
      header["state"] = Section(() => RecorderWorld.State(api, at));
    if (api is ICoreClientAPI capi)
    {
      header["settings"] = Section(() =>
        RecorderClientSettings.Read(capi.Settings)
      );
      header["keys"] = Section(() => Keys(capi));
    }
    return header;
  }

  private static IReadOnlyCollection<string> Family(
    ICoreAPI api,
    IReadOnlyList<IRecordingHeaderProvider> providers
  )
  {
    var family = new List<string>();
    foreach (IRecordingHeaderProvider provider in providers)
      try
      {
        family.AddRange(provider.Owners(api));
      }
      catch (Exception e)
      {
        api.Logger.Warning(
          "Play recording header provider {0} failed its owners: {1}",
          provider.GetType().Name,
          e.Message
        );
      }
    return [.. family.Distinct()];
  }

  private static void AddProviderSections(
    ICoreAPI api,
    IReadOnlyList<IRecordingHeaderProvider> providers,
    JObject header
  )
  {
    foreach (IRecordingHeaderProvider provider in providers)
    {
      IEnumerable<KeyValuePair<string, Func<JToken>>> sections;
      try
      {
        sections = provider.Sections(api).ToList();
      }
      catch (Exception e)
      {
        api.Logger.Warning(
          "Play recording header provider {0} failed its sections: {1}",
          provider.GetType().Name,
          e.Message
        );
        continue;
      }
      foreach ((string key, Func<JToken> build) in sections)
      {
        if (header.ContainsKey(key) || Reserved.Contains(key))
        {
          api.Logger.Warning(
            "Play recording header key {0} of {1} is already held and is left out",
            key,
            provider.GetType().Name
          );
          continue;
        }
        header[key] = Section(build);
      }
    }
  }

  private static JToken Section(Func<JToken> build)
  {
    try
    {
      return build();
    }
    catch (Exception e)
    {
      return new JObject { ["error"] = e.Message };
    }
  }

  private static JToken Keys(ICoreClientAPI capi)
  {
    var keys = new JObject();
    foreach (
      HotKey hotKey in capi.Input.HotKeys.Values.OrderBy(
        k => k.Code,
        StringComparer.Ordinal
      )
    )
      keys[hotKey.Code] = hotKey.CurrentMapping.ToString();
    return keys;
  }

  private static JToken Mods(ICoreAPI api) =>
    new JArray(
      api.ModLoader.Mods.Select(mod => new JObject
      {
        ["id"] = mod.Info.ModID,
        ["version"] = mod.Info.Version,
        ["source"] = mod.SourceType.ToString(),
      })
    );

  private static JToken Builds(ICoreAPI api, IReadOnlyCollection<string> family)
  {
    IEnumerable<Assembly> assemblies = api
      .ModLoader.Mods.Where(mod => family.Contains(mod.Info.ModID))
      .SelectMany(mod => mod.Systems ?? [])
      .Select(system => system.GetType().Assembly)
      .Append(typeof(RecorderHeaders).Assembly)
      .DistinctBy(assembly => assembly.FullName);
    return new JArray(
      assemblies.Select(assembly => new JObject
      {
        ["assembly"] = assembly.GetName().Name,
        ["informationalVersion"] = assembly
          .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
          ?.InformationalVersion,
        ["mvid"] = assembly.ManifestModule.ModuleVersionId.ToString(),
      })
    );
  }

  private static JToken Patches(IReadOnlyCollection<string> family)
  {
    var methods = new JArray();
    foreach (MethodBase method in Harmony.GetAllPatchedMethods())
    {
      Patches? info = Harmony.GetPatchInfo(method);
      if (info == null || !info.Owners.Any(family.Contains))
        continue;
      methods.Add(
        new JObject
        {
          ["method"] = $"{method.DeclaringType?.Name}.{method.Name}",
          ["prefix"] = Owners(info.Prefixes),
          ["postfix"] = Owners(info.Postfixes),
          ["transpiler"] = Owners(info.Transpilers),
          ["finalizer"] = Owners(info.Finalizers),
        }
      );
    }
    return methods;
  }

  private static JArray Owners(IEnumerable<Patch> patches) =>
    new(
      patches.Select(patch => new JObject
      {
        ["owner"] = patch.owner,
        ["priority"] = patch.priority,
      })
    );

  private static JToken JsonPatches(
    ICoreAPI api,
    IReadOnlyCollection<string> family
  )
  {
    var result = new JArray();
    foreach (IAsset asset in api.Assets.GetMany("patches/") ?? [])
    {
      try
      {
        foreach (JToken token in PatchList(asset))
        {
          string file = (string?)token["file"] ?? "";
          int colon = file.IndexOf(':');
          string domain = colon < 0 ? "game" : file[..colon];
          if (!family.Contains(domain))
            continue;
          result.Add(
            new JObject
            {
              ["source"] = asset.Location.ToString(),
              ["file"] = file,
              ["op"] = token["op"],
              ["path"] = token["path"],
            }
          );
        }
      }
      catch (Exception e)
      {
        result.Add(
          new JObject
          {
            ["source"] = asset.Location.ToString(),
            ["error"] = e.Message,
          }
        );
      }
    }
    return result;
  }

  private static IEnumerable<JToken> PatchList(IAsset asset) =>
    JToken.Parse(asset.ToText()) is JArray list ? list : [];
}
#endif
