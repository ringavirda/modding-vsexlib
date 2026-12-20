#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary><see cref="StructureBreaks"/> against small megablocks and constructions that each break
/// one way: whole, leaving fillers, throwing, dropping nothing, refunding through a wildcard the
/// construction never stored, or other than it was paid; code-first, and loaded from the JSON of the
/// BreakFixture mod.</summary>
public class StructureBreaksTests
{
  private static readonly FillerCellSpec[] TwoCells =
  [
    new(-1, 0, 0),
    new(1, 0, 0),
  ];

  private static readonly FillerCellSpec[] ThreeCells =
  [
    new(-1, 0, 0),
    new(1, 0, 0),
    new(2, 0, 0),
  ];

  private static ExBlockDef Mega(
    string code,
    string cls = "ExFilledMegastructure"
  ) => ExBlockDef.Create("test", code).Class(cls).FillerOffsets(TwoCells);

  private static StructureBreaks.Result Run(params ExBlockDef[] defs) =>
    Run(_ => { }, defs);

  private static StructureBreaks.Result Run(
    Action<TestWorld> prepare,
    params ExBlockDef[] defs
  ) => Run(1, prepare, defs);

  private static StructureBreaks.Result Run(
    int threads,
    Action<TestWorld> prepare,
    params ExBlockDef[] defs
  ) =>
    StructureBreaks.Run(
      defs,
      [typeof(BlockStructureFiller).Assembly],
      world =>
      {
        world.RegisterClass("test-leavesfillers", typeof(LeavesFillers));
        world.RegisterClass("test-growsfillers", typeof(GrowsFillers));
        world.RegisterClass("test-recordsplacement", typeof(RecordsPlacement));
        world.RegisterClass("test-recordsbreakers", typeof(RecordsBreakers));
        world.RegisterClass("test-throwsonbreak", typeof(ThrowsOnBreak));
        world.RegisterClass("test-dropsnothing", typeof(DropsNothing));
        world.RegisterClass("test-plain", typeof(PlainBe));
        world.RegisterClass("test-addsstick", typeof(AddsAStick));
        world.RegisterClass("test-onlyflint", typeof(OnlyAFlint));
        prepare(world);
      },
      threads
    );

  // Fails when the merged tallies come out in finish order or reversed, or a variant is broken twice
  // or not at all on the threads.
  [Fact]
  public void Breaking_on_four_threads_gives_the_serial_result_in_the_serial_order()
  {
    ExBlockDef[] defs =
    [
      Mega("ok").VariantGroup("side", "n", "e", "s", "w"),
      Mega("leaves", "test-leavesfillers"),
      Mega("throws", "test-throwsonbreak"),
      Mega("empty", "test-dropsnothing"),
    ];

    StructureBreaks.Result serial = Run(1, _ => { }, defs);
    StructureBreaks.Result threaded = Run(4, _ => { }, defs);

    Assert.True(serial.Failures.Count >= 3);
    Assert.Equal(serial.Failures, threaded.Failures);
    Assert.Equal(serial.Blocks, threaded.Blocks);
    Assert.Equal(serial.Variants, threaded.Variants);
    Assert.Equal(serial.Breaks, threaded.Breaks);
    Assert.Equal(
      serial.Spawned.Select(s => s.ToString()),
      threaded.Spawned.Select(s => s.ToString())
    );
  }

  /// <summary>Breaks per cell of a three-stage construction: stage 0 once, stages 1 and 2 once per
  /// payment.</summary>
  private const int ThreeStageBreaks = 1 + 2 * 3;

