#if GAME_GE_1_22
using System;
using System.Collections.Generic;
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

  private SetupCaseRow Row => (SetupCaseRow)SetupCases.In(_folder).Single()[0];

  private void Run(
    bool status,
    int lines,
    IReadOnlyDictionary<string, string>? known = null,
    string? infoKeys = null,
    string text = ""
  ) =>
    SetupCases.Run(
      Row,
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
          var be = (PrintsLines)w.World.BlockAccessor.GetBlockEntity(at);
          be.Count = lines;
          be.Text = text;
        },
        Status = status,
        StatusKnown = known,
        InfoKeys = infoKeys,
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

  // Fails when StatusKnown is ignored: the excused finding fails the case.
  [Fact]
  public void Known_finding_does_not_fail_the_case()
  {
    string finding =
      "test:status in setup prints 7 status lines, over 6: status 0 | status 1 | status 2 | status 3 | status 4 | status 5 | status 6";
    var known = new Dictionary<string, string>
    {
      [$"{Row.Setup}: {finding}"] = "F7 machine tools",
    };

    Run(status: true, lines: 7, known: known);

    var other = new Dictionary<string, string>
    {
      [$"another: {finding}"] = "F7 machine tools",
    };
    Assert.Throws<InvalidOperationException>(() =>
      Run(status: true, lines: 7, known: other)
    );
  }

  // Fails when the golden is not compared: a different key set passes.
  [Fact]
  public void Info_keys_golden_differs_fails()
  {
    string folder = Path.Combine(_folder, "infokeys");
    Directory.CreateDirectory(folder);
    File.WriteAllText(
      Path.Combine(folder, Row.Setup + ".json"),
      "{\n  \"test:status\": [\n    \"test:a\"\n  ]\n}\n"
    );

    Run(status: true, lines: 0, infoKeys: folder, text: "test:a");
    InvalidOperationException error = Assert.Throws<InvalidOperationException>(
      () =>
        Run(status: true, lines: 0, infoKeys: folder, text: "test:b")
    );

    Assert.Contains("info keys differ", error.Message);
  }

  // Fails when a case with no golden file fails, or a case writes the file when not asked.
  [Fact]
  public void A_case_with_no_golden_checks_nothing()
  {
    string folder = Path.Combine(_folder, "infokeys");

    Run(status: true, lines: 0, infoKeys: folder, text: "test:a");

    Assert.False(Directory.Exists(folder));
  }

  // Fails when the write path writes anything but the sorted keys by block code.
  [Fact]
  public void Settle_writes_the_sorted_keys_by_block_code()
  {
    string folder = Path.Combine(_folder, "written");
    var printed = new SortedDictionary<string, SortedSet<string>>
    {
      ["test:b"] = ["test:y", "test:x"],
      ["test:a"] = ["test:z"],
    };

    SetupInfoKeys.Settle(folder, Row, printed, write: true);

    Assert.Equal(
      "{\n  \"test:a\": [\n    \"test:z\"\n  ],\n  \"test:b\": [\n    \"test:x\",\n    \"test:y\"\n  ]\n}\n",
      File.ReadAllText(Path.Combine(folder, Row.Setup + ".json"))
        .ReplaceLineEndings("\n")
    );
  }

  private sealed class PrintsLines : BlockEntity
  {
    public int Count;
    public string Text = "";

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
      if (Text.Length > 0)
        dsc.AppendLine(Text);
      for (int i = 0; i < Count; i++)
        dsc.AppendLine($"status {i}");
    }
  }
}
#endif
