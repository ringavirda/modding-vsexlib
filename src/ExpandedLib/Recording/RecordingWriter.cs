#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace ExpandedLib.Recording;

/// <summary>Writes a recording as one zip: <c>recording.json</c> and <c>shots/001.jpg</c>...</summary>
internal static class RecordingWriter
{
  public const string JsonName = "recording.json";
  public const string ShotFolder = "shots/";

  /// <summary>The world part of the file name: the server header's <c>world</c>, else the first 8
  /// characters of <paramref name="savegameId"/>, else <c>world</c>. Only <c>[A-Za-z0-9-]</c> survive.</summary>
  public static string WorldName(RecordingDocument doc, string? savegameId)
  {
    string name = Sanitise((string?)doc.Server?["world"]);
    if (name.Length == 0 && savegameId != null)
      name = Sanitise(savegameId.Length > 8 ? savegameId[..8] : savegameId);
    return name.Length == 0 ? "world" : name;
  }

  /// <summary>Drops every character outside <c>[A-Za-z0-9-]</c>.</summary>
  public static string Sanitise(string? text) =>
    new(
      (text ?? "")
        .Where(c =>
          c
            is (>= 'a' and <= 'z')
              or (>= 'A' and <= 'Z')
              or (>= '0' and <= '9')
              or '-'
        )
        .ToArray()
    );

  /// <summary>Writes <c>&lt;folder&gt;/&lt;world&gt;-&lt;yyyyMMdd-HHmmss&gt;.zip</c>, appending <c>-2</c>,
  /// <c>-3</c>... to the stem when the name is taken, and creating <paramref name="folder"/>.</summary>
  /// <param name="world">The already sanitised world part, see <see cref="WorldName"/>.</param>
  /// <param name="shots">JPEG bytes in order, stored as <c>shots/001.jpg</c> upward.</param>
  /// <param name="at">The local time in the name; null reads the clock.</param>
  /// <returns>The full path written.</returns>
  public static string Write(
    string folder,
    string world,
    RecordingDocument doc,
    IReadOnlyList<byte[]> shots,
    DateTime? at = null
  ) =>
    Write(
      folder,
      world,
      doc,
      shots.Select(
        (bytes, i) =>
          (
            $"{i + 1:000}.jpg",
            (Action<Stream>)(s => s.Write(bytes, 0, bytes.Length))
          )
      ),
      at
    );

  /// <summary>Writes the zip like <see cref="Write(string, string, RecordingDocument, IReadOnlyList{byte[]}, DateTime?)"/>
  /// with the pictures read from files.</summary>
  /// <param name="shotFiles">Paths of JPEG files, each stored as <c>shots/&lt;file name&gt;</c>.</param>
  public static string WriteFiles(
    string folder,
    string world,
    RecordingDocument doc,
    IReadOnlyList<string> shotFiles,
    DateTime? at = null
  ) =>
    Write(
      folder,
      world,
      doc,
      shotFiles
        .Order(StringComparer.Ordinal)
        .Select(path =>
          (
            Path.GetFileName(path),
            (Action<Stream>)(
              s =>
              {
                using FileStream file = File.OpenRead(path);
                file.CopyTo(s);
              }
            )
          )
        ),
      at
    );

  private static string Write(
    string folder,
    string world,
    RecordingDocument doc,
    IEnumerable<(string Name, Action<Stream> Copy)> shots,
    DateTime? at
  )
  {
    Directory.CreateDirectory(folder);
    string stem = $"{world}-{(at ?? DateTime.Now):yyyyMMdd-HHmmss}";
    string path = Path.Combine(folder, stem + ".zip");
    for (int n = 2; File.Exists(path); n++)
      path = Path.Combine(folder, $"{stem}-{n}.zip");

    using var file = new FileStream(path, FileMode.Create);
    using var zip = new ZipArchive(file, ZipArchiveMode.Create);
    using (
      var w = new StreamWriter(
        zip.CreateEntry(JsonName).Open(),
        new UTF8Encoding(false)
      )
    )
    {
      using var json = new JsonTextWriter(w) { Formatting = Formatting.None };
      doc.ToJson().WriteTo(json);
    }
    foreach ((string name, Action<Stream> copy) in shots)
    {
      using Stream s = zip.CreateEntry(ShotFolder + name).Open();
      copy(s);
    }
    return path;
  }
}
#endif
