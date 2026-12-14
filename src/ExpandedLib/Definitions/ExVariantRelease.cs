using System.Collections.Generic;

namespace ExpandedLib.Definitions;

/// <summary>The codes of one def that belong to a release other than the def's own.</summary>
/// <param name="release">The release name.</param>
/// <param name="wildcards">Variant-code wildcards as vanilla's <c>skipVariants</c> matches them,
/// <c>domain:</c> optional.</param>
public sealed class ExVariantRelease(
  string release,
  IReadOnlyList<string> wildcards
) {
  /// <summary>The release name.</summary>
  public string Release { get; } = release;

  /// <summary>The variant-code wildcards.</summary>
  public IReadOnlyList<string> Wildcards { get; } = wildcards;
}
