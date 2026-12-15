#if GAME_GE_1_22
using System;
using System.Linq;
using System.Reflection;
using NSubstitute;
using ExpandedLib.DevTools;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the stall entry: a tick over 500 ms writes the collector's pause and generation 2 collections
/// since the tick before and the memory figures, on both halves; a shorter tick writes none. Fails when the
/// threshold is dropped or when totals are written in place of differences.</summary>
public sealed class RecorderStallTests : IDisposable
{
  private const long Mb = 1024 * 1024;

  private sealed class FakeGc : IGcSource
  {
    public TimeSpan TotalPause { get; set; }
    public int Gen2Count { get; set; }

    public GcMemory Memory() =>
      new(2048 * Mb, 60 * 1024 * Mb, 58 * 1024 * Mb, 64 * 1024 * Mb);
  }

  private readonly RecorderRig _rig = new();
  private readonly FakeGc _gc = new();

  public RecorderStallTests() => _rig.System.GcSource = _gc;

  public void Dispose() => _rig.Dispose();

  private void Tick(float dt)
  {
    _rig.World.FireBlockEntityTicks(dt);
    Action<float> client = _rig
      .World.ClientApi.Event.ReceivedCalls()
      .Where(c => c.GetMethodInfo().Name == "RegisterGameTickListener")
      .Select(c => c.GetArguments()[0])
      .OfType<Action<float>>()
      .Last();
    client(dt);
  }

  private JObject[] Stalls()
  {
    _rig.System.Stop(_rig.Player);
    return RecordingReader
      .Read(Assert.Single(_rig.Zips()))
      .Doc.Entries.Where(e => (string?)e["kind"] == "stall")
      .ToArray();
  }

  [Fact]
  public void A_long_tick_writes_the_pause_and_collections_since_the_tick_before_on_both_halves()
  {
    _rig.StartClient();
    _rig.Begin();
    _gc.TotalPause = TimeSpan.FromMilliseconds(4000);
    _gc.Gen2Count = 7;
    Tick(0.1f);
    _gc.TotalPause = TimeSpan.FromMilliseconds(7310);
    _gc.Gen2Count = 8;

    Tick(3.34f);

    JObject[] stalls = Stalls();
    Assert.Equal(2, stalls.Length);
    foreach (JObject stall in stalls)
    {
      Assert.Equal(3340, (double)stall["tickMs"]!, 1);
      Assert.Equal(3310, (double)stall["pauseMs"]!, 1);
      Assert.Equal(1, (int)stall["gen2"]!);
      Assert.Equal(2048, (long)stall["heapMb"]!);
      Assert.Equal(61440, (long)stall["loadMb"]!);
      Assert.Equal(59392, (long)stall["highLoadMb"]!);
      Assert.Equal(65536, (long)stall["availableMb"]!);
    }
  }

  [Fact]
  public void A_tick_of_500_ms_or_less_writes_no_stall()
  {
    _rig.StartClient();
    _rig.Begin();
    _gc.TotalPause = TimeSpan.FromMilliseconds(400);

    Tick(0.5f);
    Tick(0.1f);

    Assert.Empty(Stalls());
  }

  [Fact]
  public void The_header_names_the_collector_mode_and_the_debugger()
  {
    _rig.StartClient();
    _rig.Begin();
    _rig.System.Stop(_rig.Player);

    var doc = RecordingReader.Read(Assert.Single(_rig.Zips())).Doc;

    foreach (JObject header in new[] { doc.Client, doc.Server! })
    {
      var runtime = (JObject)header["runtime"]!;
      Assert.Contains(
        (string?)runtime["gc"],
        new[] { "server", "workstation" }
      );
      Assert.Equal(JTokenType.Boolean, runtime["concurrent"]!.Type);
      Assert.Equal(JTokenType.Boolean, runtime["debugger"]!.Type);
    }
  }
}
#endif
