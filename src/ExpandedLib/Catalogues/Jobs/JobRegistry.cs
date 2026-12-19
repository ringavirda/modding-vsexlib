using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Every machine's jobs and the machines that declare them, merged across mods: the first declaration of an id or a
/// machine stands. Filled by <see cref="JobLoader"/>; read by machines, the handbook and the progress text.
/// </summary>
public sealed class JobRegistry {
  /// <summary>The registry the game's world uses.</summary>
  public static JobRegistry Shared { get; } = new();

  /// <summary>Code that adds jobs after the files load, run by <see cref="JobLoader.Load(ICoreAPI)"/> once the
  /// registry is refilled.</summary>
  public static CatalogueContributors Contributors { get; } = new();

  private readonly Dictionary<string, JobMachine> _machines = new(
    StringComparer.OrdinalIgnoreCase
  );
  private readonly Dictionary<string, IJobWorkSchema> _schemas = new(
    StringComparer.OrdinalIgnoreCase
  );
  private readonly List<Job> _jobs = [];
  private readonly Dictionary<string, Job> _byKey = new(
    StringComparer.OrdinalIgnoreCase
  );
  private readonly object _resolveLock = new();
  private readonly ConditionalWeakTable<IWorldAccessor, Dictionary<Job, ResolvedJob>> _resolved = new();

  /// <summary>A registry with the library's own work schemas.</summary>
  public JobRegistry() => DefineSchema(new CraftStepsWork());

  /// <summary>Empties <see cref="Shared"/> and drops every contributor; run when a world starts loading.</summary>
  internal static void ResetForWorld() {
    Shared.Clear();
    Contributors.Clear();
  }

  /// <summary>Adds a work schema; a second one under an id already held replaces it, so a test can file into its own
  /// sequence registry.</summary>
  public void DefineSchema(IJobWorkSchema schema) => _schemas[schema.Id] = schema;

  /// <summary>The schema under <paramref name="id"/>; null for none.</summary>
  public IJobWorkSchema? Schema(string? id) =>
    id != null && _schemas.TryGetValue(id, out IJobWorkSchema? schema)
      ? schema
      : null;

  /// <summary>Every declared machine, in load order.</summary>
  public IReadOnlyCollection<JobMachine> Machines => _machines.Values;

  /// <summary>The machine under <paramref name="key"/>; null for none.</summary>
  public JobMachine? Machine(string? key) =>
    key != null && _machines.TryGetValue(key, out JobMachine? machine)
      ? machine
      : null;

  /// <summary>Every accepted job, in load order.</summary>
  public IReadOnlyList<Job> Jobs => _jobs;

  /// <summary>The jobs of one machine, in load order; empty for an unknown machine.</summary>
  public IReadOnlyList<Job> JobsOf(string? machine) =>
    [.. _jobs.Where(j => string.Equals(j.Machine, machine, StringComparison.OrdinalIgnoreCase))];

  /// <summary>The job whose id or alias is <paramref name="key"/>; null for none.</summary>
  public Job? Find(string? key) =>
    key != null && _byKey.TryGetValue(key, out Job? job) ? job : null;

  /// <summary>The jobs that a block works, across every machine it is.</summary>
  public IReadOnlyList<Job> WorkedBy(CollectibleObject? block) =>
    [.. _machines.Values.Where(m => m.IsWorkedBy(block)).SelectMany(m => JobsOf(m.Key))];

  /// <summary>Declares a machine. Returns the conflict message when its key is already held, else null.</summary>
  public string? DefineMachine(JobMachine machine) {
    if (_machines.ContainsKey(machine.Key))
      return $"machine '{machine.Key}' is already declared; the first declaration stands";
    _machines[machine.Key] = machine;
    return null;
  }

  /// <summary>
  /// Adds jobs, then hands each machine's accepted jobs to its work schema. A job is refused when its machine is not
  /// declared, its seat is not one the machine offers, its work fails the machine's schema, or its id or an alias is
  /// already held.
  /// </summary>
  /// <returns>One message per refused job.</returns>
  public IReadOnlyList<string> Contribute(IEnumerable<Job> jobs) {
    var problems = new List<string>();
    var accepted = new List<Job>();
    foreach (Job job in jobs) {
      if (Machine(job.Machine) is not { } machine) {
        problems.Add($"{job.Id}: names machine '{job.Machine}', which no config/jobmachines file declares");
        continue;
      }
      if (
        job.Show.Seat != null
        && machine.Seats.Length > 0
        && !machine.Seats.Contains(job.Show.Seat, StringComparer.OrdinalIgnoreCase)
      ) {
        problems.Add($"{job.Id}: seat '{job.Show.Seat}' is not one {machine.Key} offers ({string.Join(", ", machine.Seats)})");
        continue;
      }
      if (Schema(machine.Work) is not { } schema) {
        problems.Add($"{job.Id}: {machine.Key} names work schema '{machine.Work}', which is not defined");
        continue;
      }
      if (!schema.Check(job, out string? error)) {
        problems.Add(error ?? $"{job.Id}: its work is refused");
        continue;
      }
      string? taken = ((string[])[job.Id, .. job.Aliases]).FirstOrDefault(_byKey.ContainsKey);
      if (taken != null) {
        problems.Add($"{job.Id}: '{taken}' already names job {_byKey[taken].Id}; the first declaration stands");
        continue;
      }
      _jobs.Add(job);
      _byKey[job.Id] = job;
      foreach (string alias in job.Aliases)
        _byKey[alias] = job;
      accepted.Add(job);
    }
    foreach (IGrouping<string, Job> group in accepted.GroupBy(j => j.Machine, StringComparer.OrdinalIgnoreCase))
      if (Machine(group.Key) is { } machine && Schema(machine.Work) is { } schema)
        schema.Accept(machine, [.. group]);
    lock (_resolveLock)
      _resolved.Clear();
    return problems;
  }

  /// <summary>A job's stacks resolved against <paramref name="world"/>, cached per world.</summary>
  public ResolvedJob Resolved(Job job, IWorldAccessor world) {
    lock (_resolveLock) {
      Dictionary<Job, ResolvedJob> held = _resolved.GetValue(world, _ => []);
      if (!held.TryGetValue(job, out ResolvedJob? resolved))
        held[job] = resolved = ResolvedJob.Resolve(job, world);
      return resolved;
    }
  }

  /// <summary>The jobs of <paramref name="machine"/> whose worked piece <paramref name="piece"/> can be.</summary>
  public IReadOnlyList<ResolvedJob> Taking(string machine, ItemStack? piece, IWorldAccessor world) =>
    piece?.Collectible == null
      ? []
      : [.. JobsOf(machine).Select(j => Resolved(j, world)).Where(r => r.Takes(piece))];

  /// <summary>Empties the registry; the work schemas stay.</summary>
  public void Clear() {
    _machines.Clear();
    _jobs.Clear();
    _byKey.Clear();
    lock (_resolveLock)
      _resolved.Clear();
  }
}
