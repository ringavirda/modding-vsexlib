using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Machining;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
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

  private static Job Pressed(string input, params string[]? allowed) =>
    new(
      $"{Domain}:press/code",
      $"{Domain}:press",
      [new JobStack("item", input, AllowedVariants: allowed)],
      [new JobStack("item", $"{Domain}:kept2")],
      [],
      JobNeeds.None,
      JobShow.None,
      null,
      []
    );

  private static JobRegistry PressRegistry() {
    var registry = new JobRegistry();
    registry.DefineSchema(new NeedsToolWork());
    Assert.Empty(
      JobLoader.Load(
        [($"{Domain}:config/jobmachines/press.json", Press)],
        [],
        out _,
        registry
      )
    );
    return registry;
  }

  private static void WithholdVariants() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(
      ExItemDef
        .Create(Domain, "bar")
        .VariantGroup("metal", "iron", "steel", "lead")
        .ReleaseVariants("later", "bar-steel", "bar-lead")
    );
    _ = ExDefinitions.BuildRecipeAssets(new ExDefinitionOrigin()).ToList();
  }

  // Fails when Contribute keeps a withheld job or reports it (mutant: Shipped returns the job).
  [Fact]
  public void A_contributed_job_on_a_withheld_code_is_left_out_without_a_problem() {
    WithholdHeld();
    JobRegistry registry = PressRegistry();

    Assert.Empty(registry.Contribute([Pressed($"{Domain}:held")]));

    Assert.Empty(registry.Jobs);
  }

  // Fails when a code no def has is dropped with the withheld ones (mutant: an unknown code counts as withheld).
  [Fact]
  public void A_contributed_job_on_an_unknown_code_stays() {
    WithholdHeld();
    JobRegistry registry = PressRegistry();

    registry.Contribute([Pressed($"{Domain}:nowhere")]);

    Assert.Single(registry.Jobs);
  }

  // Fails when a wildcard input keeps a withheld variant or loses a shipped one (mutant: the narrowed
  // list is not put on the job).
  [Fact]
  public void A_wildcard_input_keeps_the_variants_that_are_left() {
    WithholdVariants();
    JobRegistry registry = PressRegistry();

    registry.Contribute([Pressed($"{Domain}:bar-*", "iron", "steel")]);

    Assert.Equal(
      ["iron"],
      Assert.Single(registry.Jobs).Inputs[0].AllowedVariants!
    );
  }

  // Fails when a wildcard with no variant left stays (mutant: an emptied list does not drop).
  [Theory]
  [InlineData("steel", "lead")]
  [InlineData("lead")]
  public void A_wildcard_input_with_no_variant_left_drops_the_job(
    params string[] allowed
  ) {
    WithholdVariants();
    JobRegistry registry = PressRegistry();

    registry.Contribute([Pressed($"{Domain}:bar-*", allowed)]);

    Assert.Empty(registry.Jobs);
  }

  // Fails when a step's tool or offhand is not read (mutant: CraftStepsWork.Tools yields nothing, or one key).
  [Theory]
  [InlineData("tool")]
  [InlineData("offhand")]
  public void A_job_whose_step_tool_is_withheld_is_left_out(string key) {
    WithholdHeld();
    JobRegistry registry = PressRegistry();
    Job job = Pressed($"{Domain}:kept") with {
      Work = new JsonObject(
        JToken.Parse($$"""{ "steps": [{ "{{key}}": "{{Domain}}:held" }] }""")
      ),
    };

    registry.Contribute([job]);

    Assert.Empty(registry.Jobs);
  }

  // Fails when a side that built no recipe assets keeps withheld jobs (mutant: AssetsLoaded records nothing).
  [Fact]
  public void A_servers_client_leaves_withheld_jobs_out() {
    ExReleases.Declare(Domain, "alpha", ["alpha", "later"]);
    ExDefinitions.RegisterItem(
      ExItemDef.Create(Domain, "held").Release("later")
    );
    ExDefinitions.ClearRecipeDrops();
    ICoreClientAPI client = Substitute.For<ICoreClientAPI>();
    client.Side.Returns(EnumAppSide.Client);
    client.IsSinglePlayer.Returns(false);

    new ExpandedLibModSystem().AssetsLoaded(client);
    JobRegistry registry = PressRegistry();
    registry.Contribute([Pressed($"{Domain}:held")]);

    Assert.Empty(registry.Jobs);
  }

  // Fails when a contributed terminal or machining job on a withheld code is taken (mutant: the check
  // dropped from either Contribute).
  [Fact]
  public void Contributed_terminal_and_machining_jobs_on_a_withheld_code_are_left_out() {
    WithholdHeld();
    var process = new ProcessJobRegistry();
    var machining = new MachiningJobRegistry();

    Assert.Empty(
      process.Contribute(
        new ProcessJobSet(
          1,
          "shear",
          [
            new ProcessJob(
              $"{Domain}:held",
              $"{Domain}:kept2",
              1,
              null,
              null,
              0f
            ),
          ]
        )
      )
    );
    Assert.Empty(
      machining.Contribute(
        new MachiningJobSet(
          1,
          [
            new MachiningJob(
              "turn",
              $"{Domain}:held",
              $"{Domain}:kept2",
              1,
              null,
              1f,
              null,
              0,
              1,
              null,
              [],
              [],
              null
            ),
          ]
        )
      )
    );

    Assert.Empty(process.Jobs("shear"));
    Assert.Empty(machining.All);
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
