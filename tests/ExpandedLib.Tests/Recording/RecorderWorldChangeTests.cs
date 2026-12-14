#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Recording;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the <c>blocks</c> and <c>items</c> entries: a cell is written when a dirty chunk's cell differs
/// from the last read, never for the player's own action cells, never outside the box, and within the per-entry
/// and per-recording caps. Fails when a chunk is diffed without being marked, a cell is written unchanged, an own
/// cell is written, the box clamp or a cap is dropped, or an item row loses its code or reason.</summary>
public sealed class RecorderWorldChangeTests : System.IDisposable
{
  private static readonly BlockPos A = new(101, 64, 200);
  private static readonly BlockPos B = new(102, 64, 200);

  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private IEnumerable<JObject> Of(string kind) =>
    _rig.Entries().Where(e => (string?)e["kind"] == kind);

  private static BlockPos Grid(int i) => new(96 + i % 21, 64, 192 + i / 21);

  private JObject Summary() =>
    JObject.Parse(
      _rig
        .Channels.SentToClients.OfType<RecorderControlPacket>()
        .Last(p => p.Op == RecorderOp.Stop)
        .HeaderJson!
    );

  [Fact]
  public void A_fluid_change_in_a_dirty_chunk_is_one_entry_with_its_layer()
  {
    _rig.Begin();
    _rig.PutFluid(A, "game:water-still-7", 900);
    _rig.Dirty(A);
    _rig.Pass();

    JObject entry = Assert.Single(Of("blocks"));
    JObject cell = Assert.Single(entry["cells"]!.Cast<JObject>());
    Assert.Equal("fluid", (string?)cell["layer"]);
    Assert.Equal("air", (string?)cell["old"]);
    Assert.Equal("game:water-still-7", (string?)cell["new"]);
    Assert.Equal(new[] { 1, 0, 0 }, cell["at"]!.Select(t => (int)t));
    Assert.NotNull(entry["costMs"]);
  }

