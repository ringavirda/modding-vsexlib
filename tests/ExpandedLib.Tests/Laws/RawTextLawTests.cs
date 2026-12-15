#if GAME_GE_1_22
using System;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Blocks;
using ExpandedLib.Checks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The raw text law against a block that names itself raw at one construction stage, a stage
/// whose tool refusal reads raw, and a handbook bill that leaves a line out.</summary>
[Collection("WorldState")]
public class RawTextLawTests : IDisposable
{
  private static readonly System.Reflection.Assembly[] Exlib =
  [
    typeof(BlockStructureFiller).Assembly,
  ];

  public RawTextLawTests()
  {
    TestLang.Init();
    BillSources.ResetForWorld();
    BillSources.Register("exlib:grid", new GridBillSource());
    BillSources.Register("exlib:construction", new ConstructionBillSource());
    BillSources.Register("exlib:process", new ProcessBillSource());
  }

  public void Dispose()
  {
    BillSources.ResetForWorld();
    ExlibChecks.ClearDeclarations();
  }

  private static void Prepare(TestWorld world)
  {
    world.RegisterClass("test-stagednamed", typeof(StagedNamed));
    world.RegisterItem("test:wrench-iron");
    world.RegisterItem("test:hammer-iron");
  }

  private static TestWorld Stand(params ExBlockDef[] defs) =>
    BlockLaws.Stand(defs, Exlib, Prepare);

  private static string[] Of(BlockLaws.Law law, string prefix) =>
    [
      .. law.Findings.Where(f =>
        f.StartsWith(prefix, StringComparison.Ordinal)
      ),
    ];

  // Fails when the law reads a construction block at its fresh and completed states only: stage 2 of
  // three names itself raw and stage 1 does not.
  [Fact]
  [PlantedDefect(typeof(RawTextLaw), nameof(RawTextLaw.Placed))]
  public void A_name_raw_at_a_middle_stage_is_found_at_that_stage()
  {
    TestWorld world = Stand(
      ExBlockDef
        .Create("test", "staged")
        .Class("test-stagednamed")
        .Construction(c => c.Stage(_ => { }).Stage(_ => { }).Stage(_ => { }))
    );

    BlockLaws.Law law = RawTextLaw.Placed(world, "test", 1, [], []);

    string finding = Assert.Single(Of(law, "test:staged stage 2 name"));
    Assert.Contains("'iiex:r'", finding);
    Assert.Empty(Of(law, "test:staged stage 1 name"));
  }

  // Fails when the law leaves the refusal that names the next stage's tool or off-hand tool unread, or
  // reads it at the wrong stage.
  [Fact]
  [PlantedDefect(typeof(RawTextLaw), nameof(RawTextLaw.Placed))]
  public void A_refusal_naming_the_next_stages_tools_is_read_before_that_stage()
  {
    TestWorld world = Stand(
      ExBlockDef
        .Create("test", "staged")
        .Construction(c =>
          c.Stage(_ => { })
            .Stage(s => s.Tool("test:wrench-*", offHand: "test:hammer-*"))
            .Stage(_ => { })
        )
    );

    BlockLaws.Law law = RawTextLaw.Placed(world, "test", 1, [], []);

    Assert.Single(Of(law, "test:staged stage 0 missing tool shows"));
    Assert.Single(Of(law, "test:staged stage 0 missing off-hand tool shows"));
    Assert.Empty(Of(law, "test:staged stage 1 missing"));
  }

  // Fails when the handbook read stops naming a bill line or station the page leaves out.
  [Fact]
  [PlantedDefect(typeof(RawTextLaw), nameof(RawTextLaw.Handbook))]
  public void A_bill_station_matching_nothing_is_a_finding()
  {
    ExlibChecks.Produces(
      "test",
      "test:burden",
      "the floor",
      "test:floor",
      "game:stick"
    );
    TestWorld world = Stand(ExBlockDef.Create("test", "burden"));
    world.RegisterItem("game:stick");
    world.Log.Expect(EnumLogType.Warning, "matches no collectible");

    BlockLaws.Law law = RawTextLaw.Handbook(world, "test");

    Assert.Equal(
      ["test:burden bill leaves out 'test:floor', which matches nothing"],
      Of(law, "test:burden bill")
    );
  }

  private sealed class StagedNamed : Block
  {
    public override string GetPlacedBlockName(
      IWorldAccessor world,
      BlockPos pos
    ) =>
      world
        .BlockAccessor.GetBlockEntity(pos)
        ?.GetBehavior<ExRightClickConstructable>()
        ?.CurrentCompletedStage == 2
        ? "iiex:raw"
        : "Staged";
  }
}
#endif
