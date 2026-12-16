#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The expansion of a product into its bill, over fake edges under a <c>t:</c> domain.</summary>
[Collection("WorldState")]
public class BillExpandTests : IDisposable
{
  private readonly TestWorld _world = new();

  public BillExpandTests() => BillSources.ResetForWorld();

  public void Dispose() => BillSources.ResetForWorld();

  private sealed class Fake(params BillEdge[] edges) : IBillSource
  {
    public IEnumerable<BillEdge> Edges(IWorldAccessor world) => edges;
  }

  private sealed class FakeMelt : IBillMelt
  {
    public readonly List<double> Asked = [];
    public readonly List<double[]> Poured = [];

    public BillMeltResult Melt(
      IWorldAccessor world,
      string moltenCode,
      double units,
      IReadOnlyList<double> pours
    )
    {
      Asked.Add(units);
      Poured.Add([.. pours]);
      return new BillMeltResult(
        [
          new BillLine(
            BillDepartment.Cupola,
            BillLineKind.Work,
            moltenCode,
            units,
            "cupola"
          ),
        ],
        [new BillInput("game:coke", 3)]
      );
    }
  }

  private static BillEdge Edge(
    string output,
    int yield,
    BillInput[] inputs,
    BillDepartment department = BillDepartment.Bench,
    BillInput[]? byproducts = null
  ) =>
    new(output, yield, department, inputs, byproducts ?? [], "t:bench", "fake");

  private static BillInput Take(string code, double quantity) =>
    new(code, quantity);

  private IReadOnlyList<BillLine> Expand(
    string code,
    int count,
    params BillEdge[] edges
  )
  {
    BillSources.Register("t:fake", new Fake(edges));
    return Bill.Expand(_world.World, code, count);
  }

