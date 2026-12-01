using System.Text;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// The block info of a pipe: the flow rate is left to the indicator unless a subclass asks for it.
/// </summary>
public class PipeInfoTests {
  private class Pipe : BlockEntityPipe {
    public Pipe() {
      Medium = "Air";
      _clientMaxVolume = 1f;
      _clientFlowRate = 4f;
    }

    public string Info() {
      var sb = new StringBuilder();
      GetBlockInfo(null!, sb);
      return sb.ToString();
    }
  }

  private sealed class RatedPipe : Pipe {
    protected override bool ShowsFlowRate => true;
  }

  // Fails when a bare pipe prints the throughput line, or drops its medium and temperature line.
  [Fact]
  public void A_bare_pipe_reads_its_medium_without_the_flow_rate() {
    TestLang.Init();

    string info = new Pipe().Info();

    Assert.Contains("exlib:pipe-info-medium", info);
    Assert.DoesNotContain("exlib:pipe-info-flow", info);
  }

  // Fails when the flow-rate hook is ignored, so a subclass that asks for the number loses it.
  [Fact]
  public void A_pipe_that_shows_its_flow_rate_prints_the_throughput_line() {
    TestLang.Init();

    string info = new RatedPipe().Info();

    Assert.Contains("exlib:pipe-info-flow", info);
    Assert.DoesNotContain("exlib:pipe-info-medium", info);
  }
}
