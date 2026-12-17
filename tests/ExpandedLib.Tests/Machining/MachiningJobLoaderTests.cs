using ExpandedLib.Industry.Machining;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>The machining job catalogue: JSON declarations, defaults, the key audit, the C# route.</summary>
public class MachiningJobLoaderTests {
  private const string DrillFile = """
    {
      "schema": 1,
      "jobs": [
        { "step": "drill", "input": "test:plate", "output": "test:plate-drilled",
          "material": "wroughtiron", "wear": 2, "minTier": 1, "fixture": "test:template",
          "machines": ["test:radial"],
          "byproducts": [ { "code": "test:chips", "count": 3 } ],
          "hand": { "machine": "workbench", "recipe": "plate-drilled" },
          "clip": "feed-drill" }
      ]
    }
    """;

  [Fact]
  public void A_job_declared_in_json_keeps_every_field() {
    MachiningJobRegistry registry = MachiningTestData.JobRegistry(DrillFile);

    MachiningJob job = Assert.IsType<MachiningJob>(
      registry.Job("drill", "test:plate", "test:template")
    );
    Assert.Equal("test:plate-drilled", job.Output);
    Assert.Equal(2, job.Wear);
    Assert.Equal(1, job.MinTier);
    Assert.Equal("test:template", job.Fixture);
    Assert.Equal(["test:radial"], job.Machines);
    Assert.Equal(
      new MachiningByproduct("test:chips", 3),
      Assert.Single(job.Byproducts)
    );
    Assert.Equal(new MachiningHand("workbench", "plate-drilled"), job.Hand);
  }

  // Fails when the job's "clip" is not read.
  [Fact]
  public void A_job_reads_its_clip() {
    MachiningJob job = Assert.IsType<MachiningJob>(
      MachiningTestData
        .JobRegistry(DrillFile)
        .Job("drill", "test:plate", "test:template")
    );

    Assert.Equal("feed-drill", job.Clip);
  }

  // Fails when "length", "across" or "cuts" is not read from the job.
  [Fact]
  public void A_job_reads_its_length_across_and_cuts() {
    MachiningJob job = Assert.IsType<MachiningJob>(
      MachiningTestData
        .JobRegistry(
          """
          { "schema": 1, "jobs": [ { "step": "turn", "input": "test:a", "output": "test:b",
            "length": 16.26, "across": 4.24, "cuts": [[8.67, 6.75, 2.0], [-3.0, -5.59, 1.5]] } ] }
          """
        )
        .Job("turn", "test:a")
    );

    Assert.Equal(16.26f, job.Length);
    Assert.Equal(4.24f, job.Across);
    Assert.Equal(
      [
        new MachiningCut(8.67f, 6.75f, 2.0f),
        new MachiningCut(-3.0f, -5.59f, 1.5f),
      ],
      job.Cuts
    );
  }

  // Fails when "strokes" is not read from the job.
  [Fact]
  public void A_job_reads_its_strokes() {
    MachiningJob job = Assert.IsType<MachiningJob>(
      MachiningTestData
        .JobRegistry(
          """{ "schema": 1, "jobs": [ { "step": "turn", "input": "test:a", "output": "test:b", "strokes": 12 } ] }"""
        )
        .Job("turn", "test:a")
    );

    Assert.Equal(12, job.Strokes);
  }

  // Fails when "strokes" accepts a fraction (2.5 alone) or a count below 1 (0 and -1 alone).
  [Theory]
  [InlineData("0")]
  [InlineData("-1")]
  [InlineData("2.5")]
  [InlineData("\"x\"")]
  public void Strokes_must_be_a_whole_number_above_0(string value) {
    var errors = MachiningJobLoader.Load(
      [
        (
          "test:config/machiningjobs/badstrokes.json",
          $$"""{ "schema": 1, "jobs": [ { "step": "turn", "input": "a", "output": "b", "strokes": {{value}} } ] }"""
        ),
      ],
      new MachiningJobRegistry()
    );

    Assert.Contains("strokes", Assert.Single(errors));
  }

