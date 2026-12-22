using System.Collections.Generic;
using System.IO;
using System.Linq;
using ExpandedLib.Testing;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Every render-frame handler in exlib reads its frame time through <c>ClientFrame.Dt</c>, and
/// <see cref="RenderFrameTime"/> reports a handler that does not.</summary>
[GuardOf(typeof(RenderFrameTime), nameof(RenderFrameTime.Unguarded))]
public class RenderFrameTimeGuards {
  private static readonly Dictionary<string, string> Allowed = new() {
    ["ClientRecording.cs"] =
      "records the frame times as they are, paused or not",
    ["BEBehaviorClipActions.cs"] =
      "hands the time to Step, which holds the pose while the game is paused",
  };

  [Fact]
  public void Every_render_frame_handler_reads_its_time_through_ClientFrame() {
    string[] sources = Directory
      .GetFiles(
        Path.Combine(RepoPaths.Root, "src"),
        "*.cs",
        SearchOption.AllDirectories
      )
      .Where(f =>
        !f.Contains(
          $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"
        )
      )
      .ToArray();
    Premise.NotEmpty(sources, "exlib sources");

    FindingLists.Assert(
      RenderFrameTime.Unguarded(sources),
      Allowed,
      new Dictionary<string, string>(),
      f => f.Split(':')[0]
    );
  }

  // Fails when a handler reads its frame time bare, or through a Dt that is not ClientFrame's.
  [Fact]
  [PlantedDefect(typeof(RenderFrameTime), nameof(RenderFrameTime.Unguarded))]
  public void A_handler_reading_its_time_bare_is_reported() {
    string file = Path.GetTempFileName();
    try {
      File.WriteAllText(
        file,
        """
        class A {
          void OnRenderFrame(float deltaTime, EnumRenderStage stage) {
            x += ClientFrame.Dt(capi, deltaTime);
            y += deltaTime;
          }
        }
        """
      );

      Assert.Equal(
        [
          $"{Path.GetFileName(file)}:4: OnRenderFrame reads deltaTime outside ClientFrame.Dt",
        ],
        RenderFrameTime.Unguarded([file])
      );
    } finally {
      File.Delete(file);
    }
  }
}
