using System.Text;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The "Leaking!" line of a pipe piece's block info: shown only while an open run holds air to lose.</summary>
public class PipeInfoLeakingTests {
  private static string Info(float volume, int openings) {
    var w = new TestWorld();
    TestLang.Init();
    var block = TestBlocks.Configure(
      new BlockPipe(),
      "test:pipe-cast-straight-we",
      98,
      ("type", "straight"),
      ("tier", "cast"),
      ("orientation", "we")
    );
    block.SetNetworkTypeForTest("straight");
    block.ApplyOrientationForTest("we");
    var be = new BlockEntityPipe();
    w.Place(new BlockPos(5, 0, 5), block, be);
    w.Attach(be);

    var tree = new TreeAttribute();
    tree.SetFloat("vol", volume);
    tree.SetInt("openings", openings);
    be.FromTreeAttributes(tree, w.World);

    var sb = new StringBuilder();
    be.GetBlockInfo(w.Player().Player, sb);
    return sb.ToString();
  }

  // Fails when the line follows the openings alone and an empty open run reads as leaking.
  [Fact]
  public void An_empty_open_run_shows_no_leaking_line() {
    Assert.DoesNotContain("pipe-info-leaking", Info(0f, 2));
  }

  [Fact]
  public void A_filled_open_run_shows_the_leaking_line() {
    Assert.Contains("pipe-info-leaking", Info(40f, 2));
  }

  [Fact]
  public void A_filled_closed_run_shows_no_leaking_line() {
    Assert.DoesNotContain("pipe-info-leaking", Info(40f, 0));
  }
}
