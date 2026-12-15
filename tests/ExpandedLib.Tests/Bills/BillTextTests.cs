#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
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
  }

  [Fact]
  public void An_empty_bill_has_no_lines()
  {
    Assert.Empty(BillText.Lines(_world.World, []));
  }
}
#endif
