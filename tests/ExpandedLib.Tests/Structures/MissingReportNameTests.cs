using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>What the missing-blocks report calls a cell whose legend is a pattern.</summary>
public class MissingReportNameTests {
  /// <summary>The report's missing line, as <c>{count} {name}</c>, for a structure of one cell under
  /// <paramref name="legend"/> that holds a block outside it, with <paramref name="registered"/>
  /// registered in that order.</summary>
  private static string MissingLine(
    string legend,
    params string[] registered
  ) => MissingLine(legend, false, registered);

  private static string MissingLine(
    string legend,
    bool named,
    params string[] registered
  ) {
    string key = MultiblockStructureKey(legend);
    TestLang
      .Service.HasTranslation(key, Arg.Any<bool>(), Arg.Any<bool>())
      .Returns(named);
    var world = new TestWorld();
    var machine = new TestMegablock { Angle = 0 };
    var anchor = new BlockPos(9600, 10, 0);
    world.Place(
      anchor,
      TestBlocks.Configure(new Block(), "exlib:testmega-n", 1),
      machine
    );
    world.Attach(machine);
    StructureRig.Around(
      world,
      machine,
      ExBlockDef
        .Create("exlib", "testmega")
        .Multiblock(m =>
          m.Number("exlib:testmega*", 1)
            .Number(legend, 2)
            .At(0, 0, 0, 1)
            .At(1, 0, 0, 2)
        )
    );
    world.Register(TestBlocks.Configure(new Block(), "exlib:teststray", 2));
    world.Accessor.SetBlock(2, anchor.AddCopy(1, 0, 0));
    int id = 3;
    foreach (string code in registered)
      world.Register(TestBlocks.Configure(new Block(), code, id++));
    machine.Api = world.ClientApi;

    TestLang
      .Service.Get(ExlibLang.StructureMissingLine, Arg.Any<object[]>())
      .Returns(ci => string.Join(' ', ci.Arg<object[]>()));
    try {
      machine.Interact(world.Player().Player);
    } finally {
      TestLang
        .Service.Get(ExlibLang.StructureMissingLine, Arg.Any<object[]>())
        .Returns(ExlibLang.StructureMissingLine);
      TestLang
        .Service.HasTranslation(key, Arg.Any<bool>(), Arg.Any<bool>())
        .Returns(true);
    }

    var report = (string)
      world
        .ClientApi.ReceivedCalls()
        .Single(c => c.GetMethodInfo().Name == "ShowChatMessage")
        .GetArguments()[0]!;
    return report.Split('\n')[1];
  }

  private static string MultiblockStructureKey(string legend) =>
    BlockEntityMultiblockStructure.LegendLangKey(
      "exlib",
      new AssetLocation(legend)
    );

  private const string Ring = "*:@(testring-n|testring-(thin|corner)-(n|e))";

  [Theory]
  [InlineData(
    Ring,
    "game:testring-corner-e,game:testring-thin-n,exlib:testring-n",
    "1 exlib:block-testring-n"
  )]
  [InlineData(
    Ring,
    "game:testring-corner-n,game:testring-thin-e",
    "1 game:block-testring-thin-e"
  )]
  [InlineData("*:@(air|testpile)", "game:testpile", "1 game:block-testpile")]
  [InlineData(
    "game:testbrick-good-tier*",
    "game:testbrick-good-tier2",
    "1 game:block-testbrick-good-tier2"
  )]
  public void A_pattern_is_named_by_its_earliest_alternative_that_a_block_matches(
    string legend,
    string registered,
    string line
  ) => Assert.Equal(line, MissingLine(legend, registered.Split(',')));

  [Fact]
  public void A_pattern_with_a_lang_key_is_named_by_it_though_blocks_match() =>
    Assert.Equal(
      "1 exlib:structure-legend-testring-n-testring-thin-n",
      MissingLine("*:@(testring-n|testring-thin-n)", true, "game:testring-n")
    );

  [Fact]
  public void A_pattern_no_block_matches_is_named_by_its_legends_lang_key() =>
    Assert.Equal(
      "1 exlib:structure-legend-nothing-a-nothing-b",
      MissingLine("*:@(nothing-a|nothing-b)", true)
    );

  [Fact]
  public void A_pattern_with_no_block_and_no_lang_key_is_named_unknown() {
    const string Key = "exlib:structure-legend-nothing-c-nothing-d";
    TestLang
      .Service.HasTranslation(Key, Arg.Any<bool>(), Arg.Any<bool>())
      .Returns(false);
    try {
      Assert.Equal("1 unknown", MissingLine("*:@(nothing-c|nothing-d)"));
    } finally {
      TestLang
        .Service.HasTranslation(Key, Arg.Any<bool>(), Arg.Any<bool>())
        .Returns(true);
    }
  }

  [Theory]
  [InlineData("a|b", "a,b")]
  [InlineData(
    "x-(a|b-@(c|d))-(n|e)",
    "x-a-n,x-a-e,x-b-c-n,x-b-c-e,x-b-d-n,x-b-d-e"
  )]
  [InlineData("x(-a|-b)?-(n|e)", "x(-a|-b)?-n,x(-a|-b)?-e")]
  [InlineData("(?:a|b)-(n|e)", "(?:a|b)-n,(?:a|b)-e")]
  [InlineData("x-(a|b", "x-(a|b")]
  public void Alternatives_multiplies_the_groups_out_in_written_order(
    string pattern,
    string branches
  ) => Assert.Equal(branches.Split(','), ExWildcards.Alternatives(pattern));
}
