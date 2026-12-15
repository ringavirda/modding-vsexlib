using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Machining;

/// <summary>
/// The cuts of <see cref="MachiningJobRegistry"/>: one edge per job and machine kind that does it, with a
/// hand edge at the bench machine of a <see cref="MachiningJob.Hand"/> route. A job naming no kinds is
/// offered at every kind that declares its step.
/// </summary>
/// <param name="jobs">The jobs read; <see cref="MachiningJobRegistry.Shared"/> when null.</param>
/// <param name="kinds">The machine kinds a job with no named kinds is offered at; <see cref="MachineKindRegistry.Shared"/> when null.</param>
/// <param name="sequences">The craft sequences a hand route's steps are counted in; <see cref="CraftSequenceRegistry.Shared"/> when null.</param>
/// <param name="registeredOnly">Whether a job is left out when its input or output is no collectible of the world, and a machine kind when no block of the world names it; a mod that withholds blocks and items from a release leaves their kinds and jobs declared.</param>
public sealed class MachiningJobTextSource(
  MachiningJobRegistry? jobs = null,
  MachineKindRegistry? kinds = null,
  CraftSequenceRegistry? sequences = null,
  bool registeredOnly = false
) : IProcessTextSource {
  /// <summary>The source's <see cref="Id"/>.</summary>
  public const string SourceId = "exlib:machiningjobs";

  /// <inheritdoc />
  public string Id => SourceId;

  /// <inheritdoc />
  public IEnumerable<ProcessEdge> Edges(IWorldAccessor world) {
    MachiningJobRegistry registry = jobs ?? MachiningJobRegistry.Shared;
    MachineKindRegistry offering = kinds ?? MachineKindRegistry.Shared;
    CraftSequenceRegistry craft = sequences ?? CraftSequenceRegistry.Shared;
    HashSet<string> built = registeredOnly
      ?
      [
        .. world
          .Blocks.Select(b =>
            b?.Attributes?[MachineKind.AttributeKey].AsString()
          )
          .OfType<string>(),
      ]
      : [];
    bool Present(string code) =>
      world.GetItem(new AssetLocation(code)) != null
      || world.GetBlock(new AssetLocation(code)) != null;
    foreach (MachiningJob job in registry.All) {
      if (registeredOnly && !(Present(job.Input) && Present(job.Output)))
        continue;
      IEnumerable<string> machines = (
        job.Machines.Count > 0
          ? job.Machines
          : offering.Offering(job.Step).Select(k => k.Code)
      ).Where(m => !registeredOnly || built.Contains(m));
      foreach (string machine in machines)
        yield return new ProcessEdge(
          job.Input,
          1,
          job.Output,
          job.Count,
          SourceId,
          "exlib:processtext-step-" + job.Step,
          ProcessText.StationKey(machine),
          false,
          [],
          Action: ProcessText.ActionKey("step-" + job.Step, machine)
        );
      if (job.Hand is { } hand) {
        CraftSequence? sequence = craft.Sequence(hand.Machine, hand.Recipe);
        yield return new ProcessEdge(
          job.Input,
          1,
          job.Output,
          job.Count,
          SourceId,
          ExlibLang.ProcesstextCraft,
          ProcessText.StationKey(hand.Machine),
          true,
          sequence is null
            ? []
            :
            [
              new ProcessDetail(
                ExlibLang.ProcesstextSteps,
                sequence.Steps.Length.ToString()
              ),
            ],
          Action: sequence is null
            ? null
            : ProcessText.ActionKey("craft", hand.Machine),
          ActionArgs: sequence is null ? null : [sequence.Steps.Length]
        );
      }
    }
  }
}
