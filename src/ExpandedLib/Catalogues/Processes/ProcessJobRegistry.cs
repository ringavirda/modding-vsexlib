using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Registries;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The merged catalogue of every terminal job, keyed by machine. A second job on one input is
/// reported and the first stands. World-free; runs headless.
/// </summary>
public sealed class ProcessJobRegistry {
  /// <summary>The process-wide catalogue, repopulated at <c>AssetsFinalize</c>.</summary>
  public static ProcessJobRegistry Shared { get; } = new();

  /// <summary>Code contributions to <see cref="Shared"/>, invoked by <see cref="ProcessJobLoader"/>
  /// after its JSON read on every <c>Load(ICoreAPI)</c>; emptied when a world starts loading.</summary>
  public static CatalogueContributors Contributors { get; } = new();

  /// <summary>Empties <see cref="Shared"/> and drops every contributor; run when a world starts
  /// loading.</summary>
  internal static void ResetForWorld() {
    Shared.Clear();
    Contributors.Clear();
  }

  private readonly Dictionary<string, List<ProcessJob>> _byMachine = new(
    StringComparer.OrdinalIgnoreCase
  );

  /// <summary>
  /// Merges <paramref name="set"/> into the machine it names. Returns one human-readable message per job
  /// whose input another job already claims. A job the shipped release withholds
  /// (<see cref="ExDefinitions.BuildRecipeAssets"/>) is left out without a message.
  /// </summary>
  public IReadOnlyList<string> Contribute(ProcessJobSet set) {
    if (!_byMachine.TryGetValue(set.Machine, out List<ProcessJob>? jobs))
      _byMachine[set.Machine] = jobs = [];

    var conflicts = new List<string>();
    foreach (ProcessJob job in set.Jobs) {
      if (NamesWithheld(job))
        continue;
      ProcessJob? held = jobs.FirstOrDefault(j =>
        j.Matches(job.Input, job.Stage, job.Family)
      );
      if (held != null) {
        if (held.Output != job.Output || held.Count != job.Count)
          conflicts.Add(
            $"{set.Machine}: '{job.Input}' already yields {held.Count} x '{held.Output}', so "
              + $"{job.Count} x '{job.Output}' is ignored; the first declaration stands"
          );
        continue;
      }
      jobs.Add(job);
    }
    return conflicts;
  }

  internal static bool NamesWithheld(ProcessJob job) =>
    ExDefinitions.NamesOnlyWithheld(job.Input)
    || ExDefinitions.NamesOnlyWithheld(job.Output);

  /// <summary>Every job <paramref name="machine"/> can do, in declaration order.</summary>
  public IReadOnlyList<ProcessJob> Jobs(string? machine) =>
    machine != null
    && _byMachine.TryGetValue(machine, out List<ProcessJob>? jobs)
      ? jobs
      : [];

  /// <summary>The job <paramref name="machine"/> has for a piece of <paramref name="input"/> at
  /// <paramref name="stage"/> on <paramref name="family"/>, or null. A staged job is preferred.</summary>
  public ProcessJob? Job(
    string? machine,
    string? input,
    float? stage,
    string? family
  ) {
    if (input == null)
      return null;
    IReadOnlyList<ProcessJob> jobs = Jobs(machine);
    return jobs.FirstOrDefault(j =>
        j.Stage != null && j.Matches(input, stage, family)
      )
      ?? jobs.FirstOrDefault(j =>
        j.Stage == null && j.Matches(input, stage, family)
      );
  }

  /// <summary>The machines with at least one job.</summary>
  public IReadOnlyCollection<string> Machines => _byMachine.Keys;

  /// <summary>Drops every job. The loader clears before repopulating on each world load.</summary>
  public void Clear() => _byMachine.Clear();
}
