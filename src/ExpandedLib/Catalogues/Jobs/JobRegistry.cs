using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Definitions;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>Why a job was refused.</summary>
/// <param name="Job">The job.</param>
/// <param name="Field">The field at fault, as a path from the file's root.</param>
/// <param name="Text">What is wrong with it.</param>
public sealed record JobProblem(Job Job, string Field, string Text);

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
  private readonly ConditionalWeakTable<
    IWorldAccessor,
    Dictionary<Job, ResolvedJob>
  > _resolved = new();

  /// <summary>A registry with the library's own work schemas.</summary>
  public JobRegistry() => DefineSchema(new CraftStepsWork());

  /// <summary>Empties <see cref="Shared"/> and drops every contributor; run when a world starts loading.</summary>
  internal static void ResetForWorld() {
    Shared.Clear();
    Contributors.Clear();
  }

  /// <summary>Adds a work schema; a second one under an id already held replaces it, so a test can file into its own
  /// sequence registry.</summary>
  public void DefineSchema(IJobWorkSchema schema) =>
    _schemas[schema.Id] = schema;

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
    [
      .. _jobs.Where(j =>
        string.Equals(j.Machine, machine, StringComparison.OrdinalIgnoreCase)
      ),
    ];

  /// <summary>The job whose id or alias is <paramref name="key"/>; null for none.</summary>
  public Job? Find(string? key) =>
    key != null && _byKey.TryGetValue(key, out Job? job) ? job : null;

  /// <summary>The jobs that a block works, across every machine it is.</summary>
  public IReadOnlyList<Job> WorkedBy(CollectibleObject? block) =>
    [
      .. _machines
        .Values.Where(m => m.IsWorkedBy(block))
        .SelectMany(m => JobsOf(m.Key)),
    ];

  /// <summary>Declares a machine. Returns the conflict message when its key is already held, else null.</summary>
  public string? DefineMachine(JobMachine machine) {
    if (_machines.ContainsKey(machine.Key))
      return $"machine '{machine.Key}' is already declared; the first declaration stands";
    _machines[machine.Key] = machine;
    return null;
  }

  /// <summary>
  /// Adds jobs, then hands each machine's accepted jobs to its work schema. A job is refused when its machine is not
  /// declared, its seat is not one the machine offers, it holds a field the machine's schema does not read, its work
  /// fails that schema, or its id or an alias is already held.
  /// </summary>
  /// <remarks>A job the shipped release withholds (<see cref="ExDefinitions.BuildRecipeAssets"/>) is left out without
  /// a problem, and a wildcard input loses its withheld <c>allowedVariants</c>.</remarks>
  /// <returns>One problem per refused job.</returns>
  public IReadOnlyList<JobProblem> Contribute(IEnumerable<Job> jobs) {
    var problems = new List<JobProblem>();
    var accepted = new List<Job>();
    foreach (Job offered in jobs) {
      if (Shipped(offered) is not { } job)
        continue;
      if (Problem(job) is { } problem) {
        problems.Add(problem);
        continue;
      }
      _jobs.Add(job);
      _byKey[job.Id] = job;
      foreach (string alias in job.Aliases)
        _byKey[alias] = job;
      accepted.Add(job);
    }
    foreach (
      IGrouping<string, Job> group in accepted.GroupBy(
        j => j.Machine,
        StringComparer.OrdinalIgnoreCase
      )
    )
      if (
        Machine(group.Key) is { } machine
        && Schema(machine.Work) is { } schema
      )
        schema.Accept(machine, [.. group]);
    lock (_resolveLock)
      _resolved.Clear();
    return problems;
  }

  // The job as the shipped release has it: null when a stack, its tool or a step's tool names only
  // withheld codes; the same instance when nothing is narrowed.
  internal static Job? Shipped(Job job) {
    if (
      new[] { job.Needs.Tool }
        .Concat(CraftStepsWork.Tools(job))
        .Any(t => t != null && ExDefinitions.Withholds(t, null))
    )
      return null;
    JobStack[] inputs = [.. job.Inputs];
    bool narrowed = false;
    for (int i = 0; i < inputs.Length; i++) {
      if (inputs[i].IsMetal)
        continue;
      List<string>? allowed = inputs[i].AllowedVariants?.ToList();
      if (ExDefinitions.Withholds(inputs[i].Code, allowed))
        return null;
      if (allowed?.Count < inputs[i].AllowedVariants?.Length) {
        inputs[i] = inputs[i] with { AllowedVariants = [.. allowed] };
        narrowed = true;
      }
    }
    if (
      job
        .Outputs.Concat(job.Byproducts)
        .Any(s => !s.IsMetal && ExDefinitions.Withholds(s.Code, null))
    )
      return null;
    return narrowed ? job with { Inputs = inputs } : job;
  }

  private JobProblem? Problem(Job job) {
    if (Machine(job.Machine) is not { } machine) {
      string known = NameHints.DidYouMean(
        job.Machine,
        _machines.Values.Select(m => m.Key)
      );
      return new(
        job,
        "machine",
        job.Machine.Contains(':')
          ? $"no config/jobmachines file declares '{job.Machine}'{known}"
          : $"'{job.Machine}' names no domain{known}"
      );
    }
    JobShow show = job.Show;
    if (show.Seat != null && !machine.Seats.ContainsKey(show.Seat))
      return new(
        job,
        "show.seat",
        $"'{show.Seat}' is not one {machine.Key} offers ({string.Join(", ", machine.Seats.Keys)})"
      );
    if (Schema(machine.Work) is not { } schema)
      return new(
        job,
        "machine",
        $"{machine.Key} names work schema '{machine.Work}', which is not defined ({string.Join(", ", _schemas.Keys)})"
      );
    if (Held(job).FirstOrDefault(f => !schema.Reads.Contains(f)) is { } unread)
      return new(
        job,
        unread,
        $"{machine.Key} does not read it; it reads {string.Join(", ", schema.Reads)}"
      );
    if (!schema.Check(job, machine, out string? field, out string? error))
      return new(job, field ?? "work", error ?? "refused");
    if (
      ((string[])[job.Id, .. job.Aliases]).FirstOrDefault(_byKey.ContainsKey) is { } taken
    )
      return new(
        job,
        taken == job.Id ? "id" : "aliases",
        $"'{taken}' already names job {_byKey[taken].Id}; the first declaration stands"
      );
    return null;
  }

  // The optional envelope fields the job sets, by the names IJobWorkSchema.Reads uses.
  private static IEnumerable<string> Held(Job job) {
    (string Field, bool Set)[] fields =
    [
      ("show.seat", job.Show.Seat != null),
      ("show.pose", job.Show.Pose != null),
      ("show.turned", job.Show.Turned),
      (
        "show.boxes",
        job.Show.BlankBoxes != null || job.Show.OutputBoxes != null
      ),
      ("show.help", job.Show.Help != null),
      ("show.carrier", job.Show.Carrier != null),
      ("show.clip", job.Show.Clip != null),
      ("show.stroke", job.Show.Stroke != 0f),
      ("show.tooling", job.Show.Tooling != null),
      ("show.filling", job.Show.Filling != null),
      ("needs.tool", job.Needs.Tool != null),
      ("needs.tier", job.Needs.Tier != 0),
      ("needs.torque", job.Needs.Torque != 0f),
      ("needs.temperature", job.Needs.Temperature != 0f),
    ];
    return fields.Where(f => f.Set).Select(f => f.Field);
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
  public IReadOnlyList<ResolvedJob> Taking(
    string machine,
    ItemStack? piece,
    IWorldAccessor world
  ) =>
    piece?.Collectible == null
      ? []
      :
      [
        .. JobsOf(machine)
          .Select(j => Resolved(j, world))
          .Where(r => r.Takes(piece)),
      ];

  /// <summary>Empties the registry; the work schemas stay.</summary>
  public void Clear() {
    _machines.Clear();
    _jobs.Clear();
    _byKey.Clear();
    lock (_resolveLock)
      _resolved.Clear();
  }
}
