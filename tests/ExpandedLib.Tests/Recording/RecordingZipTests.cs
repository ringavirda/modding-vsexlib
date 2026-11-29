#if GAME_GE_1_22
using System;
using System.IO;
using ExpandedLib.Recording;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins <see cref="RecordingWriter"/> and <see cref="RecordingReader"/>: the file's content, its
/// world part and its clash suffix. Fails when the clash suffix is dropped.</summary>
public sealed class RecordingZipTests : IDisposable
{
  private static readonly DateTime Stamp = new(2026, 11, 29, 14, 5, 9);
  private readonly string folder = Path.Combine(
    Path.GetTempPath(),
    "exlib-rec-" + Guid.NewGuid().ToString("N")
  );

  public void Dispose()
  {
    if (Directory.Exists(folder))
      Directory.Delete(folder, true);
  }

  private static RecordingDocument Doc(string? world)
  {
    var doc = new RecordingDocument
    {
      Client = new JObject { ["side"] = "client" },
    };
    if (world != null)
    {
      doc.Server = new JObject { ["world"] = world };
      doc.Schematic = new JObject { ["blocks"] = 3 };
    }
    doc.Entries.Add(
      new JObject
      {
        ["kind"] = "mark",
        ["t"] = 10L,
        ["costMs"] = 0.5,
      }
    );
    doc.Entries.Add(
      new JObject
      {
        ["kind"] = "stop",
        ["t"] = 20L,
        ["costMs"] = 0.125,
      }
    );
    return doc;
  }

  [Fact]
  public void Round_trip_keeps_headers_schematic_entries_and_shots_in_order()
  {
    byte[][] shots =
    [
      [1, 2, 3],
      [4, 5],
    ];

    string path = RecordingWriter.Write(
      folder,
      "w",
      Doc("Alpha"),
      shots,
      Stamp
    );
    var (doc, read) = RecordingReader.Read(path);

    Assert.Equal("client", (string?)doc.Client["side"]);
    Assert.Equal("Alpha", (string?)doc.Server!["world"]);
    Assert.Equal(3, (int)doc.Schematic!["blocks"]!);
    Assert.Equal(
      ["mark", "stop"],
      doc.Entries.ConvertAll(e => (string)e["kind"]!)
    );
    Assert.Equal(0.125, (double)doc.Entries[1]["costMs"]!);
    Assert.Equal(2, read.Count);
    Assert.Equal(shots[0], read[0]);
    Assert.Equal(shots[1], read[1]);
  }

  [Fact]
  public void File_is_named_world_and_local_time_and_shots_are_numbered_from_001()
  {
    string path = RecordingWriter.Write(
      folder,
      "Alpha",
      Doc("Alpha"),
      [
        [9],
      ],
      Stamp
    );

    Assert.Equal("Alpha-20261129-140509.zip", Path.GetFileName(path));
    using var zip = System.IO.Compression.ZipFile.OpenRead(path);
    Assert.NotNull(zip.GetEntry("shots/001.jpg"));
    Assert.NotNull(zip.GetEntry("recording.json"));
  }

  [Fact]
  public void Document_without_server_has_no_server_header_or_schematic()
  {
    string path = RecordingWriter.Write(folder, "w", Doc(null), [], Stamp);

    var root = JObject.Parse(
      new System.IO.StreamReader(
        System
          .IO.Compression.ZipFile.OpenRead(path)
          .GetEntry("recording.json")!
          .Open()
      ).ReadToEnd()
    );
    Assert.Equal(1, (int)root["format"]!);
    Assert.Null(root["headers"]!["server"]);
    Assert.Null(root["schematic"]);
  }

  [Fact]
  public void World_name_comes_from_the_server_header()
  {
    Assert.Equal(
      "MyWorld1-x",
      RecordingWriter.WorldName(Doc("My World! 1-x"), "abcdef0123456789")
    );
  }

  [Fact]
  public void World_name_without_a_server_header_is_the_first_eight_of_the_savegame_id()
  {
    Assert.Equal(
      "abcdef01",
      RecordingWriter.WorldName(Doc(null), "abcdef0123456789")
    );
  }

  [Fact]
  public void World_name_that_sanitises_to_empty_falls_back_to_the_savegame_prefix_then_world()
  {
    Assert.Equal("abcd", RecordingWriter.WorldName(Doc("***"), "ab_cd"));
    Assert.Equal("world", RecordingWriter.WorldName(Doc(null), ""));
    Assert.Equal("world", RecordingWriter.WorldName(Doc(null), null));
  }

  [Fact]
  public void Clash_appends_dash_two_then_dash_three()
  {
    string first = RecordingWriter.Write(folder, "w", Doc(null), [], Stamp);
    string second = RecordingWriter.Write(folder, "w", Doc(null), [], Stamp);
    string third = RecordingWriter.Write(folder, "w", Doc(null), [], Stamp);

    Assert.Equal("w-20261129-140509.zip", Path.GetFileName(first));
    Assert.Equal("w-20261129-140509-2.zip", Path.GetFileName(second));
    Assert.Equal("w-20261129-140509-3.zip", Path.GetFileName(third));
  }
}
#endif