  [Fact]
  public void A_chunk_the_game_did_not_mark_is_not_read()
  {
    _rig.Begin();
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Pass(3);

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void A_marked_chunk_with_no_change_writes_nothing()
  {
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Begin();
    _rig.Dirty(A);
    _rig.Pass();

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void Changes_in_one_pass_share_one_entry()
  {
    _rig.Begin();
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Put(B, "game:rock-basalt", 902);
    _rig.PutFluid(new BlockPos(103, 64, 200), "game:water-still-7", 903);
    _rig.Dirty(A);
    _rig.Pass();

    JObject entry = Assert.Single(Of("blocks"));
    Assert.Equal(3, ((JArray)entry["cells"]!).Count);
  }

  [Fact]
  public void The_cell_of_a_place_action_is_not_reported_and_its_neighbour_is()
  {
    _rig.Begin();
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Put(B, "game:rock-basalt", 902);
    _rig.RaisePlaced(A);
    _rig.Dirty(A);
    _rig.Pass();

    JObject cell = Assert.Single(
      Assert.Single(Of("blocks"))["cells"]!.Cast<JObject>()
    );
    Assert.Equal(new[] { 2, 0, 0 }, cell["at"]!.Select(t => (int)t));
  }

  [Fact]
  public void A_second_action_at_an_already_touched_cell_is_still_own()
  {
    _rig.Begin();
    _rig.Put(A, "game:rock-granite", 901);
    _rig.RaisePlaced(A);
    _rig.Dirty(A);
    _rig.Pass();
    _rig.Put(A, "game:rock-basalt", 902);
    _rig.RaisePlaced(A);
    _rig.Dirty(A);
    _rig.Pass();

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void The_cell_of_an_open_use_is_own_until_the_use_ends()
  {
    _rig.Begin();
    _rig.Player.Entity.Controls.HandUse = EnumHandInteract.BlockInteract;
    _rig.World.Api.Event.DidUseBlock += Raise.Event<BlockUsedDelegate>(
      _rig.Player,
      RecorderRig.Sel(A)
    );
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Dirty(A);
    _rig.Pass();

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void A_cell_outside_the_box_in_a_box_chunk_writes_nothing()
  {
    _rig.Begin();
    _rig.Put(new BlockPos(117, 64, 200), "game:rock-granite", 901);
    _rig.Put(new BlockPos(100, 64, 217), "game:rock-granite", 901);
    _rig.Put(new BlockPos(100, 81, 200), "game:rock-granite", 901);
    _rig.Dirty(A);
    _rig.Pass();

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void A_cell_below_the_box_in_a_neighbouring_chunk_writes_nothing()
  {
    _rig.Begin();
    foreach (
      BlockPos at in new BlockPos[]
      {
        new(83, 64, 200),
        new(100, 55, 200),
        new(100, 64, 183),
      }
    )
    {
      _rig.Put(at, "game:rock-granite", 901);
      _rig.Dirty(at);
    }
    _rig.Pass();

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void An_entry_holds_256_cells_and_counts_the_rest_once()
  {
    _rig.Begin();
    for (int i = 0; i < 300; i++)
      _rig.Put(Grid(i), "game:rock-granite", 901);
    _rig.Dirty(A);
    _rig.Pass();
    _rig.Dirty(A);
    _rig.Pass();

    JObject entry = Assert.Single(Of("blocks"));
    Assert.Equal(256, ((JArray)entry["cells"]!).Count);
    Assert.Equal(44, (int)entry["truncated"]!);
  }

  [Fact]
  public void A_newly_loaded_chunk_is_rebaselined_without_an_entry()
  {
    _rig.Begin();
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Dirty(A, EnumChunkDirtyReason.NewlyLoaded);
    _rig.Pass();
    _rig.Dirty(A);
    _rig.Pass();

    Assert.Empty(Of("blocks"));
  }

  [Fact]
  public void Touched_only_reports_a_touched_cell_and_no_other()
  {
    _rig.Begin("touched");
    _rig.Put(A, "game:rock-granite", 901);
    _rig.RaisePlaced(A);
    _rig.Dirty(A);
    _rig.Pass();
    _rig.Put(A, "game:rock-basalt", 902);
    _rig.Put(B, "game:rock-basalt", 902);
    _rig.Dirty(A);
    _rig.Pass();

    JObject cell = Assert.Single(
      Assert.Single(Of("blocks"))["cells"]!.Cast<JObject>()
    );
    Assert.Equal(new[] { 1, 0, 0 }, cell["at"]!.Select(t => (int)t));
    Assert.Equal("game:rock-basalt", (string?)cell["new"]);
  }

  [Fact]
  public void The_recording_total_caps_blocks_and_the_stop_counts_the_rest()
  {
    _rig.Begin();
    for (int pass = 0; pass < 90; pass++)
    {
      for (int i = 0; i < 256; i++)
        _rig.Put(Grid(i), "game:rock-granite", 1000 + pass);
      _rig.Dirty(A);
      _rig.Pass();
    }
    _rig.System.Stop(_rig.Player);

    List<JObject> entries = Of("blocks").ToList();
    Assert.Equal(20000, entries.Sum(e => ((JArray)e["cells"]!).Count));
    JObject capped = Assert.Single(entries, e => e["capped"] != null);
    Assert.Equal("recording", (string?)capped["capped"]);
    Assert.Same(capped, entries.Last());
    Assert.Equal(3040, (int)Of("stop").Single()["truncated"]!["blocks"]!);
  }

  [Fact]
  public void A_stop_with_nothing_left_out_has_no_truncated()
  {
    _rig.Begin();
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Dirty(A);
    _rig.Pass();
    _rig.System.Stop(_rig.Player);

    Assert.Null(Of("stop").Single()["truncated"]);
  }

  [Fact]
  public void The_scan_summary_counts_the_passes_that_wrote_nothing()
  {
    _rig.Begin();
    _rig.Pass(4);
    _rig.Put(A, "game:rock-granite", 901);
    _rig.Dirty(A);
    _rig.Pass();
    _rig.System.Stop(_rig.Player);

    JObject scan = (JObject)Summary()["scanMs"]!;
    Assert.Equal(5, (int)scan["samples"]!);
    Assert.True((double)scan["worst"]! >= (double)scan["mean"]!);
  }

  [Fact]
  public void A_spawned_item_in_the_box_writes_its_code_count_and_place()
  {
    _rig.Begin();
    EntityItem item = _rig.ItemEntity(101.5, 65, 200.5, "game:ore-iron", 3, 77);
    _rig.RaiseSpawned(item);
    _rig.Pass();

    JObject row = Assert.Single(
      Assert.Single(Of("items"))["spawned"]!.Cast<JObject>()
    );
    Assert.Equal("game:ore-iron", (string?)row["code"]);
    Assert.Equal(3, (int)row["count"]!);
    Assert.Equal(77, (long)row["id"]!);
    Assert.Equal(new[] { 1.5, 1, 0.5 }, row["at"]!.Select(t => (double)t));
  }

  [Fact]
  public void An_entity_that_is_not_an_item_writes_nothing()
  {
    _rig.Begin();
    Entity other = Substitute.For<Entity>();
    other.Pos.SetPos(101.5, 65, 200.5);
    _rig.RaiseSpawned(other);
    _rig.Pass();

    Assert.Empty(Of("items"));
  }

  [Fact]
  public void An_item_outside_the_box_writes_nothing()
  {
    _rig.Begin();
    _rig.RaiseSpawned(
      _rig.ItemEntity(300.5, 65, 200.5, "game:ore-iron", 1, 78)
    );
    _rig.Pass();

    Assert.Empty(Of("items"));
  }

  [Fact]
  public void A_despawned_item_carries_the_reason()
  {
    _rig.Begin();
    EntityItem item = _rig.ItemEntity(101.5, 65, 200.5, "game:ore-iron", 2, 79);
    _rig.RaiseDespawned(item, EnumDespawnReason.PickedUp);
    _rig.Pass();

    JObject row = Assert.Single(
      Assert.Single(Of("items"))["despawned"]!.Cast<JObject>()
    );
    Assert.Equal("PickedUp", (string?)row["reason"]);
  }

  [Fact]
  public void An_idle_pass_writes_no_items_entry()
  {
    _rig.Begin();
    _rig.Pass(3);

    Assert.Empty(Of("items"));
  }

  [Fact]
  public void Touched_only_writes_no_items()
  {
    _rig.Begin("touched");
    _rig.RaiseSpawned(
      _rig.ItemEntity(101.5, 65, 200.5, "game:ore-iron", 1, 80)
    );
    _rig.Pass();

    Assert.Empty(Of("items"));
  }

  [Fact]
  public void An_items_entry_holds_64_rows_and_counts_the_rest()
  {
    _rig.Begin();
    for (int i = 0; i < 70; i++)
      _rig.RaiseSpawned(
        _rig.ItemEntity(101.5, 65, 200.5, "game:ore-iron", 1, 100 + i)
      );
    _rig.Pass();
    _rig.System.Stop(_rig.Player);

    JObject entry = Assert.Single(Of("items"));
    Assert.Equal(64, ((JArray)entry["spawned"]!).Count);
    Assert.Equal(6, (int)entry["truncated"]!);
    Assert.Equal(6, (int)Of("stop").Single()["truncated"]!["items"]!);
  }
}
#endif
