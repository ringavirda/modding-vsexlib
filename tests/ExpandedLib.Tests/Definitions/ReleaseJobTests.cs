using System;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Machining;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A machining or process job naming a code the shipped release withholds is left out by its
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
}
