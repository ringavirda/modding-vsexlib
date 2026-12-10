using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Industry.Heat;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The <c>infoLines</c> a blocktype declares and the shared writers that read them.</summary>
public class InfoLinesTests {
  private static readonly HeatBalanceLedgerKeys Keys = new(
    "test:temp",
    "test:heat-ok",
    "test:heat-stall",
    "test:heat-in",
    "test:heat-loss",
    "test:blast-none",
    "test:blast-hot",
    ""
  );

  private static Block BlockDeclaring(
    string code,
    int id,
    string[]? lines = null
  ) {
    Block block = TestBlocks.Configure(new Block(), code, id);
    if (lines != null)
      block.Attributes = new JsonObject(
        new JObject { [InfoLines.AttributeKey] = new JArray(lines) }
      );
    return block;
  }

  private static string[] Ledger(Block block) {
    TestLang.Init();
    var sb = new StringBuilder();
    HeatBalanceHud.AppendLedger(
      block,
      sb,
      default,
      900f,
      800f,
      Keys,
      t => t.ToString()
    );
    return sb.ToString()
      .Split(
        '\n',
        System.StringSplitOptions.RemoveEmptyEntries
          | System.StringSplitOptions.TrimEntries
      );
  }

  // Fails when a block that declares nothing is filtered: the fallback answers false.
  [Fact]
  public void Undeclared_block_keeps_every_line() {
    Block block = BlockDeclaring("test:plain", 900);

    Assert.Null(InfoLines.Of(block));
    Assert.True(InfoLines.Writes(block, "test:anything"));
    Assert.Equal(
      [
        "test:temp",
        "test:heat-ok",
        "test:heat-in",
        "test:heat-loss",
        "test:blast-none",
      ],
      Ledger(block)
    );
  }

  // Fails when Writes answers true for a key the block does not declare.
  [Fact]
  public void Declared_block_drops_an_undeclared_shared_line() {
    Block block = BlockDeclaring(
      "test:declared",
      901,
      ["test:temp", "test:heat-in"]
    );

    Assert.True(InfoLines.Writes(block, "test:temp"));
    Assert.False(InfoLines.Writes(block, "test:heat-loss"));
    Assert.Equal(["test:temp", "test:heat-in"], Ledger(block));
  }

  // Fails when an empty declaration is read as no declaration.
  [Fact]
  public void An_empty_declaration_writes_no_line() {
    Block block = BlockDeclaring("test:empty", 902);
    block.Attributes = new JsonObject(
      new JObject { [InfoLines.AttributeKey] = new JArray() }
    );

    Assert.Empty(InfoLines.Of(block)!);
    Assert.Empty(Ledger(block));
  }

  // Fails when a filler cell reads its own block, which declares nothing, and not its principal's.
  [Fact]
  public void Filler_reads_its_principal_set() {
    var world = new TestWorld();
    var principal = new BlockPos(0, 0, 0);
    var cell = new BlockPos(0, 1, 0);
    world.Place(principal, BlockDeclaring("test:principal", 903, ["test:a"]));
    world.PlaceFiller(cell, principal: principal);
    BlockEntity filler = world.GetBlockEntity(cell)!;

    Assert.Equal(["test:a"], InfoLines.Of(filler));
    Assert.True(InfoLines.Writes(filler, "test:a"));
    Assert.False(InfoLines.Writes(filler, "test:b"));
  }
}
