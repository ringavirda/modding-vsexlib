using System;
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

  /// <summary>The optional envelope fields the machine reads, such as <c>show.seat</c> or <c>needs.tier</c>; a job that
  /// sets another is refused.</summary>
  IReadOnlyList<string> Reads { get; }

  /// <summary>Checks a job's work block.</summary>
  /// <param name="job">The job, its envelope already checked.</param>
  /// <param name="machine">The job's machine, whose <see cref="JobMachine.Data"/> the schema may read.</param>
  /// <param name="field">The field at fault, as a path from the file's root; null when it is accepted.</param>
  /// <param name="error">Why the block is refused; null when it is accepted.</param>
  /// <returns>True when the block is valid for this schema.</returns>
  bool Check(Job job, JobMachine machine, out string? field, out string? error);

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

  /// <summary>The key of a machine's <see cref="JobMachine.Data"/> with the most pieces one job may take, all of one
  /// input; 1 when absent.</summary>
  public const string PiecesKey = "pieces";

  private static readonly HashSet<string> WorkKeys =
  [
    "steps",
    "chips",
    "teeth",
  ];
  private static readonly HashSet<string> StepKeys =
  [
    "tool",
    "offhand",
    "hits",
    "seconds",
    "at",
    "help",
    "animation",
    "sound",
    "uses",
    "draws",
    "cuts",
    "shape",
  ];

  /// <inheritdoc />
  public string Id => SchemaId;

  /// <inheritdoc />
  public IReadOnlyList<string> Reads { get; } =
  ["show.seat", "show.pose", "show.turned", "show.boxes", "show.help"];

  /// <inheritdoc />
  public bool Check(
    Job job,
    JobMachine machine,
    out string? field,
    out string? error
  ) {
    (field, error) = Fault(job, machine);
    return error == null;
  }

  private static (string? Field, string? Error) Fault(
    Job job,
    JobMachine machine
  ) {
    int most = machine.Data?[PiecesKey].AsInt(1) ?? 1;
    if (job.Inputs is not [{ IsMetal: false } piece] || piece.Quantity > most)
      return (
        "inputs",
        $"hand steps work one item or block, a quantity of {(most > 1 ? "1 to " : "")}{most}"
      );
    if (machine.Seats.Count == 0 && job.Show.Drawn is { } drawn)
      return (
        $"show.{drawn}",
        $"{machine.Key} has no seats, so it does not read it"
      );
    if (job.Outputs is not [{ IsMetal: false }])
      return ("outputs", "hand steps make one item or block");
    if (Array.FindIndex(job.Byproducts, b => b.IsMetal) is >= 0 and var shed)
      return ($"byproducts[{shed}].type", "hand steps shed no molten metal");
    if (job.Work?.Token is not JObject work)
      return ("work", "is missing; it holds the steps");
    if (
      work.Properties().FirstOrDefault(p => !WorkKeys.Contains(p.Name)) is { } unknown
    )
      return (
        $"work.{unknown.Name}",
        $"is not a key of 'work' ({string.Join(", ", WorkKeys)})"
      );
    if (work["steps"] is not JArray { Count: > 0 } steps)
      return ("work.steps", "is not a list of at least one step");
    for (int i = 0; i < steps.Count; i++) {
      if (steps[i] is not JObject step)
        return ($"work.steps[{i}]", "is not an object");
      if (
        step.Properties().FirstOrDefault(p => !StepKeys.Contains(p.Name)) is { } odd
      )
        return (
          $"work.steps[{i}].{odd.Name}",
          $"is not a key of a step ({string.Join(", ", StepKeys)})"
        );
      var alone = (JObject)work.DeepClone();
      alone["steps"] = new JArray(step);
      if (
        !Sequence(
          job with {
            Work = new JsonObject(alone),
          },
          job.Id,
          out _,
          out string? error
        )
      )
        return ($"work.steps[{i}]", Bare(job, error));
    }
    return Sequence(job, job.Id, out _, out string? whole)
      ? (null, null)
      : ("work", Bare(job, whole));
  }

  private static string? Bare(Job job, string? error) =>
    error?.StartsWith(job.Machine + ": ") == true
      ? error[(job.Machine.Length + 2)..]
      : error;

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
      new CraftSequenceSet(
        CraftSequenceSet.CurrentSchema,
        machine.Key,
        [.. filed]
      )
    );
  }

  // The tool and offhand codes of the steps of a job's work block; empty for another kind of work.
  internal static IEnumerable<string?> Tools(Job job) =>
    (job.Work?.Token?["steps"] as JArray ?? [])
      .OfType<JObject>()
      .SelectMany(s => new[] { (string?)s["tool"], (string?)s["offhand"] });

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