  // Fails when each parent rounds its need up before the needs are summed: 3 and 5 of a bolt that
  // comes 4 to a craft read 3 crafts, not 2.
  [Fact]
  public void Needs_from_two_parents_are_summed_before_rounding()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:p1", 1), Take("t:p2", 1)]),
      Edge("t:p1", 1, [Take("t:bolt", 3)]),
      Edge("t:p2", 1, [Take("t:bolt", 5)]),
      Edge("t:bolt", 4, [Take("game:ingot-iron", 1)])
    );

    BillLine bolt = Assert.Single(
      bill,
      l => l.Kind == BillLineKind.Work && l.Code == "t:bolt"
    );
    Assert.Equal(2, bolt.Count);
    Assert.DoesNotContain(
      bill,
      l => l.Kind == BillLineKind.Leftover && l.Code == "t:bolt"
    );
    Assert.Equal(
      2,
      Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
    );
  }

  // Fails when the work line is built without the edge's description: 4 needed of 3 to a pour read
  // 2 crafts and no notes.
  [Fact]
  public void A_work_line_carries_the_edges_notes_for_its_crafts()
  {
    BillEdge edge = Edge("t:cast", 3, [Take("game:ingot-iron", 1)]) with
    {
      Describe = crafts => [new BillNote("t:pours", [crafts, 3])],
    };

    IReadOnlyList<BillLine> bill = Expand("t:cast", 4, edge);

    BillLine cast = Assert.Single(bill, l => l.Kind == BillLineKind.Work);
    BillNote note = Assert.Single(cast.Notes!);
    Assert.Equal("t:pours", note.Key);
    Assert.Equal([2d, 3d], note.Figures);
  }

  // Fails when a leftover is not credited: 3 crafts of 2 for a need of 5 leave 1.
  [Fact]
  public void A_batch_of_whole_crafts_leaves_its_surplus()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:bolt",
      5,
      Edge("t:bolt", 2, [Take("game:ingot-iron", 1)])
    );

    Assert.Equal(
      3,
      Assert.Single(bill, l => l.Kind == BillLineKind.Work).Count
    );
    Assert.Equal(
      1,
      Assert.Single(bill, l => l.Kind == BillLineKind.Leftover).Count
    );
    Assert.Equal(
      3,
      Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
    );
  }

  // Fails when a kept input is counted for each craft: ten crafts read one tool.
  [Fact]
  public void A_kept_input_is_listed_once_whatever_the_batch()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:thing",
      10,
      Edge(
        "t:thing",
        1,
        [Take("game:ingot-iron", 1), new BillInput("t:tool", 1, BillUse.Kept)]
      )
    );

    BillLine kept = Assert.Single(bill, l => l.Kind == BillLineKind.Kept);
    Assert.Equal(
      ("t:tool", 1, BillDepartment.Kept),
      (kept.Code, kept.Count, kept.Department)
    );
    Assert.Equal(
      10,
      Assert.Single(bill, l => l.Kind == BillLineKind.Work).Count
    );
  }

  [Fact]
  public void A_game_code_is_a_store_leaf()
  {
    IReadOnlyList<BillLine> bill = Expand("game:plank-oak", 4);

    BillLine line = Assert.Single(bill);
    Assert.Equal(
      (BillLineKind.Store, "game:plank-oak", 4d, BillDepartment.Stores),
      (line.Kind, line.Code, line.Count, line.Department)
    );
  }

  [Fact]
  public void A_code_with_no_edge_reads_no_route()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:lost", 2)])
    );

    BillLine line = Assert.Single(bill, l => l.Kind == BillLineKind.NoRoute);
    Assert.Equal(("t:lost", 2d), (line.Code, line.Count));
  }

  [Fact]
  public void A_made_by_declaration_reads_made_by()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:burden", 5)]),
      Edge("t:burden", 1, [], BillDepartment.Stores) with
      {
        Station = "t:bedding",
      }
    );

    BillLine line = Assert.Single(bill, l => l.Kind == BillLineKind.MadeBy);
    Assert.Equal(
      ("t:burden", 5d, "t:bedding"),
      (line.Code, line.Count, line.Text)
    );
  }

  // Fails when a code met again on its own path is expanded again or drops out: a needs b needs a.
  [Fact]
  public void A_cycle_ends_and_marks_the_second_meeting_no_route()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:a",
      1,
      Edge("t:a", 1, [Take("t:b", 1)]),
      Edge("t:b", 1, [Take("t:a", 1)])
    );

    Assert.Equal(
      ["t:a", "t:b"],
      bill.Where(l => l.Kind == BillLineKind.Work).Select(l => l.Code).Order()
    );
    Assert.Equal(
      "t:a",
      Assert.Single(bill, l => l.Kind == BillLineKind.NoRoute).Code
    );
  }

  // Fails when a zero yield divides or a zero input is listed.
  [Fact]
  public void A_zero_yield_reads_as_one_and_a_zero_input_is_skipped()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:thing",
      3,
      Edge(
        "t:thing",
        0,
        [Take("game:ingot-iron", 1), Take("game:ingot-tin", 0)]
      )
    );

    Assert.Equal(
      3,
      Assert.Single(bill, l => l.Kind == BillLineKind.Work).Count
    );
    Assert.DoesNotContain(bill, l => l.Code == "game:ingot-tin");
    Assert.DoesNotContain(bill, l => l.Kind == BillLineKind.Leftover);
  }

  // Fails when each Foundry line calls the melt for its own units: 100 and 150 read one call of 250.
  [Fact]
  public void A_molten_need_goes_once_to_its_melt_with_the_summed_units()
  {
    var melt = new FakeMelt();
    BillSources.RegisterMelt("t:molten", melt);

    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:c1", 1), Take("t:c2", 1)]),
      Edge("t:c1", 1, [Take("t:molten", 100)], BillDepartment.Foundry),
      Edge("t:c2", 1, [Take("t:molten", 150)], BillDepartment.Foundry)
    );

    Assert.Equal([250d], melt.Asked);
    Assert.Equal(3, Assert.Single(bill, l => l.Code == "game:coke").Count);
    Assert.Single(bill, l => l.Department == BillDepartment.Cupola);
  }

  // Fails when the melt is told the summed units in place of each edge's own pour: 100 and 150 read
  // one pour of 250.
  [Fact]
  public void A_melt_is_told_the_pour_of_each_edge_beside_the_sum()
  {
    var melt = new FakeMelt();
    BillSources.RegisterMelt("t:molten", melt);

    Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:c1", 1), Take("t:c2", 1)]),
      Edge("t:c1", 1, [Take("t:molten", 100)], BillDepartment.Foundry),
      Edge("t:c2", 1, [Take("t:molten", 150)], BillDepartment.Foundry)
    );

    Assert.Equal([100d, 150d], Assert.Single(melt.Poured).Order());
  }

  // Fails when an edge that undoes another is tried first: a block split back into plates, listed
  // before the plates' smithing, reads the block as made of itself and the plates as no route.
  [Fact]
  public void A_reversal_edge_listed_first_does_not_make_its_own_source_no_route()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:block",
      1,
      Edge("t:plate", 4, [Take("t:block", 1)]),
      Edge("t:plate", 1, [Take("game:ingot-iron", 1)]),
      Edge("t:block", 1, [Take("t:plate", 4)])
    );

    Assert.DoesNotContain(bill, l => l.Kind == BillLineKind.NoRoute);
    Assert.Equal(
      4,
      Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
    );
  }

  // Fails when a stage-built block's edge is moved behind the shallower frame recipe of the same
  // block: the bill reads the frame alone and not the stage's plates.
  [Fact]
  public void A_stage_built_block_keeps_its_stages_before_its_shallower_frame_recipe()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:wheel",
      1,
      Edge("t:wheel", 1, [Take("t:part", 1)], BillDepartment.Erecting),
      Edge("t:wheel", 1, [Take("game:brick", 6)]),
      Edge("t:part", 1, [Take("game:ingot-iron", 1)])
    );

    Assert.Contains(
      bill,
      l =>
        l.Kind == BillLineKind.Work
        && l.Code == "t:wheel"
        && l.Department == BillDepartment.Erecting
    );
    Assert.Contains(bill, l => l.Code == "game:ingot-iron");
    Assert.DoesNotContain(bill, l => l.Code == "game:brick");
  }

  // Fails when a declared product shadows the melt registered for its code: the molten code reads
  // as made by its furnace and the melt is never asked.
  [Fact]
  public void A_melt_answers_for_a_code_a_machine_also_declares()
  {
    var melt = new FakeMelt();
    BillSources.RegisterMelt("t:molten", melt);
    BillEdge declared = Edge(
      "t:molten",
      1,
      [new BillInput("t:furnace", 1, BillUse.Kept)],
      BillDepartment.Stores
    );

    IReadOnlyList<BillLine> bill = Expand(
      "t:cast",
      1,
      Edge("t:cast", 1, [Take("t:molten", 100)], BillDepartment.Foundry),
      declared
    );

    Assert.Equal([100d], melt.Asked);
    Assert.DoesNotContain(bill, l => l.Kind == BillLineKind.MadeBy);
  }

  // Fails when the wildcard's loaded matches that are all leaves are expanded or dropped.
  [Fact]
  public void A_wildcard_of_leaves_is_one_any_line()
  {
    _world.RegisterItem("game:plank-oak");
    _world.RegisterItem("game:plank-pine");

    IReadOnlyList<BillLine> bill = Expand(
      "t:thing",
      2,
      Edge("t:thing", 1, [Take("game:plank-*", 2)])
    );

    BillLine line = Assert.Single(bill, l => l.Kind == BillLineKind.Any);
    Assert.Equal(("game:plank-*", 4d), (line.Code, line.Count));
  }
}
#endif
