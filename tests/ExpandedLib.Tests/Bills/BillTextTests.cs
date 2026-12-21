#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The text of a bill's lines, over fake edges under a <c>t:</c> domain.</summary>
[Collection("WorldState")]
public class BillTextTests : IDisposable
{
  private readonly TestWorld _world = new();

  public BillTextTests()
  {
    TestLang.Init();
    BillSources.ResetForWorld();
  }

  public void Dispose() => BillSources.ResetForWorld();

  private sealed class Fake(params BillEdge[] edges) : IBillSource
  {
    public IEnumerable<BillEdge> Edges(IWorldAccessor world) => edges;
  }

  private static BillEdge Edge(
    string output,
    BillDepartment department,
    params string[] inputs
  ) =>
    new(
      output,
      1,
      department,
      [.. inputs.Select(i => new BillInput(i, 1))],
      [],
      "t:bench",
      "fake"
    );

  private IReadOnlyList<BillTextLine> Lines(
    string code,
    params BillEdge[] edges
  )
  {
    BillSources.Register("t:fake", new Fake(edges));
    return BillText.Lines(_world.World, Bill.Expand(_world.World, code, 1));
  }

  // Fails when a department's heading is left out, or the lines are not grouped under theirs.
  [Fact]
  public void Each_department_has_a_heading_above_its_lines()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:part");
    _world.RegisterItem("game:ingot-iron");

    IReadOnlyList<BillTextLine> lines = Lines(
      "t:head",
      Edge("t:head", BillDepartment.Bench, "t:part"),
      Edge("t:part", BillDepartment.Smithy, "game:ingot-iron")
    );

