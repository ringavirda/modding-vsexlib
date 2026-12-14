#if GAME_GE_1_22
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Recording;

/// <summary>Reads a file <see cref="RecordingWriter"/> wrote.</summary>
internal static class RecordingReader
{
  /// <exception cref="InvalidDataException">The zip holds no <c>recording.json</c>.</exception>
  public static (RecordingDocument Doc, IReadOnlyList<byte[]> Shots) Read(
    string path
  )
  {
    using var zip = ZipFile.OpenRead(path);
    ZipArchiveEntry json =
      zip.GetEntry(RecordingWriter.JsonName)
      ?? throw new InvalidDataException(
        $"{path} holds no {RecordingWriter.JsonName}."
      );
    JObject root;
    using (var r = new StreamReader(json.Open()))
      root = JObject.Parse(r.ReadToEnd());

    var shots = new List<byte[]>();
    foreach (
      ZipArchiveEntry e in zip
        .Entries.Where(e =>
          e.FullName.StartsWith(RecordingWriter.ShotFolder) && e.Name.Length > 0
        )
        .OrderBy(e => e.FullName, System.StringComparer.Ordinal)
    )
    {
      using var ms = new MemoryStream();
      using (Stream s = e.Open())
        s.CopyTo(ms);
      shots.Add(ms.ToArray());
    }
    return (RecordingDocument.FromJson(root), shots);
  }
}
#endif
