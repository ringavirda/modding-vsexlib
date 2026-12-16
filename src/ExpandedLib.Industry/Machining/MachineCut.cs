using System;
using ExpandedLib.Catalogues;

namespace ExpandedLib.Industry.Machining;

/// <summary>Why a machine will or will not cut the piece in front of it.</summary>
public enum MachineCutVerdict {
  /// <summary>The cut can run.</summary>
  Ready,

  /// <summary>No job for this piece at a step this machine kind declares.</summary>
  NoJob,

  /// <summary>No tool is fitted.</summary>
  NoTool,

  /// <summary>The fitted tool is not the kind the step takes.</summary>
  WrongTool,

  /// <summary>The fitted tool's temper is below the job's floor.</summary>
  TierShort,

  /// <summary>The job's diagram is not fixed: the input has several jobs and none is chosen yet.</summary>
  NoFixture,

  /// <summary>The chips slot cannot take the job's byproducts.</summary>
  ChipsFull,

  /// <summary>The drive is not turning.</summary>
  NoDrive,

  /// <summary>The cut stands at the job's <see cref="MachiningJob.TurnAt"/> and the piece is not turned over yet.
  /// <see cref="BlockEntityMachineTool"/> answers it; <see cref="MachineCut.Verdict"/> never does.</summary>
  TurnDue,
}

/// <summary>
/// The world-free arithmetic of a machine tool's cut: whether it may start, the load it puts on its drive,
/// the progress a tick credits and the time the same job takes by hand.
/// </summary>
public static class MachineCut {
  /// <summary>Game seconds that pass in one real second, the machine's own conversion for held hand time.</summary>
  public const double GameSecondsPerRealSecond = 30d;

  /// <summary>Scale of the square root in the route times: seconds = sqrt(E / P / <see cref="GameSecondsPerRealSecond"/>) times this.</summary>
  public const double RootScale = 0.1d;

  /// <summary>Fewest real seconds a hand route's cutting steps take together, s.</summary>
  public const double HandMinSeconds = 2d;

  /// <summary>Most real seconds a hand route's cutting steps take together, s.</summary>
  public const double HandMaxSeconds = 24d;

  /// <summary>Fewest real seconds a machine job takes at the rated speed, s.</summary>
  public const double JobMinSeconds = 1d;

  /// <summary>Most real seconds a machine job takes at the rated speed, s.</summary>
  public const double JobMaxSeconds = 12d;

  /// <summary>
  /// Decides whether <paramref name="job"/> can run at <paramref name="kind"/>; the first failing check is returned,
  /// in the order of <see cref="MachineCutVerdict"/>.
  /// </summary>
  /// <param name="job">The job for the piece mounted, or null when there is none.</param>
  /// <param name="kind">The machine kind.</param>
  /// <param name="tool">The fitted tool's spec, or null when none is fitted.</param>
  /// <param name="fixturePresent">Whether the job's diagram is fixed for the piece, or the input has one job.</param>
  /// <param name="chipsFree">Whether the chips slot can take the job's byproducts.</param>
  /// <param name="speed">The drive's speed, rad/s; 0 or less is no drive.</param>
  public static MachineCutVerdict Verdict(
    MachiningJob? job,
    MachineKind kind,
    MachineToolSpec? tool,
    bool fixturePresent,
    bool chipsFree,
    float speed
  ) {
    MachineKindStep? step = job is null ? null : kind.StepOf(job.Step);
    if (job is null || step is null || !OffersTo(job, kind))
      return MachineCutVerdict.NoJob;
    if (tool is null)
      return MachineCutVerdict.NoTool;
    if (
      !string.Equals(
        tool.Kind,
        step.Tooling,
        StringComparison.OrdinalIgnoreCase
      )
    )
      return MachineCutVerdict.WrongTool;
    if (tool.Tier < job.MinTier)
      return MachineCutVerdict.TierShort;
    if (job.Fixture is not null && !fixturePresent)
      return MachineCutVerdict.NoFixture;
    if (!chipsFree)
      return MachineCutVerdict.ChipsFull;
    if (speed <= 0f)
      return MachineCutVerdict.NoDrive;
    return MachineCutVerdict.Ready;
  }