    Assert.Equal(
      [
        (BillDepartment.Bench, null, Lang.Get(ExlibLang.BillDeptBench)),
        (BillDepartment.Bench, "t:head", null),
        (BillDepartment.Smithy, null, Lang.Get(ExlibLang.BillDeptSmithy)),
        (BillDepartment.Smithy, "t:part", null),
        (BillDepartment.Stores, null, Lang.Get(ExlibLang.BillDeptStores)),
        (BillDepartment.Stores, "game:ingot-iron", null),
      ],
      lines.Select(l =>
        (l.Department, l.Line?.Code, l.Line == null ? l.Text : (string?)null)
      )
    );
    Assert.All(
      lines.Where(l => l.Line != null),
      l =>
        Assert.Equal(
          l.Line!.Code,
          l.Stacks.Single().Collectible.Code.ToString()
        )
    );
  }

  // Fails when a department has no heading of its own and reads another's.
  [Fact]
  public void Every_department_reads_its_own_heading()
  {
    _world.RegisterItem("t:head");
    BillDepartment[] all = Enum.GetValues<BillDepartment>();

    string[] headings =
    [
      .. BillText
        .Lines(
          _world.World,
          [
            .. all.Select(d => new BillLine(
              d,
              BillLineKind.Store,
              "t:head",
              1,
              ""
            )),
          ]
        )
        .Where(l => l.Line == null)
        .Select(l => l.Text),
    ];

    Assert.Equal(all.Length, headings.Distinct().Count());
    Assert.Equal(
      Lang.Get(ExlibLang.BillDeptBlastfurnace),
      headings[Array.IndexOf(all, BillDepartment.BlastFurnace)]
    );
  }

  // Fails when the bloomery's or the puddling furnace's lines are not under a heading of their own, or sort
  // before the smithy or after the foundry or the stores.
  [Fact]
  public void The_bloomery_and_the_puddling_furnace_have_headings_between_the_smithy_and_the_foundry()
  {
    _world.RegisterItem("t:head");
    BillDepartment[] order =
    [
      BillDepartment.Smithy,
      BillDepartment.Bloomery,
      BillDepartment.Puddling,
      BillDepartment.Foundry,
      BillDepartment.Stores,
    ];

    IReadOnlyList<BillTextLine> lines = BillText.Lines(
      _world.World,
      [
        .. order.Select(d => new BillLine(
          d,
          BillLineKind.Store,
          "t:head",
          1,
          ""
        )),
      ]
    );

    Assert.Equal(order, order.Order());
    Assert.Equal(
      [
        Lang.Get(ExlibLang.BillDeptSmithy),
        Lang.Get(ExlibLang.BillDeptBloomery),
        Lang.Get(ExlibLang.BillDeptPuddling),
        Lang.Get(ExlibLang.BillDeptFoundry),
        Lang.Get(ExlibLang.BillDeptStores),
      ],
      lines.Where(l => l.Line == null).Select(l => l.Text)
    );
  }

  // Fails when a Work line of the bloomery or the puddling furnace offers other makers: those furnaces take
  // no choice but the group's own.
  [Theory]
  [InlineData(BillDepartment.Bloomery)]
  [InlineData(BillDepartment.Puddling)]
  public void A_bloomery_or_puddling_line_offers_no_maker(
    BillDepartment department
  )
  {
    _world.RegisterItem("t:head");
    BillSources.Register(
      "t:fake",
      new Fake(
        Edge("t:head", BillDepartment.Bench, "t:part") with
        {
          Station = "vice",
        },
        Edge("t:head", BillDepartment.Bench, "t:part") with
        {
          Station = "planer",
        }
      )
    );

    Assert.Empty(
      BillText.Options(
        _world.World,
        new BillLine(department, BillLineKind.Work, "t:head", 1, ""),
        []
      )
    );
    Assert.NotEmpty(
      BillText.Options(
        _world.World,
        new BillLine(BillDepartment.Bench, BillLineKind.Work, "t:head", 1, ""),
        []
      )
    );
  }

  // Fails when a line whose code matches no collectible is left out or keeps stacks: the ledger
  // then shows a missing item as a blank row.
  [Fact]
  public void A_code_matching_nothing_reads_its_code_and_no_route()
  {
    _world.RegisterItem("t:head");
    _world.Log.Expect(EnumLogType.Warning, "matches no collectible");

    BillTextLine line = Assert.Single(
      Lines("t:head", Edge("t:head", BillDepartment.Bench, "t:ghost")),
      l => l.Line?.Code == "t:ghost"
    );

    Assert.Empty(line.Stacks);
    Assert.Equal("t:ghost: " + Lang.Get(ExlibLang.BillNoroute), line.Text);
  }

  // Fails when Any lines printing as the same collectible stay apart: the two read 2 and 3, not 5.
  [Fact]
  public void Any_lines_of_one_collectible_are_summed()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:plate-iron");
    var heavy = new BillInput("t:*-iron", 3);
    var plain = new BillInput("t:plate-*", 2);

    BillSources.Register(
      "t:fake",
      new Fake(
        new BillEdge(
          "t:head",
          1,
          BillDepartment.Bench,
          [plain, heavy],
          [],
          "t:bench",
          "fake"
        )
      )
    );
    IReadOnlyList<BillTextLine> lines = BillText.Lines(
      _world.World,
      Bill.Expand(_world.World, "t:head", 1)
    );

    BillTextLine any = Assert.Single(
      lines,
      l => l.Line?.Kind == BillLineKind.Any
    );
    Assert.Equal(5, any.Line!.Count);
    Assert.Equal(5, Assert.Single(any.Line.For!).Count);
  }

  private sealed class Named(string name) : Item
  {
    public override string GetHeldItemName(ItemStack stack) => name;
  }

  private void Name(string code, string name) =>
    _world.Register(
      new Named(name)
      {
        Code = new AssetLocation(code),
        ItemId = 7100 + _named++,
      }
    );

  private int _named;

  private string AnyText(params string[] names)
  {
    string key = $"t{_named}";
    foreach ((string name, int i) in names.Select((n, i) => (n, i)))
      Name($"t:{key}-{i}", name);
    return BillText.AnyName(_world.World, $"t:{key}-*");
  }

  // Fails when a wildcard is named after its first match, as if that one were asked for.
  [Fact]
  public void A_wildcard_is_named_by_what_its_matches_share()
  {
    Assert.Equal("Brick (Tier 1)", AnyText("Brick (Tier 1)"));
    Assert.Equal("Brick", AnyText("Brick (Tier 1)", "Brick (Tier 2)"));
    Assert.Equal("Fire brick / Slab", AnyText("Fire brick", "Slab"));
    Assert.Equal("Brick", AnyText("Red brick", "Tan Brick", "Old grey brick"));
    Assert.Equal(
      "Fire brick",
      AnyText("Fire brick of kind 1 k", "Fire brick 2 k", "Fire brick k")
    );
    Assert.Equal("Oak", AnyText("Oak", "Ash", "Elm"));
    Assert.Equal(
      "Вогнетривка цеглина / Шамотна цеглина",
      AnyText(
        "Вогнетривка цеглина",
        "Шамотна цеглина 1-го рівня",
        "Шамотна цеглина 2-го рівня",
        "Шамотна цеглина 3-го рівня"
      )
    );
    Assert.Equal(
      "Доска",
      AnyText(
        "Древняя доска",
        "Ветхая доска",
        "Березовая доска",
        "Дубовая доска",
        "Доска из акации"
      )
    );
    Assert.Equal("Pot (old)", AnyText("Pot (old)", "Pot (old)"));
    Assert.Equal(
      "Песок",
      AnyText("Песок из мела", "Песок из гранита", "Песок из сланца")
    );
    Assert.Equal(
      "Монтировка",
      AnyText(
        "Медная монтировка",
        "Монтировка из бронзы",
        "Монтировка из стали"
      )
    );
    Assert.Equal(
      "Нож",
      AnyText("Нож из сланца", "Гранитный нож", "Базальтовый нож")
    );
  }

  // Fails when a kept tool is named after its first kind, a pattern that names itself reads "any kind", or
  // one of numbered grades, told by its plain name alone, does not.
  [Theory]
  [InlineData(BillLineKind.Kept, "t:hammer-*", "Hammer", false)]
  [InlineData(BillLineKind.Any, "t:hammer-*", "Hammer", false)]
  [InlineData(BillLineKind.Any, "t:brick-*", "Fire brick", true)]
  [InlineData(BillLineKind.Any, "t:brick-tier1", "Fire brick (Tier 1)", false)]
  public void A_pattern_reads_any_kind_only_for_grades(
    BillLineKind kind,
    string code,
    string name,
    bool any
  )
  {
    Name("t:hammer-copper", "Copper hammer");
    Name("t:hammer-iron", "Iron hammer");
    Name("t:hammer-steel", "Steel hammer");
    Name("t:brick-tier1", "Fire brick (Tier 1)");
    Name("t:brick-tier2", "Fire brick (Tier 2)");
    string[] keys = [ExlibLang.ConstructionInfoStack, ExlibLang.BillAny];
    foreach (string key in keys)
      TestLang
        .Service.Get(key, Arg.Any<object[]>())
        .Returns(ci => key + "|" + ci.Arg<object[]>()[^1]);
    try
    {
      string text = BillText
        .Lines(
          _world.World,
          [new BillLine(BillDepartment.Stores, kind, code, 1, "")]
        )[^1]
        .Text;

      Assert.EndsWith(name, text);
      Assert.Equal(any, text.StartsWith(ExlibLang.BillAny));
    }
    finally
    {
      foreach (string key in keys)
        TestLang
          .Service.Get(key, Arg.Any<object[]>())
          .Returns(ci => ci.Arg<string>());
    }
  }

  // Fails when a byproduct line reads with any key but the "also makes" one.
  [Fact]
  public void A_byproduct_reads_also_makes()
  {
    Name("t:chips", "Chips");
    TestLang
      .Service.Get(ExlibLang.BillByproduct, Arg.Any<object[]>())
      .Returns(ci => ExlibLang.BillByproduct + "|" + ci.Arg<object[]>()[0]);
    try
    {
      string text = BillText
        .Lines(
          _world.World,
          [
            new BillLine(
              BillDepartment.Smithy,
              BillLineKind.Byproduct,
              "t:chips",
              2,
              "vice"
            ),
          ]
        )[^1]
        .Text;

      Assert.StartsWith(ExlibLang.BillByproduct + "|", text);
    }
    finally
    {
      TestLang
        .Service.Get(ExlibLang.BillByproduct, Arg.Any<object[]>())
        .Returns(ci => ci.Arg<string>());
    }
  }

  // Fails when a pattern with a registered name is named by its matches or reads "any kind".
  [Fact]
  public void A_registered_name_is_printed_for_its_pattern()
  {
    Name("t:stone-1", "Chalk");
    Name("t:stone-2", "Slate");
    BillSources.RegisterName("t:stone-*", ExlibLang.BillDeptCupola);
    BillLine[] bill =
    [
      new(BillDepartment.Stores, BillLineKind.Any, "t:stone-*", 1, ""),
      new(BillDepartment.Kept, BillLineKind.Kept, "t:stone-*", 1, ""),
    ];

    string[] texts =
    [
      .. BillText
        .Lines(_world.World, bill)
        .Where(l => l.Line != null)
        .Select(l => l.Text),
    ];

    Assert.Equal(
      [
        Lang.Get(ExlibLang.ConstructionInfoStack),
        Lang.Get(ExlibLang.BillDeptCupola),
      ],
      texts
    );
  }

  // Fails when a pattern shows a block nobody can hold, loaded first as a world's thin sand layers are, or an
  // exact code or a pattern of nothing else loses its block.
  [Fact]
  public void A_pattern_leaves_out_the_blocks_no_player_holds()
  {
    Block Sand(string code, int id, params string[] tabs)
    {
      Block block = TestBlocks.Configure(new Block(), code, id);
      block.CreativeInventoryTabs = tabs;
      _world.Register(block);
      return block;
    }
    Sand("t:sand-chalk-1", 6401);
    Block hidden = Sand("t:sand-odd", 6402, "general");
    hidden.Attributes = new JsonObject(
      JToken.Parse("""{"handbook": {"exclude": true}}""")
    );
    Sand("t:sand-chalk", 6403, "general");
    _world.RegisterItem("t:sand-bag");
    string[] Codes(string code) =>
      [
        .. BillText
          .Stacks(_world.World, code)
          .Select(s => s.Collectible.Code.ToString())
          .Order(),
      ];

    Assert.Equal(["t:sand-bag", "t:sand-chalk"], Codes("t:sand-*"));
    Assert.Equal(["t:sand-chalk-1"], Codes("t:sand-chalk-1"));
    Assert.Equal(["t:sand-chalk-1"], Codes("t:sand-*-1"));
  }

  // Fails when lines that read alike are summed though each takes an item the other does not, or the
  // sum keeps the wider code.
  [Fact]
  public void Any_lines_are_summed_into_the_narrower_of_two_sets()
  {
    Name("t:a-1", "Brick (1)");
    Name("t:a-2", "Brick (2)");
    Name("t:a-3", "Brick (3)");
    BillLine Any(string code, double count) =>
      new(BillDepartment.Stores, BillLineKind.Any, code, count, "");

    Assert.Equal(
      [("t:@(a-[12])", 3d), ("t:@(a-[13])", 4d)],
      BillText
        .Lines(
          _world.World,
          [Any("t:a-*", 1), Any("t:@(a-[12])", 2), Any("t:@(a-[13])", 4)]
        )
        .Where(l => l.Line != null)
        .Select(l => (l.Line!.Code, l.Line.Count))
    );
  }

  // Fails when a registered name is passed over and the code reads as its collectible.
  [Fact]
  public void A_registered_name_is_printed_for_its_code()
  {
    _world.RegisterItem("t:pool");
    BillSources.RegisterName("t:pool", ExlibLang.BillDeptCupola);

    Assert.Equal(
      Lang.Get(ExlibLang.BillDeptCupola)
        + ": "
        + Lang.Get(ExlibLang.BillNoroute),
      BillText
        .Lines(
          _world.World,
          [
            new BillLine(
              BillDepartment.Stores,
              BillLineKind.NoRoute,
              "t:pool",
              1,
              ""
            ),
          ]
        )[^1]
        .Text
    );
  }

  private IReadOnlyList<BillWay> Ways(string code, params BillEdge[] edges)
  {
    BillSources.Register("t:fake", new Fake(edges));
    return BillText.Ways(_world.World, code);
  }

  // Fails when a Work line reads its crafts, or the seconds of one craft: two crafts of two are four pieces.
  [Fact]
  public void A_work_line_reads_the_pieces_and_seconds_of_all_its_crafts()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:ingot");
    BillSources.Register(
      "t:fake",
      new Fake(
        Edge("t:head", BillDepartment.Bench, "t:ingot") with
        {
          Yield = 2,
          Seconds = 5,
        }
      )
    );

    BillLine work = Bill.Expand(_world.World, "t:head", 3)
      .Single(l => l.Kind == BillLineKind.Work);

    Assert.Equal((2d, 4d, 10d), (work.Count, work.Pieces, work.Seconds));
    TestLang
      .Service.Get(ExlibLang.ConstructionInfoStack, Arg.Any<object[]>())
      .Returns(ci => string.Join("x ", ci.Arg<object[]>()));
    TestLang
      .Service.Get(ExlibLang.BillSeconds, Arg.Any<object[]>())
      .Returns(ci => "took " + string.Join("", ci.Arg<object[]>()));
    try
    {
      string text = BillText.Lines(_world.World, [work])[^1].Text;
      Assert.StartsWith("4x ", text);
      Assert.EndsWith(", took 10", text);
    }
    finally
    {
      TestLang
        .Service.Get(ExlibLang.ConstructionInfoStack, Arg.Any<object[]>())
        .Returns(ci => ci.Arg<string>());
      TestLang
        .Service.Get(ExlibLang.BillSeconds, Arg.Any<object[]>())
        .Returns(ci => ci.Arg<string>());
    }
  }

  // Fails when ways at one place read alike though they take other things, or a thing both take is named.
  [Fact]
  public void Ways_at_one_place_are_told_apart_by_what_they_take()
  {
    foreach (string code in new[] { "t:head", "t:iron", "t:steel", "t:sand" })
      _world.RegisterItem(code);

    IReadOnlyList<BillWay> ways = Ways(
      "t:head",
      Edge("t:head", BillDepartment.Bench, "t:iron", "t:sand"),
      Edge("t:head", BillDepartment.Bench, "t:steel", "t:sand"),
      Edge("t:head", BillDepartment.Smithy, "t:iron") with
      {
        Station = "forge",
      },
      Edge("t:head", BillDepartment.Smithy, "t:iron") with
      {
        Station = "anvil",
        Inputs =
        [
          new BillInput("t:iron", 1),
          new BillInput("t:sand", 1, BillUse.Kept),
        ],
      },
      Edge("t:head", BillDepartment.Smithy, "t:iron") with
      {
        Station = "anvil",
        Inputs =
        [
          new BillInput("t:iron", 1),
          new BillInput("t:steel", 1, BillUse.Kept),
        ],
      }
    );

    string Name(string code) =>
      new ItemStack(_world.World.GetItem(new AssetLocation(code))).GetName();
    Assert.Equal(
      [
        "t:bench|t:iron,t:sand",
        "t:bench|t:sand,t:steel",
        "forge|t:iron",
        "anvil|t:iron,t:sand",
        "anvil|t:iron,t:steel",
      ],
      ways.Select(w => w.Take)
    );
    Assert.Equal(
      [Name("t:iron"), Name("t:steel"), "", Name("t:sand"), Name("t:steel")],
      ways.Select(w => w.Material)
    );
    Assert.Equal("forge", ways[2].Text);
    Assert.Equal($"{ways[0].Place}, {ways[0].Material}", ways[0].Text);
  }

  // Fails when ways that differ in nothing a player reads are counted, or a later one loses its place.
  [Fact]
  public void Ways_that_read_alike_are_one()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:iron");
    BillEdge bench = Edge("t:head", BillDepartment.Bench, "t:iron");

    Assert.Equal(
      ["lathe|t:iron", "planer|t:iron"],
      Ways(
          "t:head",
          bench with
          {
            Station = "lathe",
          },
          bench with
          {
            Station = "lathe",
          },
          bench with
          {
            Station = "planer",
          }
        )
        .Select(w => w.Take)
    );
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

  // Fails when recipes alike but for a kept diagram are offered apart or one diagram is unnamed, or recipes that
  // spend it or take another count are folded with them.
  [Fact]
  public void Ways_of_two_kept_diagrams_are_one_that_names_both()
  {
    foreach (string code in new[] { "t:head", "t:blast", "t:cupola", "t:kiln" })
      _world.RegisterItem(code);
    TestLang
      .Service.Get(ExlibLang.ProcesstextEither, Arg.Any<object[]>())
      .Returns(ci => string.Join(" or ", ci.Arg<object[]>()));
    try
    {
      string Name(string code) =>
        new ItemStack(_world.World.GetItem(new AssetLocation(code))).GetName();
      string both = $"{Name("t:blast")} or {Name("t:cupola")}";

      BillWay one = Assert.Single(
        Ways("t:head", Keyed("t:head", "t:blast"), Keyed("t:head", "t:cupola"))
      );
      Assert.Equal((both, $"{one.Place}, {both}"), (one.Material, one.Text));
      Assert.Equal("t:bench|game:ingot-iron,t:blast", one.Take);

      BillEdge dearer = Keyed("t:head", "t:kiln") with
      {
        Inputs =
        [
          new BillInput("game:ingot-iron", 3),
          new BillInput("t:kiln", 1, BillUse.Kept),
        ],
      };
      Assert.Equal(
        [both, Name("t:kiln")],
        Ways(
            "t:head",
            Keyed("t:head", "t:blast"),
            Keyed("t:head", "t:cupola"),
            dearer
          )
          .Select(w => w.Material)
      );
      Assert.Equal(
        2,
        Ways(
          "t:head",
          Keyed("t:head", "t:blast", true),
          Keyed("t:head", "t:cupola", true)
        ).Count
      );
    }
    finally
    {
      TestLang
        .Service.Get(ExlibLang.ProcesstextEither, Arg.Any<object[]>())
        .Returns(ci => ci.Arg<string>());
    }
  }

  // Fails when a machine's declared product is offered beside the work that makes it at the same machine, or
  // beside a way at another machine it is not.
  [Fact]
  public void A_declared_product_is_a_way_only_at_a_place_of_its_own()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:iron");
    _world.Register(TestBlocks.Configure(new Block(), "t:flask-n", 6301));
    _world.Register(TestBlocks.Configure(new Block(), "t:bed", 6302));
    BillEdge cast = Edge("t:head", BillDepartment.Foundry, "t:iron") with
    {
      Station = "t:flask-n",
    };
    BillEdge Declared(string at) =>
      new(
        "t:head",
        1,
        BillDepartment.Stores,
        [new BillInput(at, 1, BillUse.Kept)],
        [],
        "prose",
        "declared"
      );

    Assert.Equal(
      ["t:flask-n|t:iron", "prose|t:bed"],
      Ways("t:head", cast, Declared("t:flask-*"), Declared("t:bed"))
        .Select(w => w.Take)
    );
  }

  // Fails when a line offers no other item or no other way, marks another than the one the bill took, or a
  // step leads to a bill that does not follow it.
  [Fact]
  public void A_line_steps_through_its_ways_and_the_other_items_and_back()
  {
    foreach (
      string code in new[]
      {
        "t:pipe-cast",
        "t:pipe-riveted",
        "t:iron",
        "t:sand",
      }
    )
      _world.RegisterItem(code);
    BillSources.Register(
      "t:fake",
      new Fake(
        Edge("t:head", BillDepartment.Bench, "t:pipe-*"),
        Edge("t:pipe-cast", BillDepartment.Foundry, "t:sand"),
        Edge("t:pipe-riveted", BillDepartment.Bench, "t:iron") with
        {
          Station = "vice",
        },
        Edge("t:pipe-riveted", BillDepartment.Bench, "t:iron") with
        {
          Station = "planer",
        }
      )
    );
    var choices = new Dictionary<string, string>();
    var seen = new List<string>();
    for (int step = 0; step < 4; step++)
    {
      BillChoice[] held =
      [
        .. choices.Select(c => new BillChoice(c.Key, c.Value)),
      ];
      BillLine line = Assert.Single(
        Bill.Expand(_world.World, [new BillHead("t:head", 1)], held),
        l => l.Code.StartsWith("t:pipe")
      );
      IReadOnlyList<BillOption> options = BillText.Options(
        _world.World,
        line,
        held
      );
      int at = options.ToList().FindIndex(o => o.Current);
      Assert.Single(options, o => o.Current);
      seen.Add($"{line.Code} {line.Text}");
      if (step == 3)
        break;
      foreach (BillChoice choice in options[(at + 1) % options.Count].Choices)
        if (choice.Take.Length == 0)
          choices.Remove(choice.Of);
        else
          choices[choice.Of] = choice.Take;
    }

    Assert.Equal(
      [
        "t:pipe-cast t:bench",
        "t:pipe-riveted vice",
        "t:pipe-riveted planer",
        "t:pipe-cast t:bench",
      ],
      seen
    );
    Assert.DoesNotContain("t:pipe-*", choices.Keys);
  }

  // Fails when a leaf, a kept item, a left-over or a furnace's line gets a switch, or a line of one source.
  [Fact]
  public void A_line_with_nothing_to_switch_offers_nothing()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:one");
    BillEdge vice = Edge("t:head", BillDepartment.Bench, "t:one") with
    {
      Station = "vice",
    };
    Ways("t:head", vice, vice with { Station = "planer" });

    int Options(
      BillLineKind kind,
      BillDepartment department = BillDepartment.Bench,
      string code = "t:head"
    ) =>
      BillText
        .Options(
          _world.World,
          new BillLine(department, kind, code, 1, "vice"),
          []
        )
        .Count;

    Assert.Equal(2, Options(BillLineKind.Work));
    Assert.Equal(2, Options(BillLineKind.MadeBy, BillDepartment.Stores));
    Assert.Equal(0, Options(BillLineKind.Work, code: "t:one"));
    Assert.Equal(0, Options(BillLineKind.Byproduct));
    Assert.Equal(0, Options(BillLineKind.Kept, BillDepartment.Kept));
    Assert.Equal(0, Options(BillLineKind.Store, BillDepartment.Stores));
    Assert.Equal(0, Options(BillLineKind.Work, BillDepartment.Cupola));
    Assert.Equal(0, Options(BillLineKind.Work, BillDepartment.BlastFurnace));
  }

  // Fails when a declared product with no block to name stands beside a worked way, or beside an erected one.
  [Fact]
  public void A_declared_product_repeats_a_worked_or_erected_way_or_names_no_block()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:iron");
    BillEdge Declared(params BillInput[] kept) =>
      new("t:head", 1, BillDepartment.Stores, kept, [], "prose", "declared");
    BillEdge erected = Edge("t:head", BillDepartment.Erecting, "t:iron");

    IReadOnlyList<BillWay> ways = Ways(
      "t:head",
      erected,
      Declared(new BillInput("t:bed", 1, BillUse.Kept)),
      Declared()
    );

    Assert.Equal(["t:bench|t:iron"], ways.Select(w => w.Take));
    Assert.Equal(Lang.Get(ExlibLang.BillDeptErecting), ways[0].Place);
  }

  // Fails when a declared product is told again beside another declared one, or its place is not the
  // block it is declared at.
  [Fact]
  public void A_declared_product_is_named_by_its_block_and_beside_another_declared_one()
  {
    _world.RegisterItem("t:head");
    var cot = TestBlocks.Configure(new Block(), "t:cot", 6303);
    _world.Register(cot);
    _world.Register(TestBlocks.Configure(new Block(), "t:bed-b", 6304));
    BillEdge Declared(string at) =>
      new(
        "t:head",
        1,
        BillDepartment.Stores,
        [new BillInput(at, 1, BillUse.Kept)],
        [],
        "prose",
        "declared"
      );

    IReadOnlyList<BillWay> ways = Ways(
      "t:head",
      Declared("t:cot") with
      {
        Station = "t:bed-a",
      },
      Declared("t:bed-*")
    );

    Assert.Equal(["t:bed-a|t:cot", "prose|t:bed-*"], ways.Select(w => w.Take));
    Assert.Equal(new ItemStack(cot).GetName(), ways[0].Place);
  }

  [Fact]
  public void An_empty_bill_has_no_lines()
  {
    Assert.Empty(BillText.Lines(_world.World, []));
  }
}
#endif
