#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using Vintagestory.API.Common;

namespace ExpandedLib.Bills;

/// <summary>The jobs of the shared job format as edges, at the bench: the inputs consumed, the tools of a hand-step
/// job's steps kept, the byproducts credited. A vice route reads as it did when it was a sequenced grid recipe. The edges
/// of a domain come in id order, so the first way to a part does not turn on its file's name.</summary>
/// <param name="jobs">The jobs read; <see cref="JobRegistry.Shared"/> when null.</param>
/// <param name="sequences">The craft sequences a hand-step job is filed in; the shared registry when null.</param>
internal sealed class JobBillSource(
  JobRegistry? jobs = null,
  CraftSequenceRegistry? sequences = null
) : IBillSource
{
  /// <summary>The <see cref="BillEdge.Source"/> of a job's edge.</summary>
  internal const string Source = "job";

  public IEnumerable<BillEdge> Edges(IWorldAccessor world)
  {
    JobRegistry registry = jobs ?? JobRegistry.Shared;
    foreach (
      Job job in registry
        .Jobs.GroupBy(j => new AssetLocation(j.Id).Domain)
        .SelectMany(d => d.OrderBy(j => j.Id, System.StringComparer.Ordinal))
    )
      if (Edge(registry.Resolved(job, world)) is { } edge)
        yield return edge;
  }

  /// <summary>The edge of one job; null when its part resolves to nothing or is a <c>game:</c> code.</summary>
  internal BillEdge? Edge(ResolvedJob job)
  {
    if (
      job.Output.ResolvedItemStack is not { } made
      || made.Collectible.Code.Domain == "game"
    )
      return null;
    CraftSequence? sequence = (
      sequences ?? CraftSequenceRegistry.Shared
    ).Sequence(job.Job.Machine, job.Job.Id);
    BillDepartment department =
      (jobs ?? JobRegistry.Shared).Machine(job.Job.Machine) is { } machine
      && System.Enum.TryParse(
        machine.Department,
        true,
        out BillDepartment named
      )
        ? named
        : BillDepartment.Bench;
    List<BillInput> inputs = GridBillSource.Inputs(job.Inputs);
    foreach (CraftStep step in sequence?.Steps ?? [])
    foreach (string? tool in new[] { step.Tool, step.Offhand })
      if (!string.IsNullOrEmpty(tool))
        inputs.Add(new BillInput(tool, 1, BillUse.Kept));
    return new BillEdge(
      made.Collectible.Code.ToString(),
      made.StackSize,
      department,
      [
        .. inputs
          .GroupBy(i => (i.Code, i.Use))
          .Select(g => g.First() with { Quantity = g.Sum(i => i.Quantity) }),
      ],
      [
        .. job.Job.Byproducts.Select(b => new BillInput(
          new AssetLocation(b.Code).ToString(),
          b.Quantity
        )),
      ],
      job.Job.Machine,
      Source,
      Sequence: sequence,
      Job: job.Job.Id
    );
  }
}
#endif
