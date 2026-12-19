using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Every job of the shared job format: one edge from its worked piece to its made part at its machine, in as many
/// steps as its work has. The words are those <see cref="CraftSequenceTextSource"/> prints for a sequenced recipe, so a
/// route that moves from a grid recipe to a job reads the same in tooltips and the handbook.
/// </summary>
/// <param name="jobs">The jobs read; <see cref="JobRegistry.Shared"/> when null.</param>
public sealed class JobTextSource(JobRegistry? jobs = null) : IProcessTextSource {
  /// <summary>The source's <see cref="Id"/>.</summary>
  public const string SourceId = "exlib:jobs";

  /// <inheritdoc />
  public string Id => SourceId;

  /// <inheritdoc />
  public IEnumerable<ProcessEdge> Edges(IWorldAccessor world) {
    JobRegistry registry = jobs ?? JobRegistry.Shared;
    foreach (Job job in registry.Jobs) {
      int steps = registry.Schema(registry.Machine(job.Machine)?.Work)?.Steps(job) ?? 0;
      foreach (string piece in Pieces(job.Piece))
        yield return Edge(job, piece, steps);
    }
  }

  /// <summary>The codes a worked piece stands for: its code, or one per allowed variant of a wildcard, as the game
  /// expands a grid recipe that names its variants. A wildcard with no variants named stands for none.</summary>
  public static IEnumerable<string> Pieces(JobStack piece) =>
    !piece.Code.Contains('*') ? [piece.Code]
    : piece.AllowedVariants is { Length: > 0 } variants ? variants.Select(v => piece.Code.Replace("*", v))
    : [];

  /// <summary>The edge of one job from <paramref name="piece"/>, a code its worked piece stands for, to its first
  /// output; later inputs show as extras.</summary>
  public static ProcessEdge Edge(Job job, string piece, int steps) {
    var details = new List<ProcessDetail>();
    if (steps > 0)
      details.Add(new ProcessDetail(ExlibLang.ProcesstextSteps, steps.ToString()));
    details.AddRange(
      RecipeInputs.Extras([(piece, job.Piece.Quantity), .. job.Inputs.Skip(1).Select(i => (i.Code, i.Quantity))])
    );
    return new ProcessEdge(
      piece,
      job.Piece.Quantity,
      job.Product.Code,
      job.Product.Quantity,
      SourceId,
      ExlibLang.ProcesstextCraft,
      ProcessText.StationKey(job.Machine),
      false,
      [.. details],
      Action: ProcessText.ActionKey("craft", job.Machine),
      ActionArgs: [steps]
    );
  }
}
