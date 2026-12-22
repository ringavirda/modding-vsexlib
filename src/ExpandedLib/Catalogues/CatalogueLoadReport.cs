using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>One catalogue's load outcome: files read, entries accepted, and the errors, each
/// naming its asset.</summary>
/// <param name="Catalogue">The catalogue's own name ("metals", "liquids", "processroutes"...).</param>
/// <param name="Files">Assets read under the catalogue's path, whether or not each parsed.</param>
/// <param name="Entries">Records accepted into the registry.</param>
/// <param name="Errors">One human-readable message per malformed file or clash.</param>
public sealed record CatalogueLoadReport(
  string Catalogue,
  int Files,
  int Entries,
  IReadOnlyList<string> Errors
) {
  /// <summary>Writes one Notification line summarising the load, then one Error line per entry of
  /// <see cref="Errors"/>, which <c>/exmod verify</c> lists until the next world loads.</summary>
  public void Log(ILogger logger) {
    LoadProblems.Add(this);
    logger.Notification(
      "[exlib] {0}: {1} file(s), {2} entr(ies), {3} error(s)",
      Catalogue,
      Files,
      Entries,
      Errors.Count
    );
    foreach (string error in Errors)
      logger.Error("[exlib] " + error);
  }
}
