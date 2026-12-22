using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Machining;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A machining, process or shared job naming a code the shipped release withholds is left out by its
/// loader without an error.</summary>
[Collection("ExDefinitions")]
public class ReleaseJobTests : IDisposable {
  private const string Domain = "reljob";
  private readonly ReleaseScope _scope = new();

  public void Dispose() => _scope.Dispose();

  private static void WithholdHeld() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "held").Release("later")
    );
    ExDefinitions.RegisterItem(ExItemDef.Create(Domain, "kept"));
    _ = ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin()).ToList();
  }

  private static string Machining(string input, string output) =>
    $$"""
      { "schema": 1, "jobs": [
        { "step": "turn", "input": "{{input}}", "output": "{{output}}", "removed": 1.0 },
        { "step": "turn", "input": "{{Domain}}:kept", "output": "{{Domain}}:kept2", "removed": 1.0 } ] }
      """;

  [Theory]
  [InlineData("held", "kept3")]
  [InlineData("kept3", "held")]
  public void A_machining_job_on_a_withheld_code_is_left_out_and_the_rest_load(
    string input,
    string output
  ) {
    WithholdHeld();
    var registry = new MachiningJobRegistry();

    var errors = MachiningJobLoader.Load(
      [
        (
          $"{Domain}:config/machiningjobs/m.json",
          Machining($"{Domain}:{input}", $"{Domain}:{output}")
        ),
      ],
      registry
    );

    Assert.Empty(errors);
    Assert.Equal([$"{Domain}:kept"], registry.All.Select(j => j.Input));
  }

  [Fact]
  public void A_machining_job_loads_when_nothing_is_withheld() {
    var registry = new MachiningJobRegistry();

    MachiningJobLoader.Load(
      [
        (
          $"{Domain}:config/machiningjobs/m.json",
          Machining($"{Domain}:held", $"{Domain}:kept3")
        ),
      ],
      registry
    );

    Assert.Equal(2, registry.All.Count());
  }

  [Theory]
  [InlineData("held", "kept3")]
  [InlineData("kept3", "held")]
  public void A_process_job_on_a_withheld_code_is_left_out_and_the_rest_load(
    string input,
    string output
  ) {
    WithholdHeld();
    var registry = new ProcessJobRegistry();

    var errors = ProcessJobLoader.Load(
      [
        (
          $"{Domain}:config/processjobs/s.json",
          $$"""
          { "schema": 1, "machine": "shear", "jobs": [
            { "input": "{{Domain}}:{{input}}", "output": "{{Domain}}:{{output}}" },
            { "input": "{{Domain}}:kept", "output": "{{Domain}}:kept2" } ] }
          """
        ),
      ],
      registry
    );

    Assert.Empty(errors);
    Assert.Equal(
      [$"{Domain}:kept"],
      registry.Jobs("shear").Select(j => j.Input)
    );
  }

  // Fails when a job naming a withheld code stays, or is reported as an error (mutant: one of the four fields unread).
  [Theory]
  [InlineData("held", "kept3", "kept4", "kept5")]
  [InlineData("kept3", "held", "kept4", "kept5")]
  [InlineData("kept3", "kept4", "held", "kept5")]
  [InlineData("kept3", "kept4", "kept5", "held")]
  public void A_shared_job_on_a_withheld_code_is_left_out_and_the_rest_load(
    string input,
    string output,
    string byproduct,
    string tool
  ) {
    WithholdHeld();
    var registry = new JobRegistry();
    registry.DefineSchema(new NeedsToolWork());

    var errors = JobLoader.Load(
      [($"{Domain}:config/jobmachines/press.json", Press)],
      [
        (
          $"{Domain}:config/jobs/press/a.json",
          Shared("a", input, output, byproduct, tool)
        ),
        (
          $"{Domain}:config/jobs/press/b.json",
          Shared("b", "kept", "kept2", "kept6", "kept7")
        ),
      ],
      out int accepted,
      registry
    );

    Assert.Empty(errors);
    Assert.Equal(1, accepted);
    Assert.Equal([$"{Domain}:press/b"], registry.Jobs.Select(j => j.Id));
  }

  private const string Press = $$"""
    { "schema": 1, "machine": "{{Domain}}:press", "name": "{{Domain}}:press", "action": "{{Domain}}:press-action",
      "blocks": ["{{Domain}}:press"], "work": "needstool" }
    """;

  private static string Shared(
    string id,
    string input,
    string output,
    string byproduct,
    string tool
  ) =>
    $$"""
      { "schema": 1, "id": "{{Domain}}:press/{{id}}", "machine": "{{Domain}}:press",
        "inputs": [{ "type": "item", "code": "{{Domain}}:{{input}}" }],
        "outputs": [{ "type": "item", "code": "{{Domain}}:{{output}}" }],
        "byproducts": [{ "type": "item", "code": "{{Domain}}:{{byproduct}}" }],
        "needs": { "tool": "{{Domain}}:{{tool}}" } }
      """;

  private sealed class NeedsToolWork : IJobWorkSchema {
    public string Id => "needstool";
    public IReadOnlyList<string> Reads { get; } = ["needs.tool"];

    public bool Check(
      Job job,
      JobMachine machine,
      out string? field,
      out string? error
    ) {
      (field, error) = (null, null);
      return true;
    }

    public int Steps(Job job) => 1;

    public void Accept(JobMachine machine, IReadOnlyList<Job> jobs) { }
  }
}
