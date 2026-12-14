using ProtoBuf;

namespace ExpandedLib.Helpers;

/// <summary>A notice line sent to one client.</summary>
[ProtoContract]
internal sealed class ExNoticePacket {
  [ProtoMember(1)]
  public string Code = string.Empty;

  [ProtoMember(2)]
  public string Text = string.Empty;
}
