#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ExpandedLib.DevTools;
using ExpandedLib.Testing;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the <c>nearby</c> entries: a solid cell that changed within reach of the player with no action
/// of theirs is written with its old and new code, nearest first, within the per-entry cap, and never for a cell
/// the player's own action named or one past the reach. Fails when a cell past the reach, an own cell or a cell
/// of a chunk nobody marked is written, or the cap is dropped.</summary>
public sealed class RecorderNearbyTests : System.IDisposable
{
  private static readonly BlockPos A = new(101, 64, 200);

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private IEnumerable<JObject> Of(string kind) =>
    _rig.Entries().Where(e => (string?)e["kind"] == kind);

  [Fact]
  public void A_block_that_changed_with_no_action_is_written_with_old_and_new_code()
  {
    _rig.Put(A, "game:ore-quartz-granite", 800);
    _rig.Begin("touched");
    _rig.Put(A, "game:rock-granite", 801);
    _rig.Dirty(A);
    _rig.Pass();

    JObject cell = Assert.Single(
      Assert.Single(Of("nearby"))["cells"]!.Cast<JObject>()
    );
    Assert.Equal("game:ore-quartz-granite", (string?)cell["old"]);
    Assert.Equal("game:rock-granite", (string?)cell["new"]);
    Assert.Equal(new[] { 1, 0, 0 }, cell["at"]!.Select(t => (int)t));
  }

  [Fact]
  public void A_chunk_the_game_did_not_mark_is_not_read()
  {
    _rig.Begin("touched");
    _rig.Put(A, "game:rock-granite", 801);
    _rig.Pass(3);

    Assert.Empty(Of("nearby"));
  }

  // Fails when a cell past the reach is written.
  [Fact]
  public void A_change_past_the_reach_is_not_written()
  {
    _rig.Begin("touched");
    var far = new BlockPos(100 + RecorderNearBlocks.Radius + 1, 64, 200);
    _rig.Put(far, "game:rock-granite", 801);
    _rig.Put(A, "game:rock-basalt", 802);
    _rig.RaisePlaced(A);
    _rig.Dirty(far);
    _rig.Pass();

    Assert.Empty(Of("nearby"));
  }

  // Fails when a cell the blocks entries already report is written again.
  [Fact]
  public void A_cell_in_the_whole_box_recording_is_left_to_the_blocks_entry()
  {
    _rig.Begin("all");
    _rig.Put(A, "game:rock-granite", 801);
    _rig.Dirty(A);
    _rig.Pass();

    Assert.Single(Of("blocks"));
    Assert.Empty(Of("nearby"));
  }

  // Fails when the player's own cell is written as a world change; the player stands outside the start box
  // so the blocks entries do not cover it.
  [Fact]
  public void The_cell_of_a_place_action_outside_the_start_box_is_not_written()
  {
    _rig.Begin("all");
    _rig.Player.Entity.Pos.SetPos(140.5, 64, 200.5);
    _rig.Pass();
    var at = new BlockPos(141, 64, 200);
    _rig.Put(at, "game:rock-granite", 801);
    _rig.RaisePlaced(at);
    _rig.Dirty(at);
    _rig.Pass();

    Assert.Empty(Of("nearby"));
    Assert.Empty(Of("blocks"));
  }

  // Fails when the per-entry cap is dropped or the rows are not taken nearest first.
  [Fact]
  public void A_blast_is_cut_to_the_cap_keeping_the_nearest()
  {
    _rig.Begin("touched");
    for (int i = 0; i < 100; i++)
      _rig.Put(
        new BlockPos(96 + i % 16, 64 + i / 16, 200),
        "game:rock-granite",
        900 + i
      );
    _rig.Dirty(A);
    _rig.Pass();

    JObject entry = Assert.Single(Of("nearby"));
    long[] distances = entry["cells"]!
      .Select(c => c["at"]!.Sum(t => (long)(int)t * (int)t))
      .ToArray();
    Assert.Equal(64, distances.Length);
    Assert.Equal(36, (int)entry["truncated"]!);
    Assert.Equal(0, distances[0]);
    Assert.Equal(distances.OrderBy(d => d), distances);
  }
}
#endif
