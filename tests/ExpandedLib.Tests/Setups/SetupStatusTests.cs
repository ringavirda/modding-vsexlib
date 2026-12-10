#if GAME_GE_1_22
using System;
using System.IO;
using System.Linq;
using System.Text;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Setups;

/// <summary>The <see cref="SetupRunOptions.Status"/> gate: a block entity in a running setup that
/// prints more than the status law's lines fails the case.</summary>
[Collection("Setups")]
public class SetupStatusTests : IDisposable
{
  private readonly string _folder = Path.Combine(
    Path.GetTempPath(),
    "exlib-setup-status-" + Guid.NewGuid().ToString("N")
  );

  public SetupStatusTests()
  {
    Environment.SetEnvironmentVariable("EX_WRITE_SETUPS", null);
    Directory.CreateDirectory(_folder);
    File.WriteAllText(
      Path.Combine(_folder, "c.json"),
      SetupCaseTests.Cases("")
    );
  }

  public void Dispose()
  {
    if (Directory.Exists(_folder))
      Directory.Delete(_folder, recursive: true);
  }

  private void Run(bool status, int lines) =>
    SetupCases.Run(
      (SetupCaseRow)SetupCases.In(_folder).Single()[0],
      new SetupRunOptions
      {
        ModFolder = _ => SetupCaseTests.BoxPath,
        Recordings = Path.Combine(_folder, "Recordings"),
        ExlibVersion = "0.8.4",
        BeforeLoad = SetupCaseTests.Register,
        AfterLoad = w =>
        {
          w.RegisterClass("test-setupstatus", typeof(PrintsLines));
          Block block = TestBlocks.Configure(new Block(), "test:status", 905);
          block.EntityClass = "test-setupstatus";
          w.Register(block);
          var at = new BlockPos(9, 9, 9);
          w.Accessor.SetBlock(block.BlockId, at);
          block.OnBlockPlaced(w.World, at, new ItemStack(block));
          ((PrintsLines)w.World.BlockAccessor.GetBlockEntity(at)).Count = lines;
        },
        Status = status,
      }
    );

  // Fails when the observer judges nothing: seven lines pass.
  [Fact]
  public void A_block_entity_over_six_lines_fails_the_case_naming_it()
  {
    InvalidOperationException error = Assert.Throws<InvalidOperationException>(
      () =>
        Run(status: true, lines: 7)
    );

    Assert.Contains(
      "status law: test:status in setup prints 7 status lines, over 6",
      error.Message
    );
  }

  // Fails when the option is ignored: the case judges the law without being asked.
  [Fact]
  public void A_case_without_the_option_does_not_judge_the_law() =>
    Run(status: false, lines: 7);

  [Fact]
  public void A_block_entity_of_six_lines_passes() =>
    Run(status: true, lines: 6);

  private sealed class PrintsLines : BlockEntity
  {
    public int Count;

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
      for (int i = 0; i < Count; i++)
        dsc.AppendLine($"status {i}");
    }
  }
}
#endif
