#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Recording;

/// <summary>Joins the parts of a server half's entries, which may arrive in any order, into the
/// entries in sequence order. Holds no API; one instance serves one recording at a time.</summary>
internal sealed class RecordingAssembler
{
  private readonly Dictionary<
    int,
    SortedDictionary<int, RecorderEntryPacket>
  > held = [];
  private string? recordingId;

  /// <summary>Starts collecting for <paramref name="id"/>, discarding what was held.</summary>
  public void Begin(string id)
  {
    held.Clear();
    recordingId = id;
  }

  /// <summary>Takes a part when its recording is the one begun and not yet finished.</summary>
  /// <returns>False when the part was dropped.</returns>
  public bool Add(RecorderEntryPacket packet)
  {
    if (recordingId == null || packet.RecordingId != recordingId)
      return false;
    if (!held.TryGetValue(packet.Seq, out var parts))
      held[packet.Seq] = parts = [];
    parts[packet.Part] = packet;
    return true;
  }

  /// <summary>Ends the recording and yields its complete entries by ascending sequence number; an
  /// entry missing a part is left out. Later parts of this id are dropped.</summary>
  public IReadOnlyList<JObject> Finish()
  {
    var entries = new List<JObject>();
    foreach (var (_, parts) in held.OrderBy(p => p.Key))
    {
      int count = parts.Values.First().Parts;
      if (parts.Count != count)
        continue;
      var json = new StringBuilder();
      foreach (RecorderEntryPacket part in parts.Values)
        json.Append(part.Json);
      entries.Add(JObject.Parse(json.ToString()));
    }
    held.Clear();
    recordingId = null;
    return entries;
  }
}
#endif
