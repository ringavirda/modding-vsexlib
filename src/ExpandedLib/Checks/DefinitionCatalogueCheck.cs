using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Checks;

/// <summary>
/// Checks that every block definition a domain declares produced a registered block,
/// matching its code and variant groups against <see cref="ICheckSource.BlockCodes"/>.
/// </summary>
public static class DefinitionCatalogueCheck {
  /// <summary>Every def in <paramref name="domain"/> that produced no registered block, as the check's <see cref="CheckResult"/>.</summary>
  public static CheckResult Run(ICheckSource source, string domain) {
    AssetLocation[] registered = [.. source.BlockCodes];

    var errors = new List<string>();
    foreach (ExBlockDef def in source.BlockDefinitions(domain)) {
      bool resolves = Patterns(def.Domain, def.Code, def.ToJson())
        .Select(p => new AssetLocation(p))
        .Any(pattern =>
          registered.Any(code => WildcardUtil.Match(pattern, code))
        );

      if (!resolves)
        errors.Add(
          $"{domain}:{def.Code} registers no block matching '{def.Domain}:{def.Code}*' - the "
            + "def is registered but the loader produced no block for it"
        );
    }
    return new CheckResult("DefinitionCatalogue", domain, errors);
  }

  // Code patterns a block or item def expands into via its variant groups; a property group stands
  // in as a wildcard, and so do all groups of a def that combines one other than by multiplying.
  internal static IEnumerable<string> Patterns(
    string domain,
    string code,
    JToken json
  ) {
    var groups = new List<string[]>();
    if (json["variantgroups"] is JArray vg)
      foreach (JToken g in vg) {
        if (
          (string?)g["combine"] is { } combine
          && !combine.Equals("multiply", StringComparison.OrdinalIgnoreCase)
        )
          return [$"{domain}:{code}-*"];
        groups.Add(
          g["states"] is JArray arr ? [.. arr.Select(s => (string)s!)] : ["*"]
        );
      }

    IEnumerable<string> codes = [$"{domain}:{code}"];
    foreach (string[] states in groups)
      codes = codes.SelectMany(c => states.Select(s => c + "-" + s));
    return codes;
  }
}