  /// <summary>Whether <paramref name="job"/> is offered at <paramref name="kind"/>: its machine list is empty or names the kind.</summary>
  public static bool OffersTo(MachiningJob job, MachineKind kind) {
    if (job.Machines.Count == 0)
      return true;
    foreach (string code in job.Machines)
      if (string.Equals(code, kind.Code, StringComparison.OrdinalIgnoreCase))
        return true;
    return false;
  }

  /// <summary>
  /// Energy a resolved job takes, J: its own <c>energy</c>, else its removed mass times the material's energy for
  /// <paramref name="motion"/>.
  /// </summary>
  /// <returns>0 when the job declares no energy and has no resolved material.</returns>
  public static float Energy(
    MachiningJob job,
    CutMotion motion,
    CuttingMaterialRegistry? materials = null
  ) {
    if (job.Energy is { } declared)
      return declared;
    materials ??= CuttingMaterialRegistry.Shared;
    if (
      job.ResolvedMaterial is null
      || !materials.TryGet(job.ResolvedMaterial, out CuttingMaterial? m)
    )
      return 0f;
    return job.RemovedKg * m!.EnergyFor(motion);
  }

  /// <summary>
  /// Energy a run is credited against, J: the game energy of <see cref="JobSeconds"/> at the step's power, so the
  /// job takes that many real seconds at the rated speed. <see cref="Energy"/> stays the period energy that wear,
  /// sheds and the load torque read.
  /// </summary>
  /// <returns>0 when <see cref="Energy"/> is 0 or the step has no power.</returns>
  public static float GameEnergy(
    MachiningJob job,
    MachineKindStep step,
    CuttingMaterialRegistry? materials = null
  ) =>
    (float)(
      GameSecondsPerRealSecond
      * JobSeconds(Energy(job, step.Motion, materials), step.Power)
      * step.Power
    );

  /// <summary>
  /// Real seconds a machine job takes at the rated speed: sqrt(E / P / <see cref="GameSecondsPerRealSecond"/>) times
  /// <see cref="RootScale"/>, within <see cref="JobMinSeconds"/> and <see cref="JobMaxSeconds"/>.
  /// </summary>
  /// <param name="energy">The job's period energy, J.</param>
  /// <param name="power">The step's cut power, W; 0 or less returns 0.</param>
  /// <returns>0 when <paramref name="energy"/> is 0 or less.</returns>
  public static double JobSeconds(double energy, float power) =>
    Scaled(energy, power, JobMinSeconds, JobMaxSeconds);

  private static double Scaled(
    double energy,
    float power,
    double min,
    double max
  ) =>
    energy <= 0d || power <= 0f
      ? 0d
      : Math.Clamp(
        Math.Sqrt(energy / power / GameSecondsPerRealSecond) * RootScale,
        min,
        max
      );

  /// <summary>Torque a cut puts on the drive, N*m: the step's power over the kind's rated speed while cutting, 0 idle.</summary>
  public static float LoadTorque(
    MachineKind kind,
    MachineKindStep step,
    bool cutting
  ) => cutting ? step.Power / kind.RatedSpeed : 0f;

  /// <summary>
  /// Joules a tick delivers to the cut: the load's torque times the run's actual speed times the game seconds
  /// elapsed, clamped to <paramref name="remaining"/>.
  /// </summary>
  /// <param name="torque">The cut's load torque, N*m.</param>
  /// <param name="speed">The run's speed, rad/s; 0 or less delivers nothing.</param>
  /// <param name="gameSeconds">Game seconds since the last credit.</param>
  /// <param name="remaining">Joules the job still needs.</param>
  public static double Credit(
    float torque,
    float speed,
    double gameSeconds,
    double remaining
  ) {
    if (speed <= 0f || gameSeconds <= 0d || remaining <= 0d)
      return 0d;
    return Math.Min(torque * (double)speed * gameSeconds, remaining);
  }

  /// <summary>
  /// Real seconds the cutting steps of the same job take by hand: sqrt(E / P / <see cref="GameSecondsPerRealSecond"/>)
  /// times <see cref="RootScale"/>, within <see cref="HandMinSeconds"/> and <see cref="HandMaxSeconds"/>.
  /// </summary>
  /// <param name="energy">The job's period energy, J.</param>
  /// <param name="handPower">A man's sustained power at the motion, W; 0 or less returns 0.</param>
  /// <returns>0 when <paramref name="energy"/> is 0 or less.</returns>
  public static double HandSeconds(double energy, float handPower) =>
    Scaled(energy, handPower, HandMinSeconds, HandMaxSeconds);
}
