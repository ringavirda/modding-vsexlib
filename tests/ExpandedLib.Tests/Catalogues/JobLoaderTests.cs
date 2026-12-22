using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The shared job envelope: the machine declarations, the job files, the registry's merge and the hand-step
/// schema that files each job as a craft sequence.</summary>
public sealed class JobLoaderTests
{
  private const string Vice = """
    { "schema": 1, "machine": "workbench-vice", "blocks": ["iiex:workbench-*"], "work": "craftsteps", "seats": ["vice", "top"] }
    """;

  private const string Shaft = """
    {
      "schema": 1,
      "id": "iiex:vice-castshaft",
      "aliases": ["iiex:cast main shaft (at the vice)"],
      "machine": "workbench-vice",
      "inputs": [{ "type": "item", "code": "iiex:castshaft" }],
      "outputs": [{ "type": "block", "code": "iiex:mpenergy-shaft-main-ns" }],
      "byproducts": [{ "type": "item", "code": "iiex:metalbit-castiron", "quantity": 1 }],
      "show": { "seat": "vice", "pose": { "origin": [2.62, 18.625, 17.625], "rotation": [0, 180, 90], "output": [90, 0, 0] } },
      "work": {
        "steps": [
          { "tool": "iiex:file-*", "hits": 4, "help": "iiex:craftstep-castshaft-1" },
          { "tool": "iiex:handdrill-*", "seconds": 4, "cuts": true }
        ]
      }
    }
    """;

  private static (JobRegistry Jobs, CraftSequenceRegistry Sequences, List<string> Errors) Load(
    string[] machines,
    string[] jobs
  )
  {
    var sequences = new CraftSequenceRegistry();
    var registry = new JobRegistry();
    registry.DefineSchema(new CraftStepsWork(sequences));
    List<string> errors = JobLoader.Load(
      machines.Select((j, i) => ($"m{i}", j)),
      jobs.Select((j, i) => ($"j{i}", j)),
      out _,
      registry
    );
    return (registry, sequences, errors);
  }

  // Fails when a valid job is refused, or its envelope fields are lost on the way into the registry.
  [Fact]
  public void A_job_loads_with_its_envelope()
  {
    var (jobs, _, errors) = Load([Vice], [Shaft]);

    Assert.Empty(errors);
    Job job = Assert.Single(jobs.Jobs);
    Assert.Equal("workbench-vice", job.Machine);
    Assert.Equal("iiex:castshaft", job.Piece.Code);
    Assert.Equal("block", job.Product.Type);
    Assert.Equal("vice", job.Show.Seat);
    Assert.Equal([90f, 0f, 0f], job.Show.Pose!.Output!);
    Assert.Equal(1, Assert.Single(job.Byproducts).Quantity);
  }

  // Fails when an alias no longer finds its job: a piece saved part-worked on the old route name would be stranded.
  [Fact]
  public void A_job_answers_to_its_id_and_its_aliases()
  {
    var (jobs, _, _) = Load([Vice], [Shaft]);

    Assert.Same(jobs.Find("iiex:vice-castshaft"), jobs.Find("iiex:Cast Main Shaft (at the Vice)"));
    Assert.True(jobs.Find("iiex:vice-castshaft")!.Answers("iiex:cast main shaft (at the vice)"));
    Assert.Null(jobs.Find("iiex:cast main shaft"));
  }

  // Fails when the hand-step schema stops filing the job's sequence, under its id and its alias, with the job's byproducts.
  [Fact]
  public void Hand_step_jobs_become_craft_sequences_under_every_key()
  {
    var (_, sequences, _) = Load([Vice], [Shaft]);

    CraftSequence byId = sequences.Sequence("workbench-vice", "iiex:vice-castshaft")!;
    CraftSequence byAlias = sequences.Sequence("workbench-vice", "iiex:cast main shaft (at the vice)")!;
    Assert.Equal(2, byId.Steps.Length);
    Assert.Equal(4, byId.Steps[0].Hits);
    Assert.Equal(4f, byId.Steps[1].Seconds);
    Assert.Equal("iiex:metalbit-castiron", byId.ChipsCode);
    Assert.Equal(byId.Steps, byAlias.Steps);
  }