  // Fails when a fresh TestWorld runs no break or no removal hooks: the fillers outlive the
  // principal.
  [Fact]
  public void A_megablock_that_clears_its_footprint_passes_from_every_cell()
  {
    StructureBreaks.Result result = Run(
      Mega("mega").VariantGroup("side", "n", "e")
    );

    Assert.Empty(result.Failures);
    Assert.Equal(1, result.Blocks);
    Assert.Equal(2, result.Variants);
    Assert.Equal(2 * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when the standing-cell check is dropped.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_megablock_that_leaves_its_fillers_fails_as_left_standing()
  {
    StructureBreaks.Result result = Run(Mega("leaves", "test-leavesfillers"));

    Assert.Equal(1 + TwoCells.Length, result.Failures.Count);
    Assert.All(
      result.Failures,
      f => Assert.Contains("left", f, StringComparison.Ordinal)
    );
    Assert.Contains("broken from the principal", result.Failures[0]);
  }

  // Fails when the break is not wrapped in the catch that records it.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_break_that_throws_fails_with_the_exception()
  {
    StructureBreaks.Result result = Run(Mega("throws", "test-throwsonbreak"));

    Assert.Equal(1 + TwoCells.Length, result.Failures.Count);
    Assert.All(
      result.Failures,
      f => Assert.Contains("threw InvalidOperationException", f)
    );
  }

  // Fails when AddOwnDrops adds nothing to the expected drops.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_break_that_drops_nothing_fails_against_the_definition_drops()
  {
    StructureBreaks.Result result = Run(Mega("empty", "test-dropsnothing"));

    Assert.Equal(1 + TwoCells.Length, result.Failures.Count);
    Assert.All(
      result.Failures,
      f => Assert.EndsWith("dropped test:empty x0 (expected: 1..1)", f)
    );
  }

  // Fails when AddOwnDrops leaves out a behaviour's stacks that do not replace the definition drops.
  [Fact]
  public void A_behaviour_adding_to_the_drops_is_expected_beside_them()
  {
    StructureBreaks.Result result = Run(
      world => world.RegisterItem("game:stick"),
      Mega("adds").Behavior("test-addsstick")
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.All(
      result.Spawned,
      s =>
        Assert.Equal(
          ["game:stick x1", "test:adds x1"],
          s.Stacks.Select(t => $"{t.Collectible.Code} x{t.StackSize}")
            .Order(StringComparer.Ordinal)
        )
    );
  }

  // Fails when AddOwnDrops reads the behaviours of a block whose class overrides GetDrops: the stick
  // the class never drops is then expected.
  [Fact]
  public void A_class_overriding_its_drops_is_held_to_its_definition_drops()
  {
    StructureBreaks.Result result = Run(
      world => world.RegisterItem("game:stick"),
      Mega("overrides", "test-dropsnothing")
        .NoDrops()
        .Behavior("test-addsstick")
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal(1 + TwoCells.Length, result.Breaks);
    Assert.All(result.Spawned, s => Assert.Empty(s.Stacks));
  }

  // Fails when AddOwnDrops reads a behaviour that prevents what follows as one that passes through:
  // the earlier behaviour's stick and the block itself are then expected.
  [Fact]
  public void A_behaviour_preventing_what_follows_leaves_only_its_own_drops()
  {
    StructureBreaks.Result result = Run(
      world =>
      {
        world.RegisterItem("game:stick");
        world.RegisterItem("game:flint");
      },
      Mega("only").Behavior("test-addsstick").Behavior("test-onlyflint")
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal(1 + TwoCells.Length, result.Breaks);
    Assert.All(
      result.Spawned,
      s =>
        Assert.Equal(
          "game:flint x1",
          Assert.Single(s.Stacks) is var t
            ? $"{t.Collectible.Code} x{t.StackSize}"
            : null
        )
    );
  }

  // Fails when Build stops seeding StoredWildCards (the refund throws KeyNotFoundException), or when
  // a part-built stage is broken from the principal alone.
  [Fact]
  public void A_built_construction_refunds_every_paid_stage_from_every_cell()
  {
    StructureBreaks.Result result = Run(
      Mega("built")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.RequireMetalPlate("test", 2))
            .Stage(s => s.Require("game:plank-oak", 3))
        )
    );

    Assert.Empty(result.Failures);
    Assert.Equal(ThreeStageBreaks * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when a stage that names a tool is paid with an empty hand, which the stage refuses.
  [Fact]
  public void A_construction_with_a_tool_stage_is_paid_holding_the_tool()
  {
    StructureBreaks.Result result = Run(
      world =>
      {
        world.RegisterItem("game:stick");
        world.RegisterItem("test:chisel");
      },
      Mega("tooled")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Tool("test:chisel").Require("game:stick", 2))
        )
    );

    Assert.Empty(result.Failures);
    Assert.Equal(4 * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when a chisel stage is paid with no hammer in the off hand, which the stage refuses.
  [Fact]
  public void A_chisel_stage_is_paid_with_a_hammer_in_the_off_hand()
  {
    StructureBreaks.Result result = Run(
      world =>
      {
        world.RegisterItem("game:stick");
        world.RegisterItem("test:chisel").Tool = EnumTool.Chisel;
        Item hammer = world.RegisterItem("test:hammer");
        hammer.Tool = EnumTool.Hammer;
        hammer.StorageFlags |= EnumItemStorageFlags.Offhand;
      },
      Mega("chiseled")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Tool("test:chisel").Require("game:stick", 2))
        )
    );

    Assert.Empty(result.Failures);
    Assert.Equal(4 * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when a stage's declared off-hand tool is not held, which the stage refuses.
  [Fact]
  public void A_stage_with_an_off_hand_tool_is_paid_holding_it()
  {
    StructureBreaks.Result result = Run(
      world =>
      {
        world.RegisterItem("game:stick");
        world.RegisterItem("test:saw");
        world.RegisterItem("test:vise").StorageFlags |=
          EnumItemStorageFlags.Offhand;
      },
      Mega("offhanded")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.Tool("test:saw", "test:vise").Require("game:stick", 2)
            )
        )
    );

    Assert.Empty(result.Failures);
    Assert.Equal(4 * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when Build expects a later stage's {metal} unfilled: the refund names the stored metal.
  [Fact]
  public void A_later_stage_taking_the_stored_metal_refunds_that_metal()
  {
    StructureBreaks.Result result = Run(
      Mega("taken")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.RequireMetalPlate("test", 2))
            .Stage(s => s.RequireMetalRod("test", 1))
        )
    );

    Assert.Empty(result.Failures);
    Assert.Equal(ThreeStageBreaks * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when Build applies the ratio to an unlisted code: a casting of 3 is expected whole, never
  // 1..2, and a listed brick of 3 at half is 1..2, never 3.
  [Fact]
  public void A_construction_refunds_castings_whole_and_listed_codes_at_its_salvage_ratio()
  {
    StructureBreaks.Result result = Run(
      Mega("salvage")
        .EntityClass("test-plain")
        .Construction(c =>
          c.BrokenDropsRatio(0.5f)
            .BrokenDropsLost("game:plank-*")
            .Stage(s => s.Require("game:stick", 3))
            .Stage(s => s.Require("game:plank-oak", 3))
        )
    );

    Assert.Empty(result.Failures);
  }

  // Fails when GetConstructionDrops stops refunding the stage just completed: the wildcard stage is
  // then never resolved.
  [Fact]
  public void A_wildcard_ingredient_with_no_stored_wildcard_throws_on_break()
  {
    StructureBreaks.Result result = Run(
      Mega("wild")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:plank-*", 2, allowedVariants: ["oak"]))
        )
    );

    Assert.NotEmpty(result.Failures);
    Assert.All(
      result.Failures,
      f => Assert.Contains("threw NullReferenceException", f)
    );
    Assert.Contains(result.Failures, f => f.Contains("at stage 1"));
  }

  // Fails when StageCount returns 0 for a definition whose stages did not stand up.
  [Fact]
  public void Stages_without_an_entity_class_fail_as_not_stood_up()
  {
    StructureBreaks.Result result = Run(
      Mega("noentity")
        .Construction(c => c.Stage(s => s.Require("game:stick", 1)))
    );

    Assert.Equal(0, result.Breaks);
    string failure = Assert.Single(result.Failures);
    Assert.Contains("stands up without them", failure);
  }

  // Fails when Build seeds a stored wildcard with null instead of refusing, or when a stage that
  // cannot be stood up is retried from every cell.
  [Fact]
  public void A_stored_wildcard_with_no_allowed_variant_cannot_be_stood_up()
  {
    StructureBreaks.Result result = Run(
      Mega("novariant")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:plank-*", 2, storeWildCard: "wood"))
        )
    );

    var failures = result
      .Failures.Where(f => f.Contains("at stage 1", StringComparison.Ordinal))
      .ToList();
    Assert.Equal(3, failures.Count);
    Assert.All(
      failures,
      f =>
      {
        Assert.Contains("could not be stood up", f);
        Assert.Contains(
          "stage 1 stores wildcard 'wood' for game:plank-* but names no allowed variant, and the world holds none",
          f
        );
      }
    );
  }

  // Fails when Offers pays a wildcard without allowed variants in nothing the world holds (the
  // stage cannot be stood up), or in a variant the ingredient skips (the game refuses birch).
  [Fact]
  public void A_stored_wildcard_with_no_allowed_variant_is_paid_in_one_the_world_holds()
  {
    StructureBreaks.Result result = Run(
      world =>
      {
        int id = 61000;
        foreach (string wood in new[] { "birch", "oak", "pine" })
          world.Register(
            TestBlocks.Configure(
              new Block(),
              $"game:plank-{wood}",
              id++,
              ("wood", wood)
            )
          );
      },
      Mega("anywood")
        .EntityClass("test-plain")
        .EntityBehavior(
          "ExRightClickConstructable",
          JObject.Parse(
            """
            {
              "stages": [
                { "requireStacks": [{ "type": "item", "code": "game:stick", "quantity": 1 }] },
                {
                  "requireStacks": [
                    {
                      "type": "block",
                      "code": "game:plank-*",
                      "quantity": 2,
                      "storeWildCard": "wood",
                      "skipVariants": ["birch"]
                    }
                  ]
                }
              ]
            }
            """
          )
        )
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal((1 + 3) * (1 + TwoCells.Length), result.Breaks);
    Assert.Equal(
      "game:plank-oak x2, game:stick x1",
      string.Join(
        ", ",
        result
          .Spawned.Single(s =>
            s.Stage == 1
            && s.Cell == -1
            && s.Paid == StructureBreaks.Payment.Survival
          )
          .Stacks.Select(s => $"{s.Collectible.Code} x{s.StackSize}")
          .Where(s => !s.StartsWith("test:", StringComparison.Ordinal))
          .Order(StringComparer.Ordinal)
      )
    );
  }

  // Fails when Offers sends an any-of code to Held, pays one alternative at every stage, or the
  // refund expects other than the code the construction stored.
  [Fact]
  public void An_any_of_ingredient_is_paid_in_the_next_code_the_world_holds_and_refunded_as_stored()
  {
    StructureBreaks.Result result = Run(
      world =>
      {
        world.RegisterItem("game:flint");
        world.RegisterItem("game:stick");
      },
      Mega("anyof")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.RequireAnyOf(["game:flint", "game:stick"], 2, storeAs: "first")
            )
            .Stage(s =>
              s.RequireAnyOf(["game:flint", "game:stick"], 3, storeAs: "second")
            )
        )
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal(
      "game:flint x2, game:stick x1, game:stick x3",
      string.Join(
        ", ",
        result
          .Spawned.Single(s =>
            s.Stage == 2
            && s.Cell == -1
            && s.Paid == StructureBreaks.Payment.Survival
          )
          .Stacks.Select(s => $"{s.Collectible.Code} x{s.StackSize}")
          .Where(s => !s.StartsWith("test:", StringComparison.Ordinal))
          .Order(StringComparer.Ordinal)
      )
    );
  }

  // Fails when Offers stands in an alternative that is no whole code, or offers an any-of code
  // nothing the world holds matches, instead of failing the stage as one that cannot be stood up.
  [Fact]
  public void An_any_of_ingredient_naming_no_whole_code_the_world_holds_cannot_be_stood_up()
  {
    StructureBreaks.Result result = Run(
      Mega("anyofnone")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.RequireAnyOf(["game:nothingheld-*"], 1))
        )
    );

    Assert.Contains(
      result.Failures,
      f =>
        f.Contains("could not be stood up")
        && f.Contains("and the world holds none of it")
    );
  }

  // Fails when Offers reads an any-of code only against what the world already holds, so a
  // stage naming a whole code nothing has registered cannot be stood up.
  [Fact]
  public void An_any_of_ingredient_the_world_lacks_is_paid_in_its_whole_alternative()
  {
    StructureBreaks.Result result = Run(
      Mega("anyofwhole")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.RequireAnyOf(
                ["game:firebrick", "game:refractory-tier*"],
                2,
                storeAs: "brick"
              )
            )
        )
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal((1 + 3) * (1 + TwoCells.Length), result.Breaks);
    Assert.Equal(
      "game:firebrick x2, game:stick x1",
      string.Join(
        ", ",
        result
          .Spawned.Single(s =>
            s.Stage == 1
            && s.Cell == -1
            && s.Paid == StructureBreaks.Payment.Survival
          )
          .Stacks.Select(s => $"{s.Collectible.Code} x{s.StackSize}")
          .Where(s => !s.StartsWith("test:", StringComparison.Ordinal))
          .Order(StringComparer.Ordinal)
      )
    );
  }

