#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Config;
using ExpandedLib.DevTools;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Recording;

/// <summary>What a recording holds of exlib: the mods whose builds and patches the header lists, the
/// <c>config</c> header section, the domains whose block entity trees are tracked, and the session that writes
/// exlib's own entries.</summary>
internal sealed class ExlibRecordingParts
  : IRecordingHeaderProvider,
    IRecordingEntryProvider
{
  private const string ExlibId = "exlib";

  public static ExlibRecordingParts Instance { get; } = new();

  /// <summary>Adds the provider to both lists of <paramref name="api"/>.</summary>
  public static void Register(ICoreAPI api)
  {
    RecordingProviders.Add(api, (IRecordingHeaderProvider)Instance);
    RecordingProviders.Add(api, (IRecordingEntryProvider)Instance);
  }

  public IEnumerable<string> Owners(ICoreAPI api) =>
    ExHarmony.HeldIds().Append(ExlibId).Distinct();

  public IEnumerable<KeyValuePair<string, System.Func<JToken>>> Sections(
    ICoreAPI api
  ) => [new("config", Config)];

  public IEnumerable<string> TrackedDomains(ICoreAPI api) =>
    [
      ExlibId,
      .. api
        .ModLoader.Mods.Where(mod =>
          mod.Info.Dependencies.Any(d => d.ModID == ExlibId)
        )
        .Select(mod => mod.Info.ModID),
    ];

  public IRecordingSession? Begin(ICoreAPI api, IRecordingSink sink) =>
    new ExlibRecordingSession(api, sink);

  private static JToken Config()
  {
    var sections = new JArray();
    foreach (
      string code in ExConfigProfiles.Codes.Order(StringComparer.Ordinal)
    )
    {
      if (!ExConfigProfiles.TryGet(code, out IExConfigAccess config))
        continue;
      sections.Add(
        new JObject
        {
          ["modId"] = config.ModId,
          ["file"] = config.FileName,
          ["values"] = JToken.Parse(config.ExportJson()),
        }
      );
    }
    return sections;
  }
}
#endif
