#if GAME_GE_1_22
using System.Linq;
using ExpandedLib.Recording;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins <see cref="RecordingAssembler"/> and <see cref="RecorderEntryPacket.Split"/>. Fails when parts
/// are joined in arrival order.</summary>
public sealed class RecorderAssemblerTests
{
  private static string Json(int seq, int padding) =>
    new JObject
    {
      ["kind"] = "action",
      ["seq"] = seq,
      ["pad"] = new string('x', padding),
    }.ToString(Newtonsoft.Json.Formatting.None);

  // Fails when the cut is made plain, splitting a surrogate pair across two parts.
  [Fact]
  public void A_cut_never_lands_between_the_halves_of_a_surrogate_pair()
  {
    string json =
      new string('a', RecorderEntryPacket.MaxPartChars - 1)
      + "\U0001F600"
      + "tail";

    var parts = RecorderEntryPacket.Split("id", 1, json);

    Assert.Equal(2, parts.Count);
    Assert.All(parts, p => Assert.Equal(2, p.Parts));
    Assert.Equal(json, string.Concat(parts.Select(p => p.Json)));
    Assert.False(char.IsHighSurrogate(parts[0].Json[^1]));
    Assert.False(char.IsLowSurrogate(parts[1].Json[0]));
  }

  [Fact]
  public void Split_cuts_at_the_part_limit_and_numbers_parts_from_zero()
  {
    string json = new('a', RecorderEntryPacket.MaxPartChars * 2 + 5);

    var parts = RecorderEntryPacket.Split("id", 7, json);

    Assert.Equal(3, parts.Count);
    Assert.Equal([0, 1, 2], parts.Select(p => p.Part));
    Assert.All(parts, p => Assert.Equal(3, p.Parts));
    Assert.All(parts, p => Assert.Equal(7, p.Seq));
    Assert.Equal(json, string.Concat(parts.Select(p => p.Json)));
    Assert.Equal(5, parts[2].Json.Length);
  }

  [Fact]
  public void Parts_arriving_out_of_order_join_into_entries_in_seq_order()
  {
    var assembler = new RecordingAssembler();
    assembler.Begin("id");
    var big = RecorderEntryPacket.Split("id", 2, Json(2, 150000));
    var small = RecorderEntryPacket.Split("id", 1, Json(1, 3));
    Assert.Equal(3, big.Count);

    foreach (var p in new[] { big[2], small[0], big[0], big[1] })
      Assert.True(assembler.Add(p));
    var entries = assembler.Finish();

    Assert.Equal([1, 2], entries.Select(e => (int)e["seq"]!));
    Assert.Equal(150000, ((string)entries[1]["pad"]!).Length);
  }

  [Fact]
  public void A_part_of_a_foreign_or_finished_recording_is_dropped()
  {
    var assembler = new RecordingAssembler();
    assembler.Begin("id");

    Assert.False(
      assembler.Add(RecorderEntryPacket.Split("other", 1, Json(1, 1))[0])
    );
    Assert.True(
      assembler.Add(RecorderEntryPacket.Split("id", 2, Json(2, 1))[0])
    );
    var entries = assembler.Finish();

    Assert.Equal([2], entries.Select(e => (int)e["seq"]!));
    Assert.False(
      assembler.Add(RecorderEntryPacket.Split("id", 3, Json(3, 1))[0])
    );
  }

  [Fact]
  public void A_part_before_any_recording_begins_is_dropped()
  {
    Assert.False(
      new RecordingAssembler().Add(
        RecorderEntryPacket.Split("id", 1, Json(1, 1))[0]
      )
    );
  }

  [Fact]
  public void An_entry_missing_a_part_is_left_out()
  {
    var assembler = new RecordingAssembler();
    assembler.Begin("id");
    var big = RecorderEntryPacket.Split("id", 1, Json(1, 100000));
    assembler.Add(big[0]);
    assembler.Add(RecorderEntryPacket.Split("id", 2, Json(2, 1))[0]);

    Assert.Equal([2], assembler.Finish().Select(e => (int)e["seq"]!));
  }
}
#endif