  // Fails when InScope reads only the plain attributes.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.InScope))]
  public void InScope_reads_filler_offsets_by_type()
  {
    ExBlockDef byType = ExBlockDef
      .Create("test", "bytype")
      .VariantGroup("side", "n", "e")
      .FillerOffsetsByType("*-n", TwoCells);

    Assert.True(StructureBreaks.InScope(byType));
  }

  // Fails when InScope stops reading construction stages.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.InScope))]
  public void InScope_reads_construction_stages()
  {
    ExBlockDef staged = ExBlockDef
      .Create("test", "staged")
      .Construction(c => c.Stage(s => s.AddElements("Root")));

    Assert.True(StructureBreaks.InScope(staged));
  }

  [Fact]
  public void A_definition_with_neither_is_out_of_scope()
  {
    Assert.False(StructureBreaks.InScope(ExBlockDef.Create("test", "plain")));
  }

  // Fails when Run stands up a definition InScope rejects.
  [Fact]
  public void A_definition_out_of_scope_is_not_stood_up()
  {
    StructureBreaks.Result result = Run(ExBlockDef.Create("test", "plain"));

    Assert.Equal(0, result.Blocks);
    Assert.Equal(0, result.Breaks);
  }

  #region Sampling

  private static ExBlockDef Sided(string code) =>
    Mega(code)
      .EntityClass("test-plain")
      .VariantGroup("side", "n", "e", "s", "w")
      .Construction(c =>
        c.Stage(s => s.Require("game:stick", 1))
          .Stage(s => s.RequireMetalPlate("test", 2))
          .Stage(s => s.Require("game:plank-oak", 3))
      );

