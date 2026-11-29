#if GAME_GE_1_22
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Recording;

/// <summary>The content of one recording file's <c>recording.json</c>: the headers of each half, the
/// schematic of the area, and the entries in the order they arrived.</summary>
internal sealed class RecordingDocument
{
  public const int Format = 1;

  /// <summary>The client half's header.</summary>
  public JObject Client { get; set; } = [];

  /// <summary>The server half's header; null for a <c>.exmod</c> recording.</summary>
  public JObject? Server { get; set; }

  /// <summary>The packed schematic of the recorded area; null for a <c>.exmod</c> recording.</summary>
  public JObject? Schematic { get; set; }

  /// <summary>Every entry, each with <c>kind</c>, <c>t</c> and <c>costMs</c>.</summary>
  public List<JObject> Entries { get; } = [];

  public JObject ToJson()
  {
    var headers = new JObject { ["client"] = Client };
    if (Server != null)
      headers["server"] = Server;
    var root = new JObject { ["format"] = Format, ["headers"] = headers };
    if (Schematic != null)
      root["schematic"] = Schematic;
    root["entries"] = new JArray(Entries);
    return root;
  }

  public static RecordingDocument FromJson(JObject root)
  {
    var headers = (JObject)root["headers"]!;
    var doc = new RecordingDocument
    {
      Client = (JObject)headers["client"]!,
      Server = headers["server"] as JObject,
      Schematic = root["schematic"] as JObject,
    };
    foreach (JToken entry in (JArray)root["entries"]!)
      doc.Entries.Add((JObject)entry);
    return doc;
  }
}
#endif
