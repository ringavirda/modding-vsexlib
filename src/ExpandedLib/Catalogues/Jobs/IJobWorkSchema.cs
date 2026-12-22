using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Checks the <see cref="Job.Work"/> block of the jobs of the machines that name it, and tells the shared readers how
/// many steps a job has. One schema per kind of work: hand steps, a cut profile, strokes.
/// </summary>
public interface IJobWorkSchema {
  /// <summary>The id a <see cref="JobMachine.Work"/> names.</summary>
  string Id { get; }

  /// <summary>Checks a job's work block.</summary>
  /// <param name="job">The job, its envelope already checked.</param>
  /// <param name="error">Why the block is refused; null when it is accepted.</param>
  /// <returns>True when the block is valid for this schema.</returns>
  bool Check(Job job, out string? error);

  /// <summary>How many steps the job's work takes, for the process lines; 0 when the work has no steps.</summary>
  int Steps(Job job);

  /// <summary>Hands the accepted jobs of one machine to whatever runs them, after every job has loaded.</summary>
  /// <param name="machine">The machine.</param>
  /// <param name="jobs">Its accepted jobs, in load order.</param>
  void Accept(JobMachine machine, IReadOnlyList<Job> jobs);
}

/// <summary>
/// Hand-tool steps worked on a seated piece: the <c>steps</c>, <c>chips</c> and <c>teeth</c> of a craft sequence. Each
/// accepted job becomes the <see cref="CraftSequence"/> its machine runs, filed under its id and every alias, with the
/// job's byproducts.
/// </summary>
/// <param name="sequences">The registry the sequences are filed in; <see cref="CraftSequenceRegistry.Shared"/> when
/// null.</param>
public sealed class CraftStepsWork(CraftSequenceRegistry? sequences = null)
  : IJobWorkSchema {
  /// <summary>The schema's <see cref="Id"/>.</summary>
  public const string SchemaId = "craftsteps";

  private static readonly HashSet<string> WorkKeys = ["steps", "chips", "teeth"];

  /// <inheritdoc />
  public string Id => SchemaId;

  /// <inheritdoc />
  public bool Check(Job job, out string? error) {
    error = null;
    if (job.Work is not { Exists: true } work) {
      error = $"{job.Id}: names no 'work' (its steps)";
      return false;
    }
    IReadOnlyList<string> unknown = JsonKeyAudit.UnknownKeys(work, WorkKeys);
    if (unknown.Count > 0) {
      error = $"{job.Id}: unknown work key(s) {string.Join(", ", unknown)}";
      return false;
    }
    return Sequence(job, job.Id, out _, out error);
  }

  /// <inheritdoc />
  public int Steps(Job job) => job.Work?["steps"].AsArray()?.Length ?? 0;

  /// <inheritdoc />
  public void Accept(JobMachine machine, IReadOnlyList<Job> jobs) {
    var filed = new List<CraftSequence>();
    foreach (Job job in jobs)
    foreach (string key in (string[])[job.Id, .. job.Aliases])
      if (Sequence(job, key, out CraftSequence? sequence, out _))
        filed.Add(sequence!);
    (sequences ?? CraftSequenceRegistry.Shared).Contribute(
      new CraftSequenceSet(CraftSequenceSet.CurrentSchema, machine.Key, [.. filed])
    );
  }

  /// <summary>The craft sequence a job's work stands for, filed under <paramref name="key"/>.</summary>
  /// <param name="job">The job.</param>
  /// <param name="key">The key the sequence is filed under: the job's id or an alias.</param>
  /// <param name="sequence">The sequence; null on failure.</param>
  /// <param name="error">Why the work is refused; null on success.</param>
  public static bool Sequence(
    Job job,
    string key,
    out CraftSequence? sequence,
    out string? error
  ) {
    var node = (JObject?)job.Work?.Token?.DeepClone() ?? [];
    node["byproducts"] = new JArray(
      job.Byproducts.Select(b => new JObject {
        ["type"] = b.Type,
        ["code"] = b.Code,
        ["quantity"] = b.Quantity,
      })
    );
    return CraftSequenceSet.TryParseSequence(
      job.Machine,
      key,
      new JsonObject(node),
      out sequence,
      out error
    );
  }
}
