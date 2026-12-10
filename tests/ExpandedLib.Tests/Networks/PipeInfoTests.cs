using System.Text;
using ExpandedLib.Blocks;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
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

    public void Fill() => _clientVolume = 1f;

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

  // Fails when the pipe writes a line its block's infoLines do not declare.
  [Fact]
  public void A_pipe_prints_only_the_lines_its_block_declares() {
    TestLang.Init();
    Block block = TestBlocks.Configure(new Block(), "test:pipe", 910);
    block.Attributes = new JsonObject(
      new JObject {
        [InfoLines.AttributeKey] = new JArray("exlib:pipe-info-medium"),
      }
    );
    var pipe = new Pipe { Block = block };
    pipe.Fill();

    string info = pipe.Info();

    Assert.Contains("exlib:pipe-info-medium", info);
    Assert.DoesNotContain("exlib:pipe-info-pressure", info);
  }
}
