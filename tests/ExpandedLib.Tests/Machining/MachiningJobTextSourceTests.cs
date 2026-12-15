using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>The cuts of the machining job catalogue as process text.</summary>
public sealed class MachiningJobTextSourceTests {
  private static readonly Dictionary<string, string> Names = new() {
    ["t:casting"] = "Pulley casting",
    ["t:bored"] = "Bored pulley",
  };

  private static MachineKindRegistry Kinds(params string[] codes) {
    var registry = new MachineKindRegistry();
    registry.Contribute(
      new MachineKindSet(
        1,
        [
          .. codes.Select(code => new MachineKind(
            code,
            1f,
            0f,
            [],
            [
              new MachineKindStep(
                "bore",
                CutMotion.Rotary,
                100f,
                "bit",
                null,
                null
              ),
            ]
          )),
        ]
      )
    );
    return registry;
  }

  private static MachiningJob Job(
    string[] machines,
    MachiningHand? hand = null
  ) =>
    MachiningTestData.Job("bore", "t:casting", "t:bored") with {
      Machines = machines,
      Hand = hand,
    };

  private static ProcessText Built(MachiningJobTextSource source) {
    var text = new ProcessText();
    text.Register(source);
    using var world = new TestWorld();
    text.Build(world.World);
    return text;
  }

  private static Block Machine(int id, string code, string kind) =>
    new() {
      Code = new AssetLocation(code),
      BlockId = id,
      Attributes = new JsonObject(
        JToken.Parse(
          "{ \"" + MachineKind.AttributeKey + "\": \"" + kind + "\" }"
        )
      ),
    };

  private static string[] RegisteredOnly(bool output, bool block, string kind) {
    var jobs = new MachiningJobRegistry();
    jobs.Contribute(MachiningTestData.Set(Job([])));
    using var world = new TestWorld();
    world.Register(
      new Item { Code = new AssetLocation("t:casting"), ItemId = 9401 }
    );
    if (output)
      world.Register(
        new Item { Code = new AssetLocation("t:bored"), ItemId = 9402 }
      );
    if (block)
      world.Register(Machine(9403, "t:machine-block", kind));
    var text = new ProcessText();
    text.Register(
      new MachiningJobTextSource(
        jobs,
        Kinds("t:lathe", "t:boringmill"),
        new CraftSequenceRegistry(),
        registeredOnly: true
      )
    );
    text.Build(world.World);
    return [.. text.EdgesFor("t:casting").Select(e => e.Station!)];
  }

  // Fails when a kind no block of the world names is offered (mutant: the kind filter removed).
  [Fact]
  public void A_kind_no_block_names_is_not_offered() {
    Assert.Equal(
      ["exlib:processtext-machine-lathe"],
      RegisteredOnly(output: true, block: true, "t:lathe")
    );
    Assert.Empty(RegisteredOnly(output: true, block: false, "t:lathe"));
  }

  // Fails when a job whose output is no collectible of the world is offered (mutant: the job filter removed).
  [Fact]
  public void A_job_with_a_missing_output_is_not_offered() =>
    Assert.Empty(RegisteredOnly(output: false, block: true, "t:lathe"));

  // Fails when a job offered at several kinds names only the first: the second kind's edge is missing.
  [Fact]
  public void Machining_job_names_its_machine_kind() {
    var jobs = new MachiningJobRegistry();
    jobs.Contribute(MachiningTestData.Set(Job([])));
    ProcessText text = Built(
      new MachiningJobTextSource(
        jobs,
        Kinds("t:lathe", "t:boringmill"),
        new CraftSequenceRegistry()
      )
    );

    Assert.Equal(
      [
        "exlib:processtext-machine-lathe",
        "exlib:processtext-machine-boringmill",
      ],
      text.EdgesFor("t:casting").Select(e => e.Station)
    );
    Assert.Equal(
      "exlib:processtext-step-bore",
      text.EdgesFor("t:casting")[0].Process
    );
  }

  // Fails when a job that names its kinds is also offered at every kind that has the step.
  [Fact]
  public void A_named_kind_is_the_only_kind() {
    var jobs = new MachiningJobRegistry();
    jobs.Contribute(MachiningTestData.Set(Job(["t:lathe"])));
    ProcessText text = Built(
      new MachiningJobTextSource(
        jobs,
        Kinds("t:lathe", "t:boringmill"),
        new CraftSequenceRegistry()
      )
    );

    Assert.Equal(
      ["exlib:processtext-machine-lathe"],
      text.EdgesFor("t:casting").Select(e => e.Station)
    );
  }

  // Fails when Hand is ignored: no hand edge is read, or the hand edge is not marked as a hand route.
  [Fact]
  public void Hand_job_reads_at_the_vice() {
    var jobs = new MachiningJobRegistry();
    jobs.Contribute(
      MachiningTestData.Set(
        Job(["t:lathe"], new MachiningHand("workbench-vice", "t:pulley (vice)"))
      )
    );
    var sequences = new CraftSequenceRegistry();
    sequences.Contribute(
      new CraftSequenceSet(
        CraftSequenceSet.CurrentSchema,
        "workbench-vice",
        [
          new CraftSequence(
            "t:pulley (vice)",
            [
              new CraftStep("game:file-*", null, 1f, null, null, null),
              new CraftStep("game:file-*", null, 1f, null, null, null),
              new CraftStep("game:file-*", null, 1f, null, null, null),
            ],
            []
          ),
        ]
      )
    );
    ProcessText text = Built(
      new MachiningJobTextSource(jobs, Kinds("t:lathe"), sequences)
    );

    string line = text.UsedFor("t:casting", ProcessTextWords.Of(Names))!;

    Assert.Equal(
      "Used for: bored at the lathe or worked at the vice bench in 3 steps, into a bored pulley",
      line
    );
    Assert.Single(text.EdgesFor("t:casting"), e => e.Hand);
    ProcessEdge hand = text.EdgesFor("t:casting").Single(e => e.Hand);
    Assert.Equal("exlib:processtext-action-craft-workbench-vice", hand.Action);
    Assert.Equal([3], hand.ActionArgs);
    Assert.Equal(
      "exlib:processtext-action-step-bore-lathe",
      text.EdgesFor("t:casting").Single(e => !e.Hand).Action
    );
  }
}
