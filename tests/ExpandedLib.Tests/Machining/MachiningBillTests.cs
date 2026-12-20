#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>A machining job read as a bill edge.</summary>
[Collection("WorldState")]
public class MachiningBillTests : IDisposable
{
  private const float Energy = 5000f;
  private const float Power = 100f;

  private readonly TestWorld _world = new();

  public MachiningBillTests()
  {
    BillSources.ResetForWorld();
    BillSources.Register("exlib:machining", new MachiningBillSource());
    MachineKindRegistry.Shared.Contribute(
      new MachineKindSet(
        MachineKindSet.CurrentSchema,
        [
          new MachineKind(
            "t:lathe",
            4f,
            0f,
            [],
            [
              new MachineKindStep(
                "turn",
                CutMotion.Rotary,
                Power,
                "bit",
                null,
                null
              ),
            ]
          ),
        ]
      )
    );
    foreach (
      (string code, int id) in new[] { ("t:lathe", 6201), ("t:lathe2", 6202) }
    )
    {
      Block block = TestBlocks.Configure(new Block(), code, id);
      block.Attributes = new JsonObject(
        new JObject { ["machinekind"] = "t:lathe" }
      );
      _world.Register(block);
    }
    MachiningJobRegistry.Shared.Contribute(
      new MachiningJobSet(
        MachiningJobSet.CurrentSchema,
        [
          MachiningTestData.Job("turn", "game:ingot-iron", "t:holed") with
          {
            Fixture = "game:chuck",
            Energy = Energy,
            Byproducts = [new MachiningByproduct("t:chips", 2)],
          },
        ]
      )
    );
  }

  public void Dispose()
  {
    BillSources.ResetForWorld();
    MachiningJobRegistry.Shared.Clear();
    MachineKindRegistry.Shared.Clear();
  }

  // Fails when a byproduct is taken off the input instead of credited: 3 jobs read 6 chips left over
  // and still ask 3 iron.
  [Fact]
  public void A_job_keeps_its_fixture_and_machine_and_credits_its_byproduct()
  {
    IReadOnlyList<BillLine> bill = Bill.Expand(_world.World, "t:holed", 3);

    BillLine work = Assert.Single(bill, l => l.Kind == BillLineKind.Work);
    Assert.Equal(
      (BillDepartment.MachineShop, 3d, "t:lathe"),
      (work.Department, work.Count, work.Text)
    );
    Assert.Equal(
      6,
      Assert
        .Single(
          bill,
          l => l.Kind == BillLineKind.Byproduct && l.Code == "t:chips"
        )
        .Count
    );
    Assert.Equal(
      3,
      Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
    );
    Assert.Equal(
      ["game:chuck", "t:lathe"],
      bill.Where(l => l.Kind == BillLineKind.Kept).Select(l => l.Code).Order()
    );
  }

  // Fails when a machine without the job's step is named as a way to do it.
  [Fact]
  public void A_machine_without_the_jobs_step_makes_nothing()
  {
    MachineKindRegistry.Shared.Contribute(
      new MachineKindSet(
        MachineKindSet.CurrentSchema,
        [new MachineKind("t:planer", 4f, 0f, [], [])]
      )
    );
    Block planer = TestBlocks.Configure(new Block(), "t:planer", 6203);
    planer.Attributes = new JsonObject(
      new JObject { ["machinekind"] = "t:planer" }
    );
    _world.Register(planer);

    Assert.DoesNotContain(
      new MachiningBillSource().Edges(_world.World),
      e => e.Station == "t:planer"
    );
  }

  // Fails when the seconds are read from another step's power or the declared energy is ignored.
  [Fact]
  public void A_job_reads_its_seconds_at_its_kinds_step_power()
  {
    BillEdge edge = new MachiningBillSource()
      .Edges(_world.World)
      .First(e => e.Output == "t:holed");

    Assert.Equal(MachineCut.JobSeconds(Energy, Power), edge.Seconds);
    Assert.Equal(BillDepartment.MachineShop, edge.Department);
  }
}
#endif
