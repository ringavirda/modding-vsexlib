#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using ProtoBuf;

namespace ExpandedLib.Recording;

/// <summary>What a <see cref="RecorderControlPacket"/> asks of the receiving half.</summary>
internal enum RecorderOp
{
  Start = 1,
  Mark = 2,
  Stop = 3,

  /// <summary>Client to server: the client is already recording and ignored a Start.</summary>
  Refuse = 4,

  /// <summary>Server to client: the server's tick-time summary so far.</summary>
  Summary = 5,
}

/// <summary>A recording command on the <c>exlibRecorder</c> channel: server to client, except <see cref="RecorderOp.Refuse"/>.</summary>
[ProtoContract]
internal sealed class RecorderControlPacket
{
  [ProtoMember(1)]
  public RecorderOp Op;

  /// <summary>The recording's id, a <c>Guid</c> in <c>"N"</c> form.</summary>
  [ProtoMember(2)]
  public string RecordingId = string.Empty;

  /// <summary><c>all</c> or <c>touched</c>; set on <see cref="RecorderOp.Start"/>.</summary>
  [ProtoMember(3)]
  public string Choice = string.Empty;

  /// <summary>The mark's note; set on <see cref="RecorderOp.Mark"/>.</summary>
  [ProtoMember(4)]
  public string Note = string.Empty;

  /// <summary>A header as JSON: the server's at start; its tick-time summary on <see cref="RecorderOp.Summary"/>
  /// and at stop.</summary>
  [ProtoMember(5)]
  public string HeaderJson = string.Empty;
}

/// <summary>One part of one recorded entry, server to client.</summary>
[ProtoContract]
internal sealed class RecorderEntryPacket
{
  /// <summary>The most characters of entry JSON one packet carries.</summary>
  public const int MaxPartChars = 65536;

  [ProtoMember(1)]
  public string RecordingId = string.Empty;

  /// <summary>The entry's sequence number within the recording.</summary>
  [ProtoMember(2)]
  public int Seq;

  /// <summary>This part's index, 0-based.</summary>
  [ProtoMember(3)]
  public int Part;

  /// <summary>How many parts the entry has.</summary>
  [ProtoMember(4)]
  public int Parts = 1;

  [ProtoMember(5)]
  public string Json = string.Empty;

  /// <summary>Splits <paramref name="json"/> into packets of at most <see cref="MaxPartChars"/>
  /// characters, never cutting between the two halves of a surrogate pair; an empty string gives one empty
  /// part.</summary>
  public static IReadOnlyList<RecorderEntryPacket> Split(
    string recordingId,
    int seq,
    string json
  )
  {
    var packets = new List<RecorderEntryPacket>();
    int from = 0;
    do
    {
      int length = Math.Min(MaxPartChars, json.Length - from);
      if (
        from + length < json.Length
        && char.IsHighSurrogate(json[from + length - 1])
      )
        length--;
      packets.Add(
        new RecorderEntryPacket
        {
          RecordingId = recordingId,
          Seq = seq,
          Part = packets.Count,
          Json = json.Substring(from, length),
        }
      );
      from += length;
    } while (from < json.Length);
    foreach (RecorderEntryPacket packet in packets)
      packet.Parts = packets.Count;
    return packets;
  }
}
#endif
