using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using ExpandedLib.Catalogues;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Industry.Machining;

/// <summary>Reads how far a piece taken out of a machine tool part cut had come, from the attributes
/// <see cref="BlockEntityMachineTool.TakeWork"/> leaves on it.</summary>
/// <param name="jobs">The jobs read; <see cref="MachiningJobRegistry.Shared"/> when null.</param>
/// <param name="kinds">The kinds read; <see cref="MachineKindRegistry.Shared"/> when null.</param>
public sealed class MachineProgressReader(
  MachiningJobRegistry? jobs = null,
  MachineKindRegistry? kinds = null
) : IProgressReader {
  private MachiningJobRegistry Jobs => jobs ?? MachiningJobRegistry.Shared;

  private MachineKindRegistry Kinds => kinds ?? MachineKindRegistry.Shared;

  /// <inheritdoc />
  public bool Claims(CollectibleObject collectible) =>
    collectible.Code?.ToString() is { } code
    && Jobs.All.Any(j =>
      string.Equals(j.Input, code, StringComparison.OrdinalIgnoreCase)
    );

  /// <inheritdoc />
  public bool TryRead(
    ItemStack stack,
    [NotNullWhen(true)] out ProgressState? state
  ) {
    state = null;
    float within = WorkProgress.Within(stack.Attributes);
    if (
      within <= 0f
      || !WorkProgress.TryParseMachine(
        WorkProgress.Route(stack.Attributes),
        out string kindCode,
        out string step
      )
      || !Kinds.TryGet(kindCode, out MachineKind? kind)
      || stack.Collectible.Code?.ToString() is not { } code
    )
      return false;
    string? fixture = stack.Attributes.GetString(WorkProgress.FixtureKey);
    var offered = Jobs.JobsFor(step, code)
      .Where(j => MachineCut.OffersTo(j, kind))
      .ToList();
    MachiningJob? job =
      offered.FirstOrDefault(j =>
        string.Equals(j.Fixture, fixture, StringComparison.OrdinalIgnoreCase)
      ) ?? offered.FirstOrDefault();
    if (job is null || kind.StepOf(step) is not { } kindStep)
      return false;
    string stepName = Lang.GetIfExists("exlib:machine-step-" + step) ?? step;
    string next = Lang.Get(ExlibLang.MachineProgressResume, stepName);
    if (job.Strokes is int strokes) {
      int done = Math.Min((int)within, strokes);
      int total = strokes;
      string unit = ExlibLang.ProgressUnitStrokes;
      if (job.Teeth is int teeth) {
        done = (int)((long)done * teeth / strokes);
        total = teeth;
        unit = ExlibLang.ProgressUnitTeeth;
      }
      state = new ProgressState(job.Output, done, total, unit, next);
      return true;
    }
    float energy = MachineCut.GameEnergy(
      job,
      kindStep,
      CuttingMaterialRegistry.Shared
    );
    if (energy <= 0f)
      return false;
    state = new ProgressState(
      job.Output,
      Math.Clamp((int)MathF.Round(within / energy * 100f), 0, 100),
      100,
      ExlibLang.ProgressUnitPercent,
      next
    );
    return true;
  }
}