  // Fails when a list file loses its jobs or a job in it stops taking the file's machine.
  [Fact]
  public void A_file_can_hold_several_jobs_of_one_machine()
  {
    const string list = """
      { "schema": 1, "machine": "workbench-vice", "jobs": [
        { "id": "a:one", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:y" }], "work": { "steps": [{ "seconds": 1 }] } },
        { "id": "a:two", "inputs": [{ "code": "a:y" }], "outputs": [{ "code": "a:z" }], "work": { "steps": [{ "seconds": 2 }] } }
      ] }
      """;

    var (jobs, _, errors) = Load([Vice], [list]);

    Assert.Empty(errors);
    Assert.Equal(["a:one", "a:two"], jobs.JobsOf("workbench-vice").Select(j => j.Id));
  }

  // Fails when one of these malformed jobs loads instead of being refused with a message.
  [Theory]
  [InlineData("""{ "id": "a:x", "machine": "workbench-vice", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:*" }], "work": { "steps": [{ "seconds": 1 }] } }""", "wildcard")]
  [InlineData("""{ "id": "a:x", "machine": "nothing", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:y" }] }""", "no config/jobmachines")]
  [InlineData("""{ "id": "a:x", "machine": "workbench-vice", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:y" }], "work": { "steps": [] } }""", "no steps")]
  [InlineData("""{ "id": "a:x", "machine": "workbench-vice", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:y" }], "show": { "seat": "jaw" }, "work": { "steps": [{ "seconds": 1 }] } }""", "not one")]
  [InlineData("""{ "id": "a:x", "machine": "workbench-vice", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:y" }], "colour": 1 }""", "unknown key")]
  [InlineData("""{ "id": "x", "machine": "workbench-vice", "inputs": [{ "code": "a:x" }], "outputs": [{ "code": "a:y" }] }""", "domain-qualified")]
  public void A_malformed_job_is_refused(string json, string says)
  {
    var (jobs, _, errors) = Load([Vice], [json]);

    Assert.Empty(jobs.Jobs);
    Assert.Contains(errors, e => e.Contains(says));
  }

  // Fails when a second mod's job under a taken id or alias replaces the first instead of being refused.
  [Fact]
  public void The_first_declaration_of_a_key_stands()
  {
    string again = Shaft.Replace("iiex:vice-castshaft", "other:shaft");

    var (jobs, _, errors) = Load([Vice], [Shaft, again]);

    Assert.Equal("iiex:vice-castshaft", Assert.Single(jobs.Jobs).Id);
    Assert.Contains(errors, e => e.Contains("already names job iiex:vice-castshaft"));
  }

  // Fails when the job's process line stops reading as the craft-sequence line of the grid recipe it replaces.
  [Fact]
  public void A_jobs_process_line_matches_the_sequenced_recipe_it_replaces()
  {
    var (jobs, sequences, _) = Load([Vice], [Shaft]);
    Job job = jobs.Jobs[0];

    ProcessEdge fromJob = JobTextSource.Edge(job, job.Piece.Code, 2);
    ProcessEdge fromSequence = CraftSequenceTextSource.Edge(
      "workbench-vice",
      sequences.Sequence("workbench-vice", "iiex:vice-castshaft")!,
      [("iiex:castshaft", 1)],
      ("iiex:mpenergy-shaft-main-ns", 1)
    );

    Assert.Equal(
      (fromSequence.Input, fromSequence.InputCount, fromSequence.Output, fromSequence.OutputCount),
      (fromJob.Input, fromJob.InputCount, fromJob.Output, fromJob.OutputCount)
    );
    Assert.Equal(
      (fromSequence.Process, fromSequence.Station, fromSequence.Hand, fromSequence.Action),
      (fromJob.Process, fromJob.Station, fromJob.Hand, fromJob.Action)
    );
    Assert.Equal(fromSequence.ActionArgs, fromJob.ActionArgs);
    Assert.Equal(
      fromSequence.Details.Select(d => (d.Key, string.Join("|", d.Args))),
      fromJob.Details.Select(d => (d.Key, string.Join("|", d.Args)))
    );
  }

  // Fails when a wildcard piece with named variants stops standing for one code per variant, as the game expands it.
  [Fact]
  public void A_wildcard_piece_stands_for_each_of_its_variants()
  {
    var piece = new JobStack("item", "game:metalplate-*", 1, "metal", ["iron", "steel"]);

    Assert.Equal(["game:metalplate-iron", "game:metalplate-steel"], JobTextSource.Pieces(piece));
    Assert.Empty(JobTextSource.Pieces(piece with { AllowedVariants = null }));
  }
}