  private static StructureBreaks.Result Sampled(
    BreakSample sample,
    params ExBlockDef[] defs
  ) =>
    StructureBreaks.Run(
      defs,
      [typeof(BlockStructureFiller).Assembly],
      world => world.RegisterClass("test-plain", typeof(PlainBe)),
      1,
      sample
    );

  private static int[] BreaksPerVariant(StructureBreaks.Result result) =>
    [
      .. result
        .Spawned.GroupBy(s => s.Code)
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Count()),
    ];

  // Fails when a variant past the first is given every cell: each of the other three then breaks 13
  // times, not 2.
  [Fact]
  public void The_reduced_sample_breaks_the_first_variant_whole_and_each_other_from_the_principal()
  {
    StructureBreaks.Result result = Sampled(
      BreakSample.Reduced,
      Sided("sided")
    );

    Assert.Empty(result.Failures);
    Assert.Equal(4, result.Variants);
    Assert.Equal(13 + 3 * 2, result.Breaks);
    Assert.Equal([2, 2, 2, 13], BreaksPerVariant(result).Order());
    Assert.Equal(13, result.Spawned.Count(s => s.Code.EndsWith("-n")));
    foreach (
      StructureBreaks.Spawn other in result.Spawned.Where(s =>
        !s.Code.EndsWith("-n")
      )
    )
    {
      Assert.Equal(-1, other.Cell);
      Assert.True(other.Stage is 0 or 2);
      Assert.Equal(
        other.Stage == 0 ? null : StructureBreaks.Payment.Survival,
        other.Paid
      );
    }
  }

  private static string[] Cases(StructureBreaks.Result result) =>
    [
      .. result
        .Spawned.Select(s => $"{s.Code} {s.Stage} {s.Cell} {s.Paid}")
        .Order(StringComparer.Ordinal),
    ];

  // Fails when a part breaks stages outside its own (TakesStage ignoring the part): the two parts then
  // break stage 1 twice and their cases outnumber the whole run's.
  [Fact]
  public void The_parts_of_a_definition_break_each_of_its_cases_once_between_them()
  {
    ExBlockDef def = Sided("parted");
    StructureBreaks.Result whole = Sampled(BreakSample.Reduced, def);

    StructureBreaks.Result[] parts =
    [
      .. Enumerable
        .Range(0, 2)
        .Select(part =>
          Sampled(BreakSample.Reduced.WithPart(def, part, 2), def)
        ),
    ];

    Assert.Empty(whole.Failures);
    Assert.All(parts, part => Assert.Empty(part.Failures));
    Assert.All(parts, part => Assert.NotEqual(0, part.Breaks));
    Assert.Equal(
      Cases(whole),
      parts.SelectMany(Cases).Order(StringComparer.Ordinal)
    );
    Assert.Equal([1], parts[1].Spawned.Select(s => s.Stage).Distinct());
  }

  // Fails when the bound counts a principal-only payment at the cell count, or drops the principal from
  // a payment that breaks every cell: it then misses the run's 19 reduced or 84 whole breaks.
  [Fact]
  public void The_case_bound_of_a_sided_construction_is_the_breaks_its_run_counts()
  {
    ExBlockDef def = Sided("bounded");

    Assert.Equal(19, StructureBreaks.CaseBound(def, BreakSample.Reduced));
    Assert.Equal(
      Sampled(BreakSample.Reduced, def).Breaks,
      StructureBreaks.CaseBound(def, BreakSample.Reduced)
    );
    Assert.Equal(84, StructureBreaks.CaseBound(def));
    Assert.Equal(
      Sampled(BreakSample.Reduced.WithPart(def, 1, 2), def).Breaks,
      StructureBreaks.CaseBound(def, BreakSample.Reduced.WithPart(def, 1, 2))
    );
  }

  // Fails when the bound skips the scope or the sample's block types: a plain block, or one the sample
  // leaves out, then counts breaks.
  [Fact]
  public void A_definition_out_of_scope_or_left_out_of_the_sample_bounds_no_case()
  {
    Assert.Equal(
      0,
      StructureBreaks.CaseBound(ExBlockDef.Create("test", "plain"))
    );
    Assert.Equal(
      0,
      StructureBreaks.CaseBound(
        Sided("left"),
        BreakSample.Parse(null, "test:other")
      )
    );
  }

  // Fails when the fewest parts are not searched from one, or a stage that passes the cap alone asks for
  // more parts than stages: the sided construction then parts at 19, 14 or 1 otherwise than 1, 2, 3.
  [Fact]
  public void A_definition_parts_into_the_fewest_parts_under_the_cap()
  {
    ExBlockDef def = Sided("capped");

    Assert.Equal(1, StructureBreaks.PartsFor(def, BreakSample.Reduced, 19));
    Assert.Equal(2, StructureBreaks.PartsFor(def, BreakSample.Reduced, 14));
    Assert.Equal(3, StructureBreaks.PartsFor(def, BreakSample.Reduced, 13));
    Assert.Equal(3, StructureBreaks.PartsFor(def, BreakSample.Reduced, 1));
  }

  // Fails when a part outside its range is taken: a negative part, or one at or past the part count,
  // then breaks no stage at all.
  [Fact]
  public void A_part_outside_its_range_is_refused()
  {
    ExBlockDef def = Sided("ranged");

    Assert.Throws<ArgumentOutOfRangeException>(() =>
      BreakSample.Reduced.WithPart(def, -1, 2)
    );
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      BreakSample.Reduced.WithPart(def, 2, 2)
    );
  }

  // Fails when the bound or the parts take a null or a cap below one: a null definition or sample then throws
  // NullReferenceException, and a cap of 0 parts the definition into its stages.
  [Fact]
  public void A_null_definition_or_sample_or_a_cap_below_one_is_refused()
  {
    ExBlockDef def = Sided("refused");

    Assert.Throws<ArgumentNullException>(() =>
      StructureBreaks.CaseBound(null!)
    );
    Assert.Throws<ArgumentNullException>(() =>
      StructureBreaks.PartsFor(null!, BreakSample.Reduced, 19)
    );
    Assert.Throws<ArgumentNullException>(() =>
      StructureBreaks.PartsFor(def, null!, 19)
    );
    Assert.Throws<ArgumentOutOfRangeException>(() =>
      StructureBreaks.PartsFor(def, BreakSample.Reduced, 0)
    );
  }

  // Fails when a payment mode is dropped at the principal of the first variant: stages 1 and 2 are
  // then broken in survival alone.
  [Fact]
  public void The_reduced_sample_pays_the_first_variant_in_every_mode_at_every_stage_from_the_principal()
  {
    StructureBreaks.Result result = Sampled(
      BreakSample.Reduced,
      Sided("modes")
    );

    foreach (int stage in new[] { 1, 2 })
    foreach (
      StructureBreaks.Payment mode in Enum.GetValues<StructureBreaks.Payment>()
    )
      Assert.Contains(
        result.Spawned,
        s =>
          s.Code.EndsWith("-n")
          && s.Stage == stage
          && s.Paid == mode
          && s.Cell == -1
      );
    Assert.DoesNotContain(
      result.Spawned,
      s =>
        s.Code.EndsWith("-n")
        && s.Cell >= 0
        && s.Paid
          is StructureBreaks.Payment.Creative
            or StructureBreaks.Payment.CreativeWithCtrl
    );
    Assert.Equal(
      3,
      result.Spawned.Count(s =>
        s.Code.EndsWith("-n")
        && s.Stage == 2
        && s.Paid == StructureBreaks.Payment.Survival
      )
    );
  }

  // Fails when the whole switch is ignored: the sample the environment names stays reduced and
  // breaks 19 times, not 84.
  [Fact]
  public void The_full_switch_breaks_every_variant_from_every_cell_in_every_payment()
  {
    BreakSample full = BreakSample.Parse("1", null);

    Assert.True(full.Full);
    Assert.False(BreakSample.Parse(null, null).Full);
    Assert.False(BreakSample.Parse("0", null).Full);
    StructureBreaks.Result result = Sampled(full, Sided("whole"));
    Assert.Empty(result.Failures);
    Assert.Equal(4 * ThreeStageBreaks * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when the block filter is ignored: the unlisted type is then broken too.
  [Fact]
  public void The_block_filter_limits_the_run_to_the_listed_types()
  {
    BreakSample only = BreakSample.Parse(null, "test:kept, absent");

    Assert.True(only.Filtered);
    Assert.False(BreakSample.Parse(null, " , ").Filtered);
    StructureBreaks.Result result = Sampled(
      only,
      Sided("kept"),
      Sided("dropped")
    );
    Assert.Equal(1, result.Blocks);
    Assert.Equal(4, result.Variants);
    Assert.All(result.Spawned, s => Assert.StartsWith("test:kept-", s.Code));
    Assert.True(BreakSample.Parse(null, "kept").Takes("test:kept"));
    Assert.False(BreakSample.Parse(null, "kept").Takes("test:dropped"));
  }

  #endregion

  #region Payments

  // Fails when the creative Ctrl build stops seeding the first allowed variant: the key then
  // stores nothing and the refund leaves the stage's stack out.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_stage_keyed_with_allowed_variants_breaks_clean_paid_with_ctrl_held()
  {
    StructureBreaks.Result result = Run(
      Mega("gear")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.Require(
                "game:gear-*",
                1,
                storeWildCard: "gear",
                allowedVariants: ["rusty"]
              )
            )
        )
    );

    Assert.Empty(result.Failures);
  }

  // Fails when the offer stores the paid variant under storeWildCard instead of storeAs: the next
  // stage's {brick} is never filled.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_storeAs_stage_is_paid_under_its_stored_key_and_refuses_two_variants()
  {
    StructureBreaks.Result result = Run(
      Mega("bricks")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.Require(
                "game:burnedbrick-*",
                2,
                storeWildCard: "type",
                allowedVariants: ["fire", "red"],
                storeAs: "brick"
              )
            )
            .Stage(s => s.Require("game:burnedbrick-{brick}", 2))
        )
    );

    Assert.Empty(result.Failures);
    Assert.True(result.Breaks > 0);
  }

  // Fails when a keyed stage with no allowedVariants stops being reported as not stood up.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_stage_keyed_without_allowed_variants_is_reported_paid_with_ctrl_held()
  {
    StructureBreaks.Result result = Run(
      Mega("gear")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:gear-*", 1, storeWildCard: "gear"))
        )
    );

    Assert.Equal(3, result.Failures.Count);
    Assert.All(
      result.Failures,
      f =>
        Assert.Contains(
          "could not be stood up: InvalidOperationException: stage 1 stores wildcard 'gear' for game:gear-* but names no allowed variant",
          f
        )
    );
  }

  // Fails when every stage is paid in the same allowed variant: the shared key then refunds what
  // each stage paid.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void Two_stages_storing_one_key_fail_the_refund_comparison()
  {
    string[] woods = ["oak", "birch"];
    StructureBreaks.Result result = Run(
      Mega("shared")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.Require(
                "game:plank-*",
                2,
                storeWildCard: "wood",
                allowedVariants: woods
              )
            )
            .Stage(s =>
              s.Require(
                "game:plank-*",
                3,
                storeWildCard: "wood",
                allowedVariants: woods
              )
            )
        )
    );

    Assert.Equal(2 * (1 + TwoCells.Length), result.Failures.Count);
    Assert.All(
      result.Failures,
      f =>
      {
        Assert.Contains("at stage 2 paid in ", f);
        Assert.DoesNotContain("with Ctrl held", f);
        Assert.EndsWith(
          "dropped game:plank-birch x5 (expected: 3..3), game:plank-oak x0 (expected: 2..2)",
          f
        );
      }
    );
  }

  // Fails when ExRightClickConstructable admits a stored key in two variants inside the stage that
  // stores it: the plate and rod paid in steel and iron are then taken.
  [Fact]
  public void A_stage_storing_its_metal_refuses_two_metals()
  {
    StructureBreaks.Result result = Run(
      Mega("onemetal")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.RequireMetalPlate("test", 2).RequireMetalRod("test", 1)
            )
            .Stage(s => s.RequireMetalNails("test", 1))
        )
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal(ThreeStageBreaks * (1 + TwoCells.Length), result.Breaks);
  }

  // Fails when the run offers no mixed payment before paying a stage that stores a key.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_constructable_taking_two_metals_in_one_stage_fails()
  {
    StructureBreaks.Result result = Run(
      world =>
        world.RegisterClass("ExRightClickConstructable", typeof(TakesAnyMetal)),
      Mega("anymetal")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.RequireMetalPlate("test", 2))
            .Stage(s => s.RequireMetalRod("test", 1))
        )
    );

    Assert.Equal(2 * 2, result.Failures.Count);
    Assert.All(
      result.Failures,
      f =>
        Assert.Contains(
          "stage 1 took 'metal' in two variants, steel and iron",
          f
        )
    );
  }

  // Fails when the creative payment holds Ctrl: the game then records oak, not the birch paid.
  [Fact]
  public void Creative_without_ctrl_pays_from_the_hotbar_as_survival_does()
  {
    StructureBreaks.Result result = Run(
      Mega("birch")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s =>
              s.Require(
                "game:plank-*",
                2,
                storeWildCard: "wood",
                allowedVariants: ["birch"]
              )
            )
        )
    );

    string Refund(StructureBreaks.Payment paid) =>
      string.Join(
        ", ",
        result
          .Spawned.Single(s => s.Stage == 1 && s.Cell == -1 && s.Paid == paid)
          .Stacks.Select(s => $"{s.Collectible.Code} x{s.StackSize}")
          .Where(s => !s.StartsWith("test:", StringComparison.Ordinal))
          .Order(StringComparer.Ordinal)
      );
    Assert.Empty(result.Failures);
    Assert.Equal(
      "game:plank-birch x2, game:stick x1",
      Refund(StructureBreaks.Payment.Survival)
    );
    Assert.Equal(
      "game:plank-birch x2, game:stick x1",
      Refund(StructureBreaks.Payment.Creative)
    );
    Assert.Equal(
      "game:plank-oak x2, game:stick x1",
      Refund(StructureBreaks.Payment.CreativeWithCtrl)
    );
  }

  // Fails when the expected drops are not netted against a built stage's returned stacks: the two
  // planks the second stage gives back are expected again on every break after it.
  [Fact]
  public void A_stage_giving_materials_back_is_expected_to_drop_them_no_more()
  {
    StructureBreaks.Result result = Run(
      Mega("centring")
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.Require("game:plank-oak", 2))
            .Stage(s => s.Returns("game:plank-oak", 2))
        )
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
  }

  #endregion

  private static TestWorld LoadFixture() =>
    new TestWorld().LoadAssets(
      Path.Combine(
        RepoPaths.Root,
        "tests",
        "ExpandedLib.Tests",
        "Harness",
        "Fixtures",
        "BreakFixture"
      )
    );

  private static bool IsFrame(Block block) =>
    block.Code.Path.StartsWith("frame-");

  // Fails when AddOwnDrops reads only the definition drops, or adds them after a behaviour prevented
  // the default: vanilla's HorizontalOrientable drops the north variant of every facing.
  [Fact]
  public void A_block_dropping_its_behaviours_face_breaks_clean_from_every_cell()
  {
    using TestWorld world = LoadFixture();

    StructureBreaks.Result result = StructureBreaks.Run(
      world,
      b => b.Code.Path.StartsWith("turned-")
    );

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal(2 * (1 + TwoCells.Length), result.Breaks);
    Assert.All(
      result.Spawned,
      s =>
        Assert.Equal(
          "breakfixture:turned-north x1",
          Assert.Single(s.Stacks) is var t
            ? $"{t.Collectible.Code} x{t.StackSize}"
            : null
        )
    );
  }

  // Fails when LoadAssets keeps the loader's classes from the world, when the run registers no
  // mechanical power system, or when the fixture's metal plate loses its storeWildCard.
  [Fact]
  public void A_json_megablock_breaks_clean_from_every_cell_at_every_stage()
  {
    using TestWorld world = LoadFixture();

    StructureBreaks.Result result = StructureBreaks.Run(world, IsFrame);

    Assert.True(result.Failures.Count == 0, string.Join("\n", result.Failures));
    Assert.Equal(1, result.Blocks);
    Assert.Equal(2, result.Variants);
    Assert.Equal(2 * ThreeStageBreaks * (1 + TwoCells.Length), result.Breaks);
    Assert.Single(world.Mods.Systems.OfType<MechanicalPowerMod>());
  }

  // Fails when a break's spawns are not recorded, or when the world's drops are not cleared before
  // each break: the complete frame's refund then carries the earlier breaks' stacks.
  [Fact]
  public void Each_break_reports_every_stack_it_spawned()
  {
    using TestWorld world = LoadFixture();

    StructureBreaks.Result result = StructureBreaks.Run(world, IsFrame);

    Assert.Equal(result.Breaks, result.Spawned.Count);
    StructureBreaks.Spawn complete = Assert.Single(
      result.Spawned,
      s =>
        s.Code == "breakfixture:frame-e"
        && s.Stage == 2
        && s.Cell == 1
        && s.Paid == StructureBreaks.Payment.Survival
    );
    Assert.Equal(
      ["breakfixture:frame-e x1", "game:metalplate-iron x2", "game:stick x1"],
      complete
        .Stacks.Select(s => $"{s.Collectible.Code} x{s.StackSize}")
        .Order(StringComparer.Ordinal)
    );
  }

  // Fails when the run skips the blocks no filter names (include null), or when a break that throws
  // is not recorded with its exception.
  [Fact]
  [PlantedDefect(typeof(StructureBreaks), nameof(StructureBreaks.Run))]
  public void A_json_wildcard_ingredient_without_storeWildCard_throws_on_break()
  {
    using TestWorld world = LoadFixture();

    StructureBreaks.Result result = StructureBreaks.Run(world);

    Assert.Equal(3, result.Blocks);
    Assert.Equal(6, result.Variants);
    Assert.Equal(2 * 3 * (1 + TwoCells.Length), result.Failures.Count);
    Assert.All(
      result.Failures,
      f =>
      {
        Assert.StartsWith("breakfixture:unstored-", f);
        Assert.Matches("at stage 2 paid in [a-zA-Z ]+ broken from", f);
        Assert.Contains("threw NullReferenceException", f);
      }
    );
  }

  // Fails when the run registers a mechanical power system over the one the world holds.
  [Fact]
  public void A_run_keeps_the_worlds_own_mechanical_power_system()
  {
    using TestWorld world = LoadFixture();
    var power = new MechanicalPowerMod();
    world.Mods.Register(power);
    power.Start(world.Api);

    StructureBreaks.Run(world, IsFrame);

    Assert.Same(
      power,
      Assert.Single(world.Mods.Systems.OfType<MechanicalPowerMod>())
    );
  }

  // Fails when each run places its first principal at the first site, over the leftovers of the
  // run before.
  [Fact]
  public void A_second_run_on_one_world_stands_clear_of_the_first()
  {
    using TestWorld world = LoadFixture();

    StructureBreaks.Result first = StructureBreaks.Run(
      world,
      b => b.Code.Path == "frame-n"
    );
    StructureBreaks.Result second = StructureBreaks.Run(
      world,
      b => b.Code.Path == "frame-e"
    );

    Assert.True(first.Failures.Count == 0, string.Join("\n", first.Failures));
    Assert.True(second.Failures.Count == 0, string.Join("\n", second.Failures));
    Assert.Equal(ThreeStageBreaks * (1 + TwoCells.Length), second.Breaks);
  }

  // Fails when each break stands its structure at the first site, over what the break before left
  // standing, in place of a site of its own in the variant's world (Site given At every call).
  [Fact]
  public void Each_break_of_a_variant_stands_at_a_site_no_earlier_break_used()
  {
    RecordsPlacement.Placed.Clear();

    StructureBreaks.Result result = Run(
      Mega("leaver", "test-recordsplacement")
    );

    Assert.Equal(1 + TwoCells.Length, result.Breaks);
    BlockPos[] placed = [.. RecordsPlacement.Placed];
    Assert.Equal(1 + result.Breaks, placed.Length);
    Assert.Equal(placed.Length, placed.Distinct().Count());
  }

  // Fails when the cells broken at a stage come from the first site's filler count (the first
  // placement reserves one cell, every later one three) instead of the structure each break stands.
  [Fact]
  public void Every_cell_of_a_structure_that_reserves_more_cells_later_is_broken()
  {
    GrowsFillers.Placements = 0;

    StructureBreaks.Result result = Run(
      ExBlockDef
        .Create("test", "grows")
        .Class("test-growsfillers")
        .FillerOffsets(ThreeCells)
        .EntityClass("test-plain")
        .Construction(c =>
          c.Stage(s => s.Require("game:stick", 1))
            .Stage(s => s.RequireMetalPlate("test", 2))
            .Stage(s => s.Require("game:plank-oak", 3))
        )
    );

    Assert.Empty(result.Failures);
    Assert.Equal(ThreeStageBreaks * (1 + ThreeCells.Length), result.Breaks);
  }

  // Fails when the world keeps an earlier breaker reachable (OwnMade without the hand-over, or
  // BreakOnce without ForgetCalls).
  [Fact]
  public void A_break_leaves_no_earlier_breaker_reachable()
  {
    RecordsBreakers.Earlier.Clear();
    RecordsBreakers.Reachable = 0;
    RecordsBreakers.Checked = 0;

    StructureBreaks.Result result = Run(Mega("leaver", "test-recordsbreakers"));

    Assert.Empty(result.Failures);
    Assert.Equal(TwoCells.Length, RecordsBreakers.Checked);
    Assert.Equal(0, RecordsBreakers.Reachable);
  }

  private static readonly Cuboidf Slab = new(0f, 0f, 0f, 1f, 0.25f, 1f);

  // A cell whose box stands at stage 0 and from stage 2, and at none between; with whole, it stands
  // at every stage.
  private static CellBoxes Gapped(bool whole) =>
    whole
      ? new CellBoxes([Slab])
      : new CellBoxes([Slab, Slab.Clone()])
      {
        CollisionStages = [new StageSpan(0, 1), new StageSpan(2, int.MaxValue)],
      };

  private static ExBlockDef Gapped(
    CellBoxes own,
    CellBoxes first,
    CellBoxes second,
    string code = "gapped"
  ) =>
    ExBlockDef
      .Create("test", code)
      .Class("ExFilledMegastructure")
      .FillerOffsets(
        TwoCells.WithBoxes(
          new Dictionary<(int X, int Y, int Z), CellBoxes>
          {
            [(-1, 0, 0)] = first,
            [(1, 0, 0)] = second,
          }
        )
      )
      .PrincipalCell(own)
      .EntityClass("test-plain")
      .Construction(c =>
        c.Stage(s => s.Require("game:stick", 1))
          .Stage(s => s.RequireMetalPlate("test", 2))
          .Stage(s => s.Require("game:plank-oak", 3))
      );

  // Fails when a stage at which no cell composes a selection box is broken anyway instead of
  // failing, naming the stage.
  [Fact]
  public void A_stage_at_which_no_cell_has_a_selection_box_fails_naming_it()
  {
    StructureBreaks.Result result = Run(
      Gapped(Gapped(false), Gapped(false), Gapped(false))
    );

    string[] failures =
    [
      .. result.Failures.Where(f => f.Contains("no cell with a selection box")),
    ];
    Assert.Equal(3, failures.Length);
    Assert.All(failures, f => Assert.Contains("at stage 1", f));
    Assert.Equal(failures.Length, result.Failures.Count);
  }

  // Fails when a cell with no selection box at the stage is broken from, which a player cannot do.
  [Fact]
  public void A_cell_with_no_selection_box_at_the_stage_is_not_broken_from()
  {
    StructureBreaks.Result result = Run(
      Gapped(Gapped(true), Gapped(true), Gapped(false))
    );

    Assert.Empty(result.Failures);
    int skipped = 3;
    Assert.Equal(
      ThreeStageBreaks * (1 + TwoCells.Length) - skipped,
      result.Breaks
    );
  }

  // Fails when a principal-only run skips a break because the principal has no selection box at the
  // stage, instead of breaking from a cell that has one.
  [Fact]
  public void A_principal_only_run_breaks_from_a_filler_when_the_principal_does_not_select()
  {
    ExBlockDef late = Gapped(
        new CellBoxes([Slab], [Slab.Clone()])
        {
          SelectionStages = [new StageSpan(1, int.MaxValue)],
        },
        Gapped(true),
        Gapped(true)
      )
      .VariantGroup("side", "n", "e");

    StructureBreaks.Result result = Sampled(BreakSample.Reduced, late);

    Assert.Empty(result.Failures);
    int?[] stages =
    [
      .. result
        .Spawned.Where(s => s.Code.EndsWith("-e"))
        .Select(s => s.Stage)
        .Order(),
    ];
    Assert.Equal([0, 2], stages);
  }

  private sealed class GrowsFillers : BlockFilledMegastructure
  {
    public static int Placements;

    protected override System.Collections.Generic.List<FillerCell> ReservedCells(
      IWorldAccessor world,
      BlockPos pos
    ) => [.. base.ReservedCells(world, pos).Take(Placements <= 1 ? 1 : 3)];

    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack? byItemStack = null
    )
    {
      Placements++;
      base.OnBlockPlaced(world, blockPos, byItemStack);
    }
  }

  private sealed class RecordsBreakers : BlockFilledMegastructure
  {
    public static readonly System.Collections.Generic.List<WeakReference> Earlier =
    [];
    public static int Checked;
    public static int Reachable;

    public override void OnBlockBroken(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    )
    {
      GC.Collect();
      GC.WaitForPendingFinalizers();
      GC.Collect();
      if (Earlier.Count > 0)
        Checked++;
      Reachable += Earlier.Count(e => e.IsAlive);
      Earlier.Add(new WeakReference(byPlayer));
      base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
    }
  }

  private sealed class RecordsPlacement : LeavesFillers
  {
    public static readonly System.Collections.Concurrent.ConcurrentBag<BlockPos> Placed =
    [];

    public override void OnBlockPlaced(
      IWorldAccessor world,
      BlockPos blockPos,
      ItemStack? byItemStack = null
    )
    {
      Placed.Add(blockPos.Copy());
      base.OnBlockPlaced(world, blockPos, byItemStack);
    }
  }

  private class LeavesFillers : BlockFilledMegastructure
  {
    public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) { }
  }

  private sealed class ThrowsOnBreak : BlockFilledMegastructure
  {
    public override void OnBlockBroken(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    ) => throw new InvalidOperationException("fixture");
  }

  private sealed class DropsNothing : BlockFilledMegastructure
  {
    public override ItemStack[] GetDrops(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      float dropQuantityMultiplier = 1f
    ) => [];
  }

  private sealed class PlainBe : BlockEntity { }

  private sealed class AddsAStick(Block block) : BlockBehavior(block)
  {
    public override ItemStack[] GetDrops(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      ref float dropQuantityMultiplier,
      ref EnumHandling handling
    ) => [new ItemStack(world.GetItem(new AssetLocation("game:stick")))];
  }

  private sealed class OnlyAFlint(Block block) : BlockBehavior(block)
  {
    public override ItemStack[] GetDrops(
      IWorldAccessor world,
      BlockPos pos,
      IPlayer byPlayer,
      ref float dropQuantityMultiplier,
      ref EnumHandling handling
    )
    {
      handling = EnumHandling.PreventSubsequent;
      return [new ItemStack(world.GetItem(new AssetLocation("game:flint")))];
    }
  }

  private sealed class TakesAnyMetal(BlockEntity be)
    : ExRightClickConstructable(be)
  {
    public override void Initialize(ICoreAPI api, JsonObject properties)
    {
      base.Initialize(api, properties);
      OnAttemptConstruct = null;
    }
  }
}
#endif
