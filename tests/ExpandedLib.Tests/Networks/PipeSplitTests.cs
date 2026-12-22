using ExpandedLib.Industry;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>How a fractured pipe run shares its gas among its fragments.</summary>
public class PipeSplitTests {
  private static BlockPos Cell(int x) => new(x, 0, 0);

  // Fails when a fragment's share divides by the node count left after the removal: each reads 1.25 atm.
  [Fact]
  public void A_run_cut_in_the_middle_leaves_no_fragment_over_the_runs_pressure() {
    var w = new TestWorld();
    w.RegisterNetwork("pipe", sys => new PipeNetwork(sys));
    for (int x = 0; x < 5; x++)
      w.PlaceNode(Cell(x), "pipe", "we");
    float max = 5f * IndustryValues.LitresPerPipe;
    var run = Assert.IsType<PipeNetwork>(w.NetworkAt(Cell(0)));
    run.RestoreState(
      new PipeNetworkState {
        Volume = max,
        MaxVolume = max,
        MediumType = "Air",
      }
    );

    w.RemoveNode(Cell(2));

    foreach (int x in new[] { 0, 4 }) {
      var fragment = Assert.IsType<PipeNetwork>(w.NetworkAt(Cell(x)));
      Assert.Equal(1f, fragment.State!.Volume / fragment.State.MaxVolume, 3);
      Assert.True(fragment.State.Pressure <= 1f);
    }
  }
}
