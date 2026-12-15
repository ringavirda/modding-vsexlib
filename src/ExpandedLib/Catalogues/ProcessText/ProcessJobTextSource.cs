using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The terminal jobs of <see cref="ProcessJobRegistry"/>: one edge per job, from its input to
/// <see cref="ProcessJob.Count"/> of its output, at the machine the job is filed under. The verb is the
/// lang key <c>exlib:processtext-job-</c> and the machine key, which the mod that declares the jobs supplies.
/// </summary>
/// <remarks>The action is <see cref="ProcessText.ActionKey"/> of <c>job</c> and the machine. A staged job, which
/// takes a piece at a gauge, is <see cref="ProcessEdge.HandbookOnly"/>: the tooltip of the item names it by the
/// route that brings the piece there.</remarks>
/// <param name="jobs">The jobs read; <see cref="ProcessJobRegistry.Shared"/> when null.</param>
public sealed class ProcessJobTextSource(ProcessJobRegistry? jobs = null)
  : IProcessTextSource {
  /// <summary>The source's <see cref="Id"/>.</summary>
  public const string SourceId = "exlib:processjobs";

  /// <inheritdoc />
  public string Id => SourceId;

  /// <inheritdoc />
  public IEnumerable<ProcessEdge> Edges(IWorldAccessor world) {
    ProcessJobRegistry registry = jobs ?? ProcessJobRegistry.Shared;
    foreach (string machine in registry.Machines)
      foreach (ProcessJob job in registry.Jobs(machine))
        yield return new ProcessEdge(
          job.Input,
          job.InputCount,
          job.Output,
          job.Count,
          SourceId,
          "exlib:processtext-job-" + machine,
          ProcessText.StationKey(machine),
          false,
          [],
          Action: ProcessText.ActionKey("job", machine),
          HandbookOnly: job.Stage != null
        );
  }
}
