#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;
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
    Assert.Single(bill, l => l.Code == "t:bolt");
    Assert.Equal(
      2,
      Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
    );
  }

  // Fails when a wildcard takes the first part loaded though a melt goes into it two levels down and
  // another needs none, or takes none when each needs a melt.
  [Fact]
  public void A_wildcard_takes_the_first_part_that_needs_no_melt()
  {
    foreach (string code in new[] { "t:pipe-cast", "t:pipe-riveted" })
      _world.RegisterItem(code);
    BillSources.RegisterMelt("t:molten", new FakeMelt());
    BillEdge head = Edge("t:head", 1, [Take("t:@(pipe-(cast|riveted))", 2)]);
    BillEdge cast = Edge("t:pipe-cast", 1, [Take("t:casting", 1)]);
    BillEdge casting = Edge("t:casting", 1, [Take("t:molten", 100)]);

    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      head,
      cast,
      casting,
      Edge("t:pipe-riveted", 1, [Take("game:plate-iron", 1)])
    );

    Assert.Equal(2, Assert.Single(bill, l => l.Code == "t:pipe-riveted").Count);
    Assert.DoesNotContain(bill, l => l.Code == "t:pipe-cast");

    Assert.Contains(
      Expand(
        "t:head",
        1,
        head,
        cast,
        casting,
        Edge("t:pipe-riveted", 1, [Take("t:molten", 1)])
      ),
      l => l.Code == "t:pipe-cast"
    );
  }

  private string[] Stations(string code, params BillEdge[] edges)
  {
    BillSources.Register("t:fake", new Fake(edges));
    return [.. Bill.Routes(_world.World, code).Select(e => e.Station)];
  }

  // Fails when ways are ranked by what they take alone, not by their station and tools too, when two codes made
  // of each other count as made without a melt, or when ways that need a melt alike change places.
  [Fact]
  public void A_way_whose_station_or_tool_needs_a_melt_comes_after_one_that_needs_none()
  {
    BillSources.RegisterMelt("t:molten", new FakeMelt());
    BillInput iron = Take("game:ingot-iron", 1);
    BillEdge Band(string station, params BillInput[] more) =>
      Edge("t:band", 1, [iron, .. more]) with
      {
        Station = station,
      };
    BillEdge[] edges =
    [
      Band("horn"),
      Band("t:cutter", new BillInput("t:die-*", 1, BillUse.Kept)),
      Band("t:looped"),
      Band("t:late", Take("t:molten", 5)),
      Band("anvil"),
      Band("t:vice"),
      Edge("t:castanvil", 1, [Take("t:molten", 100)]),
      Edge("t:cutter", 1, [iron]),
      Edge("t:die-cast", 1, [Take("t:molten", 1)]),
      Edge("t:looped", 1, [Take("t:loop", 1)]),
      Edge("t:loop", 1, [Take("t:looped", 1)]),
      Edge("t:late", 1, [iron]),
      Edge("t:vice", 1, [iron]),
    ];
    _world.RegisterItem("t:die-cast");

    Assert.Equal(
      ["horn", "anvil", "t:vice", "t:cutter", "t:looped", "t:late"],
      Stations("t:band", edges)
    );

    BillSources.RegisterStation("horn", "t:castanvil");

    Assert.Equal(
      ["anvil", "t:vice", "horn", "t:cutter", "t:looped", "t:late"],
      [.. Bill.Routes(_world.World, "t:band").Select(e => e.Station)]
    );
  }

  // Fails when a declaration with no inputs, which says nothing of its machine, makes a code early or passes
  // the work that makes it, or a code only declared is never early.
  [Fact]
  public void A_declared_product_ranks_after_the_work_and_is_early_only_alone()
  {
    foreach (string code in new[] { "t:a-turned", "t:a-filed" })
      _world.RegisterItem(code);
    BillSources.RegisterMelt("t:molten", new FakeMelt());
    BillEdge Declared(string code) =>
      Edge(code, 1, [], BillDepartment.Stores) with
      {
        Station = "the lathe",
      };
    BillEdge[] edges =
    [
      Edge("t:a-turned", 1, [Take("t:molten", 1)]),
      Declared("t:a-turned"),
      Declared("t:a-filed"),
      Edge("t:head", 1, [Take("t:a-*", 1)]),
    ];

    Assert.Equal(["t:bench", "the lathe"], Stations("t:a-turned", edges));
    Assert.Contains(
      Expand("t:head", 1, edges),
      l => l.Kind == BillLineKind.MadeBy && l.Code == "t:a-filed"
    );
  }

  // Fails when a wildcard of parts made alike asks for the brick of the first, or its work line loses
  // the first's name, or a head's own brick is widened.
  [Fact]
  public void A_wildcard_of_parts_made_alike_takes_the_stores_of_any()
  {
    foreach (string code in new[] { "t:pipe-tan", "t:pipe-red", "t:pipe-odd" })
      _world.RegisterItem(code);
    BillEdge[] edges =
    [
      Edge("t:head", 1, [Take("t:pipe-*", 2)]),
      Edge("t:pipe-tan", 1, [Take("game:brick-tan", 3)]),
      Edge("t:pipe-red", 1, [Take("game:brick-red", 3)]),
      Edge("t:pipe-odd", 1, [Take("game:brick-odd", 4)]),
    ];

    IReadOnlyList<BillLine> bill = Expand("t:head", 1, edges);

    Assert.Equal(
      ["t:head", "t:pipe-tan"],
      bill.Where(l => l.Kind == BillLineKind.Work).Select(l => l.Code)
    );
    BillLine any = Assert.Single(bill, l => l.Kind == BillLineKind.Any);
    Assert.Equal(
      ("@(game:brick-red|game:brick-tan)", 6d),
      (any.Code, any.Count)
    );
    Assert.Contains(
      Expand("t:pipe-tan", 1, edges),
      l => l.Kind == BillLineKind.Store && l.Code == "game:brick-tan"
    );
    Assert.DoesNotContain(
      Bill.Expand(
        _world.World,
        [new BillHead("t:head", 1), new BillHead("t:pipe-tan", 1)]
      ),
      l => l.Kind == BillLineKind.Any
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

  // Fails when a batch's surplus is listed as a line, or the work line loses the need it was rounded from: 3
  // crafts of 2 for a need of 5 make 6 and list nothing else.
  [Fact]
  public void A_batch_of_whole_crafts_lists_no_surplus_and_keeps_its_need()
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
    Assert.DoesNotContain(
      bill,
      l => l.Code == "t:bolt" && l.Kind != BillLineKind.Work
    );
    BillLine work = Assert.Single(bill, l => l.Kind == BillLineKind.Work);
    Assert.Equal(6, work.Pieces);
    Assert.Equal(5, work.Needed);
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

  // Fails when Craft records no link for a child: the bolt reads no parents, or only the last one.
  [Fact]
  public void A_line_knows_the_lines_it_is_for_with_what_each_adds()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:p1", 1), Take("t:p2", 1)]),
      Edge("t:p1", 1, [Take("t:bolt", 3)]),
      Edge("t:p2", 1, [Take("t:bolt", 5)]),
      Edge("t:bolt", 4, [Take("game:ingot-iron", 1)])
    );

    BillLine bolt = Assert.Single(bill, l => l.Code == "t:bolt");
    Assert.Equal(
      [("t:p1", 3d), ("t:p2", 5d)],
      bolt.For!.Select(f => (f.Code, f.Count)).Order()
    );
    Assert.All(
      bolt.For!,
      f =>
        Assert.Equal(
          (BillDepartment.Bench, BillLineKind.Work),
          (f.Department, f.Kind)
        )
    );
    BillLine iron = Assert.Single(bill, l => l.Code == "game:ingot-iron");
    Assert.Equal([("t:bolt", 2d)], iron.For!.Select(f => (f.Code, f.Count)));
    Assert.Null(Assert.Single(bill, l => l.Code == "t:head").For);
  }

  private static BillEdge Keyed(
    string output,
    string diagram,
    bool consume = false
  ) =>
    new(
      output,
      1,
      BillDepartment.Bench,
      [
        new BillInput("game:ingot-iron", 2),
        new BillInput(diagram, 1, consume ? BillUse.Consumed : BillUse.Kept),
      ],
      [],
      "t:bench",
      "grid",
      Grid: new GridRecipe
      {
        Attributes = new JsonObject(
          new JObject { ["diagram"] = diagram, ["consumeDiagram"] = consume }
        ),
      }
    );

  private static (string Code, string[] For)[] Kept(
    IReadOnlyList<BillLine> bill
  ) =>
    [
      .. bill.Where(l => l.Kind == BillLineKind.Kept)
        .Select(l =>
          (l.Code, (string[])[.. l.For!.Select(f => f.Code).Order()])
        ),
    ];

  // Fails when a recipe two diagrams make lists the first of them though other work keeps the second, met before
  // it or after (mutant: SettleDiagrams asks neither kept nor nodes).
  [Theory]
  [InlineData("t:part", "t:hat")]
  [InlineData("t:hat", "t:part")]
  public void A_part_of_two_diagrams_keeps_the_one_other_work_needs(
    string first,
    string second
  )
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take(first, 1), Take(second, 1)]),
      Keyed("t:part", "t:blast"),
      Keyed("t:part", "t:cupola"),
      Keyed("t:hat", "t:cupola")
    );

    (string code, string[] users) = Assert.Single(Kept(bill));
    Assert.Equal("t:cupola", code);
    Assert.Equal(["t:hat", "t:part"], users);
  }

  // Fails when a recipe two diagrams make lists both, or not the first where nothing else needs either.
  [Fact]
  public void A_part_of_two_diagrams_alone_keeps_the_first()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:part",
      1,
      Keyed("t:part", "t:blast"),
      Keyed("t:part", "t:cupola")
    );

    Assert.Equal("t:blast", Assert.Single(Kept(bill)).Code);
  }

  // Fails when a diagram ordered in the same bill is passed over (mutant: SettleDiagrams without its nodes test).
  [Fact]
  public void A_part_of_two_diagrams_keeps_the_one_ordered_with_it()
  {
    BillSources.Register(
      "t:fake",
      new Fake(
        Keyed("t:part", "t:blast"),
        Keyed("t:part", "t:cupola"),
        Edge("t:cupola", 1, [Take("game:paper", 1)])
      )
    );

    IReadOnlyList<BillLine> bill = Bill.Expand(
      _world.World,
      [new BillHead("t:part", 1), new BillHead("t:cupola", 1)]
    );

    Assert.Equal("t:cupola", Assert.Single(Kept(bill)).Code);
  }

  // Fails when two parts that share one of their diagrams are listed with a diagram each (mutant: the first
  // diagram taken in place of the one most open lines take).
  [Fact]
  public void Two_parts_keep_the_one_diagram_they_share()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:part", 1), Take("t:plug", 1)]),
      Keyed("t:part", "t:blast"),
      Keyed("t:part", "t:cupola"),
      Keyed("t:plug", "t:cupola"),
      Keyed("t:plug", "t:kiln")
    );

    Assert.Equal("t:cupola", Assert.Single(Kept(bill)).Code);
  }

  // Fails when a part whose diagram other work keeps settles after the parts it shares none with: the first
  // then counts it and takes t:blast, a third diagram (mutant: SettleDiagrams' search asks nodes alone).
  [Fact]
  public void A_part_settled_by_other_work_does_not_weigh_on_the_rest()
  {
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge(
        "t:head",
        1,
        [
          Take("t:part", 1),
          Take("t:plug", 1),
          Take("t:cap", 1),
          Take("t:hat", 1),
        ]
      ),
      Keyed("t:part", "t:blast"),
      Keyed("t:part", "t:cupola"),
      Keyed("t:plug", "t:blast"),
      Keyed("t:plug", "t:kiln"),
      Keyed("t:cap", "t:cupola"),
      Keyed("t:cap", "t:crane"),
      Keyed("t:hat", "t:kiln")
    );

    Assert.Equal(
      ["t:cupola", "t:kiln"],
      Kept(bill).Select(k => k.Code).Order()
    );
  }

  // Fails when a kept input is linked to the first craft that uses it alone.
  [Fact]
  public void A_kept_line_is_for_every_line_that_uses_it()
  {
    BillInput tool = new("t:tool", 1, BillUse.Kept);
    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:a", 1), Take("t:b", 2)]),
      Edge("t:a", 1, [Take("game:ingot-iron", 1), tool]),
      Edge("t:b", 1, [Take("game:ingot-iron", 1), tool])
    );

    BillLine kept = Assert.Single(bill, l => l.Kind == BillLineKind.Kept);
    Assert.Equal(
      [("t:a", 1d), ("t:b", 2d)],
      kept.For!.Select(f => (f.Code, f.Count)).Order()
    );
  }

  // Fails when the melt's lines and the leaves it takes carry no links: the pour reads for nothing.
  [Fact]
  public void A_melt_is_for_the_lines_that_pour_it_and_its_leaves_for_the_melt()
  {
    BillSources.RegisterMelt("t:molten", new FakeMelt());

    IReadOnlyList<BillLine> bill = Expand(
      "t:head",
      1,
      Edge("t:head", 1, [Take("t:c1", 1), Take("t:c2", 1)]),
      Edge("t:c1", 1, [Take("t:molten", 100)], BillDepartment.Foundry),
      Edge("t:c2", 1, [Take("t:molten", 150)], BillDepartment.Foundry)
    );

    BillLine cupola = Assert.Single(
      bill,
      l => l.Department == BillDepartment.Cupola
    );
    Assert.Equal(
      [("t:c1", 100d, 1d), ("t:c2", 150d, 1d)],
      cupola.For!.Select(f => (f.Code, f.Count, f.Crafts)).Order()
    );
    BillFor coke = Assert.Single(
      Assert.Single(bill, l => l.Code == "game:coke").For!
    );
    Assert.Equal(
      (BillDepartment.Cupola, BillLineKind.Work, "t:molten", 3d),
      (coke.Department, coke.Kind, coke.Code, coke.Count)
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
    Assert.DoesNotContain(bill, l => l.Kind == BillLineKind.Byproduct);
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

  private IReadOnlyList<BillLine> ExpandHeads(
    BillHead[] heads,
    params BillEdge[] edges
  )
  {
    BillSources.Register("t:fake", new Fake(edges));
    return Bill.Expand(_world.World, heads);
  }

  // Fails when each head is expanded alone and the bills joined: the two bolts of 4 to a craft
  // read 2 crafts, not 1.
  [Fact]
  public void Two_heads_needing_one_part_make_one_batch()
  {
    IReadOnlyList<BillLine> bill = ExpandHeads(
      [new BillHead("t:a", 1), new BillHead("t:b", 1)],
      Edge("t:a", 1, [Take("t:bolt", 1)]),
      Edge("t:b", 1, [Take("t:bolt", 1)]),
      Edge("t:bolt", 4, [Take("game:ingot-iron", 1)])
    );

    Assert.Equal(
      1,
      Assert
        .Single(bill, l => l.Kind == BillLineKind.Work && l.Code == "t:bolt")
        .Count
    );
    Assert.Equal(
      2,
      Assert
        .Single(bill, l => l.Kind == BillLineKind.Work && l.Code == "t:a")
        .Count
        + Assert
          .Single(bill, l => l.Kind == BillLineKind.Work && l.Code == "t:b")
          .Count
    );
  }

  // Fails when every head is queued at once whatever its parents: the bolt, a head and also a part
  // of the other head, is crafted for its own 5 before the other head adds its 3.
  [Fact]
  public void A_head_that_is_also_a_part_is_summed_with_its_parent()
  {
    IReadOnlyList<BillLine> bill = ExpandHeads(
      [new BillHead("t:head", 1), new BillHead("t:bolt", 5)],
      Edge("t:head", 1, [Take("t:bolt", 3)]),
      Edge("t:bolt", 1, [Take("game:ingot-iron", 1)])
    );

    Assert.Equal(
      8,
      Assert
        .Single(bill, l => l.Kind == BillLineKind.Work && l.Code == "t:bolt")
        .Count
    );
    Assert.Equal(
      8,
      Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
    );
  }

  [Fact]
  public void No_heads_make_an_empty_bill()
  {
    Assert.Empty(ExpandHeads([]));
    Assert.Empty(ExpandHeads([new BillHead("t:a", 0)]));
  }

  private static BillEdge[] TwoWays(string output) =>
    [
      Edge(output, 1, [Take("game:ingot-iron", 1)]),
      Edge(output, 1, [Take("game:ingot-copper", 1)]),
    ];

  // Fails when the chosen way is ignored, or is not applied to the code where it is a part of another head.
  [Fact]
  public void A_chosen_way_makes_that_code_everywhere_in_the_bill()
  {
    BillEdge[] edges =
    [
      Edge("t:head", 1, [Take("t:part", 2)]),
      .. TwoWays("t:part"),
    ];

    IReadOnlyList<BillLine> first = ExpandHeads(
      [new BillHead("t:head", 1)],
      edges
    );
    IReadOnlyList<BillLine> second = Bill.Expand(
      _world.World,
      [new BillHead("t:head", 1), new BillHead("t:part", 1)],
      [new BillChoice("t:part", "t:bench|game:ingot-copper")]
    );

    Assert.Contains(first, l => l.Code == "game:ingot-iron" && l.Count == 2);
    Assert.DoesNotContain(first, l => l.Code == "game:ingot-copper");
    Assert.Contains(second, l => l.Code == "game:ingot-copper" && l.Count == 3);
    Assert.DoesNotContain(second, l => l.Code == "game:ingot-iron");
  }

  // Fails when a choice of a way that is gone, or of an item the pattern does not pass, is taken or throws.
  [Fact]
  public void A_choice_the_world_does_not_offer_reads_as_the_default()
  {
    foreach (string code in new[] { "t:pipe-cast", "t:pipe-riveted", "t:rod" })
      _world.RegisterItem(code);
    BillSources.Register(
      "t:fake",
      new Fake([
        Edge("t:head", 1, [Take("t:pipe-*", 1), Take("t:part", 1)]),
        Edge("t:pipe-cast", 1, [Take("game:clay", 1)]),
        Edge(
          "t:pipe-riveted",
          1,
          [Take("game:plate", 1), Take("game:nail", 1)]
        ),
        Edge("t:rod", 1, [Take("game:stick", 1)]),
        .. TwoWays("t:part"),
      ])
    );

    IReadOnlyList<BillLine> Expanded(params BillChoice[] choices) =>
      Bill.Expand(_world.World, [new BillHead("t:head", 1)], choices);

    Assert.Equal(
      Expanded().Select(l => (l.Code, l.Count)),
      Expanded(
          new BillChoice("t:part", "t:lathe|game:ingot-copper"),
          new BillChoice("t:pipe-*", "t:rod")
        )
        .Select(l => (l.Code, l.Count))
    );
  }

  // Fails when a pattern takes its default whatever is chosen, or only the head's own inputs ask the choices: the
  // pattern here is two levels down.
  [Fact]
  public void A_chosen_item_answers_its_pattern_at_every_depth()
  {
    _world.RegisterItem("t:pipe-cast");
    _world.RegisterItem("t:pipe-riveted");
    BillSources.Register(
      "t:fake",
      new Fake(
        Edge("t:head", 1, [Take("t:frame", 1), Take("t:pipe-*", 1)]),
        Edge("t:frame", 1, [Take("t:wall", 1)]),
        Edge("t:wall", 1, [Take("t:pipe-*", 2)]),
        Edge("t:pipe-cast", 1, [Take("game:clay", 1)]),
        Edge("t:pipe-riveted", 1, [Take("game:plate", 1), Take("game:nail", 1)])
      )
    );

    BillLine Pipe(params BillChoice[] choices) =>
      Assert.Single(
        Bill.Expand(_world.World, [new BillHead("t:head", 1)], choices),
        l => l.Code.StartsWith("t:pipe")
      );

    Assert.Equal(
      ["t:pipe-cast", "t:pipe-riveted"],
      Bill.Items(_world.World, "t:pipe-*")
    );
    Assert.Equal(("t:pipe-cast", 3d), (Pipe().Code, Pipe().Count));
    BillLine riveted = Pipe(new BillChoice("t:pipe-*", "t:pipe-riveted"));
    Assert.Equal(("t:pipe-riveted", 3d), (riveted.Code, riveted.Count));
    Assert.Equal(["t:pipe-*"], riveted.Accepts);
  }

  // Fails when a built head standing in another's structure is added to it, when the surplus over what stands
  // there is dropped, or when a loose part of the structure is covered too.
  [Theory]
  [InlineData(1, 1, 1)]
  [InlineData(1, 3, 3)]
  [InlineData(2, 1, 2)]
  public void A_built_head_in_another_heads_structure_counts_once(
    int hearths,
    int tops,
    int made
  )
  {
    IReadOnlyList<BillLine> bill = ExpandHeads(
      [
        new BillHead("t:top", tops),
        new BillHead("t:hearth", hearths),
        new BillHead("t:bolt", 5),
      ],
      Edge(
        "t:hearth",
        1,
        [Take("t:top", 1), Take("t:bolt", 2)],
        BillDepartment.Erecting
      ),
      Edge("t:top", 1, [Take("game:brick", 10)], BillDepartment.Erecting),
      Edge("t:bolt", 1, [Take("game:ingot-iron", 1)])
    );

    double Count(string code) => Assert.Single(bill, l => l.Code == code).Count;
    Assert.Equal(
      (made, made * 10, 5 + hearths * 2),
      (Count("t:top"), Count("game:brick"), Count("t:bolt"))
    );
  }

  // Fails when a block of a structure's own cell is added to the ordered one again, or a stack of the same code
  // the parent consumes is covered as that block is.
  [Theory]
  [InlineData(true, 1)]
  [InlineData(false, 2)]
  public void A_placed_cell_covers_the_head_of_its_code_and_a_consumed_stack_does_not(
    bool placed,
    int made
  )
  {
    IReadOnlyList<BillLine> bill = ExpandHeads(
      [new BillHead("t:hearth", 1), new BillHead("t:top", 1)],
      Edge(
        "t:hearth",
        1,
        [new BillInput("t:top", 1, Placed: placed)],
        BillDepartment.Erecting
      ),
      Edge("t:top", 1, [Take("game:ingot-iron", 3)])
    );

    Assert.Equal(
      (made, made * 3),
      (
        Assert.Single(bill, l => l.Code == "t:top").Count,
        Assert.Single(bill, l => l.Code == "game:ingot-iron").Count
      )
    );
  }

  // Fails when an ordered code a placed pattern passes is built beside the one the pattern would resolve to, or
  // a code the pattern does not pass fills it.
  [Fact]
  public void A_placed_pattern_is_filled_by_the_ordered_code_it_passes()
  {
    foreach (string code in new[] { "t:top-a", "t:top-b", "t:other" })
      _world.RegisterItem(code);
    BillEdge[] edges =
    [
      Edge(
        "t:hearth",
        1,
        [new BillInput("t:top-*", 1, Placed: true)],
        BillDepartment.Erecting
      ),
      Edge("t:top-a", 1, [Take("game:ingot-iron", 1)]),
      Edge("t:top-b", 2, [Take("game:ingot-copper", 1)]),
      Edge("t:other", 1, [Take("game:ingot-lead", 1)]),
    ];

    IReadOnlyList<BillLine> filled = ExpandHeads(
      [new BillHead("t:hearth", 1), new BillHead("t:top-b", 1)],
      edges
    );
    IReadOnlyList<BillLine> loose = ExpandHeads(
      [new BillHead("t:hearth", 1), new BillHead("t:other", 1)],
      edges
    );

    Assert.Equal(
      ["game:ingot-copper"],
      filled
        .Where(l => l.Department == BillDepartment.Stores)
        .Select(l => l.Code)
    );
    Assert.Equal(
      ["game:ingot-iron", "game:ingot-lead"],
      loose
        .Where(l => l.Department == BillDepartment.Stores)
        .Select(l => l.Code)
        .Order()
    );
  }

  // Fails when a number is read against the ranked list: of three ways only the first keeps its place, and a
  // number out of range names none.
  [Fact]
  public void A_number_names_a_way_only_where_the_ranking_left_it_in_place()
  {
    BillSources.RegisterMelt("t:molten", new FakeMelt());
    BillInput iron = Take("game:ingot-iron", 1);
    BillEdge Band(string station, params BillInput[] more) =>
      Edge("t:band", 1, [iron, .. more]) with
      {
        Station = station,
      };
    BillSources.Register(
      "t:fake",
      new Fake([
        Band("horn"),
        Band("t:late", Take("t:molten", 5)),
        Band("anvil"),
        .. TwoWays("t:two"),
      ])
    );

    Assert.Equal("horn", Bill.RouteAt(_world.World, "t:band", 0)?.Station);
    Assert.Null(Bill.RouteAt(_world.World, "t:band", 1));
    Assert.Null(Bill.RouteAt(_world.World, "t:band", 2));
    Assert.Null(Bill.RouteAt(_world.World, "t:band", 3));
    Assert.Null(Bill.RouteAt(_world.World, "t:band", -1));
    Assert.Equal(
      ["game:ingot-iron", "game:ingot-copper"],
      [
        .. Enumerable
          .Range(0, 2)
          .Select(i => Bill.RouteAt(_world.World, "t:two", i)!.Inputs[0].Code),
      ]
    );
    Assert.Null(Bill.RouteAt(_world.World, "t:nothing", 0));
  }

  // Fails when Routes returns every edge: the frame recipe beside the stages and the recipe that
  // undoes another are then offered.
  [Fact]
  public void Routes_are_the_makers_the_engine_ranks()
  {
    BillSources.Register(
      "t:fake",
      new Fake([
        .. TwoWays("t:two"),
        Edge("t:block", 1, [Take("t:two", 1)], BillDepartment.Erecting),
        Edge("t:block", 1, [Take("game:stick", 1)]),
        Edge("t:plate", 1, [Take("game:ingot-iron", 1)]),
        Edge("t:plate", 1, [Take("t:slab", 1)]),
        Edge("t:slab", 1, [Take("t:plate", 1)]),
      ])
    );

    Assert.Equal(
      ["game:ingot-iron", "game:ingot-copper"],
      Bill.Routes(_world.World, "t:two").Select(e => e.Inputs[0].Code)
    );
    Assert.Equal(
      BillDepartment.Erecting,
      Assert.Single(Bill.Routes(_world.World, "t:block")).Department
    );
    Assert.Equal(
      "game:ingot-iron",
      Assert.Single(Bill.Routes(_world.World, "t:plate")).Inputs[0].Code
    );
    Assert.Empty(Bill.Routes(_world.World, "t:nothing"));
  }

  private sealed class Counting(params BillEdge[] edges) : IBillSource
  {
    public int Reads;

    public IEnumerable<BillEdge> Edges(IWorldAccessor world)
    {
      Reads++;
      return edges;
    }
  }

  // Fails when Warm reads nothing: the first expansion is then the one that calls the source.
  [Fact]
  public void After_warm_an_expansion_calls_no_source_again()
  {
    var source = new Counting(Edge("t:a", 1, [Take("game:ingot-iron", 1)]));
    BillSources.Register("t:fake", source);

    Bill.Warm(_world.World);
    int warmed = source.Reads;
    Bill.Expand(_world.World, "t:a", 1);

    Assert.Equal(1, warmed);
    Assert.Equal(1, source.Reads);
  }

  private sealed class Failing : IBillSource
  {
    public IEnumerable<BillEdge> Edges(IWorldAccessor world) =>
      throw new InvalidOperationException("no edges");
  }

  // Fails when Warm lets a failing source throw out of the worker.
  [Fact]
  public void Warm_logs_a_failing_source_and_does_not_throw()
  {
    BillSources.Register("t:fake", new Failing());
    _world.Log.Expect(EnumLogType.Error, "reading the edges failed");

    Assert.Null(Record.Exception(() => Bill.Warm(_world.World)));
  }
}
#endif
