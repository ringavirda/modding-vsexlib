using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Definitions;

/// <summary>The releases of each domain and which of them a process ships. A def marked with a
/// release later in its domain's order than the shipped one is withheld: absent from
/// <see cref="ExDefinitions.Blocks"/> and <see cref="ExDefinitions.Items"/>, listed in
/// <see cref="ExDefinitions.Withheld"/>.</summary>
/// <remarks>The shipped release of a domain is decided, highest first, by the internal override
/// (the test harness sets it to ship everything), the <c>EXLIB_RELEASE</c> environment variable
/// (<c>all</c> or a release name, read once per process) and the domain's declaration
/// (<see cref="ExShipsAttribute"/> or <see cref="Declare"/>). A domain with no declaration ships
/// everything. Declarations outlive <see cref="ExDefinitions.Clear"/>.</remarks>
public static class ExReleases {
  private static readonly object Gate = new();
  private static readonly Dictionary<
    string,
    (string Ships, string[] Order)
  > _declared = new(StringComparer.Ordinal);
  private static readonly Dictionary<
    string,
    List<(string Release, string[] Names)>
  > _pages = new(StringComparer.Ordinal);
  private static readonly Dictionary<
    string,
    List<(string Release, string[] Paths)>
  > _assets = new(StringComparer.Ordinal);
  private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);
  private static string? _override;
  private static string? _env = Environment.GetEnvironmentVariable(
    "EXLIB_RELEASE"
  );

  internal static int Version { get; private set; }

  /// <summary>Declares the release <paramref name="domain"/> ships and the order of its releases,
  /// replacing an earlier declaration of the domain.</summary>
  /// <param name="domain">The asset domain.</param>
  /// <param name="ships">The release the domain ships.</param>
  /// <param name="order">Every release of the domain, earliest first. A <paramref name="ships"/>
  /// the order does not name is logged and ships everything.</param>
  public static void Declare(
    string domain,
    string ships,
    IEnumerable<string> order
  ) {
    string[] ordered = [.. order];
    lock (Gate)
      _declared[domain] = (ships, ordered);
    if (Array.IndexOf(ordered, ships) < 0)
      LogOnce(
        $"[exlib] {domain} ships release '{ships}' that its order does not name"
      );
    Touch();
  }

  /// <summary>Marks the handbook descriptors <c>config/handbook/{name}.json</c> of
  /// <paramref name="domain"/> as belonging to <paramref name="release"/>; a client whose domain
  /// does not ship it drops them before the handbook reads them. Replaces an earlier marking of the
  /// same domain and release.</summary>
  /// <param name="domain">The asset domain.</param>
  /// <param name="release">The release the pages belong to; one the domain's order does not name
  /// is logged and the pages stay.</param>
  /// <param name="names">The descriptors' file names without folder or extension.</param>
  public static void MarkPages(
    string domain,
    string release,
    IEnumerable<string> names
  ) {
    string[] listed = [.. names];
    lock (Gate) {
      if (!_pages.TryGetValue(domain, out var marks))
        _pages[domain] = marks = [];
      marks.RemoveAll(m => m.Release == release);
      marks.Add((release, listed));
    }
  }

  /// <summary>Marks asset files of <paramref name="domain"/> as belonging to
  /// <paramref name="release"/>; a process whose domain does not ship it drops them from the asset
  /// manager before the game's patch loader reads <c>patches/</c>, and the test harness's shipped
  /// load does the same. Replaces an earlier marking of the same domain and release.</summary>
  /// <param name="domain">The asset domain.</param>
  /// <param name="release">The release the files belong to; one the domain's order does not name
  /// is logged and the files stay.</param>
  /// <param name="paths">Paths relative to the domain's assets root, with the extension, such as
  /// <c>patches/vanilla/workitem-steel.json</c>.</param>
  public static void MarkAssets(
    string domain,
    string release,
    params string[] paths
  ) {
    lock (Gate) {
      if (!_assets.TryGetValue(domain, out var marks))
        _assets[domain] = marks = [];
      marks.RemoveAll(m => m.Release == release);
      marks.Add((release, [.. paths]));
    }
  }

  /// <summary>The full <c>domain:code</c> of every code of a withheld def and every withheld
  /// variant code of a shipped def, from each def's explicit variant groups. A group sourced from
  /// a worldproperty has no known states: a def holding one contributes no codes, and a recipe
  /// entry naming its codes is dropped by prefix instead (<see cref="ExDefinitions.BuildRecipeAssets"/>).</summary>
  public static IReadOnlySet<string> WithheldCodes =>
    ExDefinitions.ShippedView().Codes;

  /// <summary>Ship-all (<c>"*"</c>), up to a release (its name) or no override (null); outranks
  /// the environment and the declarations.</summary>
  internal static string? Override {
    get => _override;
    set {
      _override = value;
      Touch();
    }
  }

  /// <summary>The <c>EXLIB_RELEASE</c> value: <c>all</c>, a release name or null.</summary>
  internal static string? Env {
    get => _env;
    set {
      _env = value;
      Touch();
    }
  }

  internal static void Touch() => Version++;

  // The descriptor locations of every marked page whose release is later than the shipped one.
  internal static List<AssetLocation> WithheldPages() {
    var found = new List<AssetLocation>();
    (string Domain, string Release, string[] Names)[] marks;
    lock (Gate)
      marks =
      [
        .. _pages.SelectMany(d =>
          d.Value.Select(m => (d.Key, m.Release, m.Names))
        ),
      ];
    foreach (var (domain, release, names) in marks)
      if (IsWithheld(domain, release, domain + " handbook pages"))
        found.AddRange(
          names.Select(n => new AssetLocation(
            domain,
            "config/handbook/" + n + ".json"
          ))
        );
    return found;
  }

  // The locations of every marked asset file whose release is later than the shipped one.
  internal static List<AssetLocation> WithheldAssets() {
    var found = new List<AssetLocation>();
    (string Domain, string Release, string[] Paths)[] marks;
    lock (Gate)
      marks =
      [
        .. _assets.SelectMany(d =>
          d.Value.Select(m => (d.Key, m.Release, m.Paths))
        ),
      ];
    foreach (var (domain, release, paths) in marks)
      if (IsWithheld(domain, release, domain + " assets"))
        found.AddRange(paths.Select(p => new AssetLocation(domain, p)));
    return found;
  }

  internal static void DeclareFrom(
    System.Reflection.Assembly asm,
    string domain
  ) {
    ExShipsAttribute? ships = (ExShipsAttribute?)
      Attribute.GetCustomAttribute(asm, typeof(ExShipsAttribute));
    if (ships != null)
      Declare(
        domain,
        ships.Ships,
        ships.Order is { Length: > 0 } ? ships.Order : [ships.Ships]
      );
    foreach (
      ExReleasePagesAttribute pages in Attribute.GetCustomAttributes(
        asm,
        typeof(ExReleasePagesAttribute)
      )
    )
      MarkPages(domain, pages.Release, pages.Names);
    foreach (
      ExReleaseAssetsAttribute assets in Attribute.GetCustomAttributes(
        asm,
        typeof(ExReleaseAssetsAttribute)
      )
    )
      MarkAssets(domain, assets.Release, assets.Paths);
  }

  // Whether `release` of `domain` is later than the shipped one. A release the order does not
  // name ships, with one logged error per (domain, release, owner).
  internal static bool IsWithheld(string domain, string release, string owner) {
    (string Ships, string[] Order) declared;
    lock (Gate)
      if (!_declared.TryGetValue(domain, out declared))
        return false;
    string? shipped = ShippedRelease(declared);
    if (shipped == null)
      return false;
    int rank = Array.IndexOf(declared.Order, release);
    if (rank < 0) {
      LogOnce(
        $"[exlib] {owner} names release '{release}' that {domain} does not order"
      );
      return false;
    }
    return rank > Array.IndexOf(declared.Order, shipped);
  }

  // The release a domain ships under the override layers; null ships everything.
  private static string? ShippedRelease((string Ships, string[] Order) declared) {
    string? layer = _override ?? _env;
    if (layer == "*" || layer == "all")
      return null;
    string shipped = layer ?? declared.Ships;
    return Array.IndexOf(declared.Order, shipped) < 0 ? null : shipped;
  }

  private static void LogOnce(string message) {
    bool first;
    lock (Gate)
      first = _logged.Add(message);
    if (first)
      ExDefinitions.Logger?.Error(message);
  }

  // The qualified codes of a def's explicit variant groups, less its own skipVariants.
  internal static IEnumerable<string> Expand(
    string domain,
    string code,
    JObject root
  ) {
    var paths = new List<string> { code };
    if (root["variantgroups"] is JArray groups)
      foreach (JToken group in groups) {
        if (group["states"] is not JArray states)
          return [];
        paths =
        [
          .. paths.SelectMany(p => states.Select(s => p + "-" + (string)s!)),
        ];
      }
    string[] skipped = root["skipVariants"] is JArray skip
      ? [.. skip.Select(s => (string)s!)]
      : [];
    return paths
      .Where(p => !skipped.Any(w => Matches(w, domain, p)))
      .Select(p => domain + ":" + p);
  }

  // Adds the wildcards of every withheld variant release to json's skipVariants, after its own.
  internal static void MergeSkips(
    JObject json,
    string domain,
    string owner,
    IReadOnlyList<ExVariantRelease> variants
  ) {
    var added = variants
      .Where(v => IsWithheld(domain, v.Release, owner))
      .SelectMany(v => v.Wildcards)
      .ToList();
    if (added.Count == 0)
      return;
    var skip = json["skipVariants"] as JArray ?? [];
    foreach (string wildcard in added)
      if (!skip.Any(t => (string?)t == wildcard))
        skip.Add(wildcard);
    json["skipVariants"] = skip;
  }

  internal static bool Matches(string wildcard, string domain, string path) {
    int colon = wildcard.IndexOf(':');
    if (colon < 0)
      return WildcardUtil.Match(wildcard, path);
    return WildcardUtil.Match(wildcard[..colon], domain)
      && WildcardUtil.Match(wildcard[(colon + 1)..], path);
  }
}
