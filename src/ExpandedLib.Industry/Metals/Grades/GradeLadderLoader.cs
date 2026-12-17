using System.Collections.Generic;
using ExpandedLib.Catalogues;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Industry.Metals;

/// <summary>Reads the grade ladder catalogue, every domain's <c>config/gradeladders/*.json</c>, and
/// populates <see cref="GradeLadders"/> from it. Membership is resolved afterwards, by
/// <see cref="GradeLadders.Resolve"/>.</summary>
internal sealed class GradeLadderLoader
  : ContributedCatalogueLoader<GradeLadder, GradeLadders> {
  internal const string CataloguePath = "config/gradeladders/";

  private static readonly GradeLadderLoader _instance = new();

  private static readonly HashSet<string> RootKeys =
  [
    "code",
    "grades",
    "members",
    "anchor",
  ];
  private static readonly HashSet<string> StepKeys =
  [
    "grade",
    "name",
    "durability",
    "speed",
    "attack",
    "toward",
  ];

  private GradeLadderLoader() { }

  protected override string AssetPath => CataloguePath;
  protected override string CatalogueName => "gradeladders";

  protected override IReadOnlyList<string> UnknownKeys(JsonObject root) {
    var unknown = new List<string>(JsonKeyAudit.UnknownKeys(root, RootKeys));
    foreach (JsonObject step in root["grades"].AsArray() ?? [])
      unknown.AddRange(JsonKeyAudit.UnknownKeys(step, StepKeys));
    return unknown;
  }

  protected override bool TryParse(
    JsonObject root,
    out GradeLadder ladder,
    out string? error
  ) {
    bool ok = GradeLadder.TryParse(root, out GradeLadder? parsed, out error);
    ladder = parsed!;
    return ok;
  }

  protected override IReadOnlyList<string> Contribute(
    GradeLadders registry,
    GradeLadder ladder
  ) => registry.Register(ladder);

  protected override int CountEntries(GradeLadder ladder) => 1;

  protected override CatalogueContributors Contributors(
    GradeLadders registry
  ) => GradeLadders.Contributors;

  protected override void Clear(GradeLadders registry) => registry.Clear();

  /// <summary>Parses <paramref name="files"/> and replaces <paramref name="registry"/>'s contents
  /// with them (the shared registry when null). Asset-free; runs headless.</summary>
  internal static List<string> Load(
    IEnumerable<(string Source, string Json)> files,
    GradeLadders? registry = null
  ) => _instance.MergeFiles(files, registry ?? GradeLadders.Shared);

  /// <summary>Reads the catalogue, repopulates the shared registry and runs its code
  /// contributors.</summary>
  internal static CatalogueLoadReport Load(ICoreAPI api) =>
    _instance.LoadCatalogue(api, GradeLadders.Shared);
}