  // Fails when "turnAt" is not read from the job (mutant: the key missing from the job's keys).
  [Fact]
  public void A_job_reads_its_turn() {
    MachiningJob job = Assert.IsType<MachiningJob>(
      MachiningTestData
        .JobRegistry(
          """{ "schema": 1, "jobs": [ { "step": "turn", "input": "test:a", "output": "test:b", "turnAt": 0.5 } ] }"""
        )
        .Job("turn", "test:a")
    );

    Assert.Equal(0.5f, job.TurnAt);
  }

  // Fails when "turnAt" accepts 0 (mutant: Positive tests below 0 alone) or 1 (mutant: the turn-over bound reads above 1).
  [Theory]
  [InlineData("0")]
  [InlineData("1")]
  public void A_turn_must_lie_between_0_and_1(string value) {
    var errors = MachiningJobLoader.Load(
      [
        (
          "test:config/machiningjobs/badturn.json",
          $$"""{ "schema": 1, "jobs": [ { "step": "turn", "input": "a", "output": "b", "turnAt": {{value}} } ] }"""
        ),
      ],
      new MachiningJobRegistry()
    );

    Assert.Contains("turnAt", Assert.Single(errors));
  }

  [Fact]
  public void A_cut_with_no_radius_rejects_the_file() {
    var errors = MachiningJobLoader.Load(
      [
        (
          "test:config/machiningjobs/badcut.json",
          """{ "schema": 1, "jobs": [ { "step": "turn", "input": "a", "output": "b", "cuts": [[1, 0]] } ] }"""
        ),
      ],
      new MachiningJobRegistry()
    );

    Assert.Contains("cut", Assert.Single(errors));
  }

  [Fact]
  public void A_job_with_no_optional_keys_takes_the_defaults() {
    MachiningJobRegistry registry = MachiningTestData.JobRegistry(
      """
      { "schema": 1, "jobs": [ { "step": "turn", "input": "test:a", "output": "test:b" } ] }
      """
    );

    MachiningJob job = Assert.IsType<MachiningJob>(
      registry.Job("turn", "test:a")
    );
    Assert.Equal(1, job.Count);
    Assert.Equal(MachiningJob.DefaultWear, job.Wear);
    Assert.Null(job.Removed);
    Assert.Null(job.Hand);
    Assert.Null(job.Clip);
    Assert.Null(job.Length);
    Assert.Null(job.Across);
    Assert.Null(job.Strokes);
    Assert.Null(job.TurnAt);
    Assert.Empty(job.Cuts);
    Assert.Empty(job.Machines);
  }

  [Fact]
  public void A_job_with_a_misspelt_key_is_reported_and_nothing_loads() {
    var registry = new MachiningJobRegistry();
    var errors = MachiningJobLoader.Load(
      [
        (
          "test:config/machiningjobs/typo.json",
          """{ "schema": 1, "jobs": [ { "step": "turn", "input": "a", "output": "b", "wears": 2 } ] }"""
        ),
      ],
      registry
    );

    Assert.Contains("wears", Assert.Single(errors));
    Assert.Empty(registry.All);
  }

  [Fact]
  public void A_job_with_no_step_is_rejected() {
    var errors = MachiningJobLoader.Load(
      [
        (
          "test:config/machiningjobs/nostep.json",
          """{ "schema": 1, "jobs": [ { "input": "a", "output": "b" } ] }"""
        ),
      ],
      new MachiningJobRegistry()
    );

    Assert.Contains("step", Assert.Single(errors));
  }

  [Fact]
  public void A_job_contributed_from_csharp_lands_beside_the_json_ones() {
    MachiningJobRegistry registry = MachiningTestData.JobRegistry(DrillFile);

    Assert.Empty(
      registry.Contribute(
        MachiningTestData.Set(
          MachiningTestData.Job("turn", "test:other", "test:other-turned")
        )
      )
    );

    Assert.Equal(["drill", "turn"], registry.Steps);
  }
}
