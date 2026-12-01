using System.Text;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// The block info of a pipe: the flow rate is left to the indicator.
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

  // Fails when a bare pipe prints the throughput line, or drops its medium and temperature line.
  [Fact]
  public void A_bare_pipe_reads_its_medium_without_the_flow_rate() {
    TestLang.Init();

    string info = new Pipe().Info();

    Assert.Contains("exlib:pipe-info-medium", info);
    Assert.DoesNotContain("exlib:pipe-info-flow", info);
  }
}
