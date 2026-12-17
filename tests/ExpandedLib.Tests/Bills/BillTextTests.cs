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
    Assert.Equal([0, 1, 2, 3, 4], ways.Select(w => w.Route));
    Assert.Equal(
      [Name("t:iron"), Name("t:steel"), "", Name("t:sand"), Name("t:steel")],
      ways.Select(w => w.Material)
    );
    Assert.Equal("forge", ways[2].Text);
    Assert.Equal($"{ways[0].Place}, {ways[0].Material}", ways[0].Text);
  }

  // Fails when ways that differ in nothing a player reads are counted, or the index of a later one shifts.
  [Fact]
  public void Ways_that_read_alike_are_one()
  {
    _world.RegisterItem("t:head");
    _world.RegisterItem("t:iron");
    BillEdge bench = Edge("t:head", BillDepartment.Bench, "t:iron");

    Assert.Equal(
      [0, 2],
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
        .Select(w => w.Route)
    );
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
      [0, 2],
      Ways("t:head", cast, Declared("t:flask-*"), Declared("t:bed"))
        .Select(w => w.Route)
    );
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

    Assert.Equal([0], ways.Select(w => w.Route));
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

    Assert.Equal([0, 1], ways.Select(w => w.Route));
    Assert.Equal(new ItemStack(cot).GetName(), ways[0].Place);
  }

  [Fact]
  public void An_empty_bill_has_no_lines()
  {
    Assert.Empty(BillText.Lines(_world.World, []));
  }
}
#endif
