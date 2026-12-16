#if GAME_GE_1_22
using System;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.DevTools;

/// <summary>The collector's totals and the host's memory, in bytes, as of one reading.</summary>
/// <param name="HeapBytes">The heap size after the last collection.</param>
/// <param name="LoadBytes">The memory load of the host.</param>
/// <param name="HighLoadBytes">The load at which the collector turns aggressive.</param>
/// <param name="AvailableBytes">The memory the collector may use.</param>
internal readonly record struct GcMemory(
  long HeapBytes,
  long LoadBytes,
  long HighLoadBytes,
  long AvailableBytes
);

/// <summary>Where the recorder reads the garbage collector; replaced in tests.</summary>
internal interface IGcSource
{
  /// <summary>The time the collector has paused the process since it started.</summary>
  TimeSpan TotalPause { get; }

  /// <summary>The generation 2 collections since the process started.</summary>
  int Gen2Count { get; }

  /// <summary>Reads the memory figures; allocates, so it is called only for a stall.</summary>
  GcMemory Memory();
}

internal sealed class RuntimeGcSource : IGcSource
{
  public TimeSpan TotalPause => GC.GetTotalPauseDuration();

  public int Gen2Count => GC.CollectionCount(2);

  public GcMemory Memory()
  {
    GCMemoryInfo info = GC.GetGCMemoryInfo();
    return new GcMemory(
      info.HeapSizeBytes,
      info.MemoryLoadBytes,
      info.HighMemoryLoadThresholdBytes,
      info.TotalAvailableMemoryBytes
    );
  }
}

/// <summary>Tells a long tick that the collector caused from one that it did not: keeps the collector's totals
/// as of the tick before and writes a <c>stall</c> entry's fields for a tick over <see cref="ThresholdMs"/>.</summary>
internal sealed class RecorderStalls(IGcSource source)
{
  /// <summary>A tick longer than this, in milliseconds, is a stall.</summary>
  public const double ThresholdMs = 500;

  private const double BytesPerMb = 1024.0 * 1024.0;

  private TimeSpan lastPause = source.TotalPause;
  private int lastGen2 = source.Gen2Count;

  /// <summary>Takes one tick; call it on every tick so the differences span exactly one.</summary>
  /// <param name="tickMs">The tick's length in milliseconds.</param>
  /// <returns>Null for a tick of <see cref="ThresholdMs"/> or less. Otherwise the fields of a <c>stall</c> entry:
  /// <c>tickMs</c>; <c>pauseMs</c> and <c>gen2</c>, the collector's pause and generation 2 collections since the
  /// tick before; <c>heapMb</c>, <c>loadMb</c>, <c>highLoadMb</c> and <c>availableMb</c>, rounded to whole
  /// megabytes.</returns>
  public JObject? Take(double tickMs)
  {
    TimeSpan pause = source.TotalPause;
    int gen2 = source.Gen2Count;
    TimeSpan pauseSince = pause - lastPause;
    int gen2Since = gen2 - lastGen2;
    lastPause = pause;
    lastGen2 = gen2;
    if (tickMs <= ThresholdMs)
      return null;
    GcMemory memory = source.Memory();
    return new JObject
    {
      ["tickMs"] = Math.Round(tickMs, 3),
      ["pauseMs"] = Math.Round(pauseSince.TotalMilliseconds, 3),
      ["gen2"] = gen2Since,
      ["heapMb"] = Mb(memory.HeapBytes),
      ["loadMb"] = Mb(memory.LoadBytes),
      ["highLoadMb"] = Mb(memory.HighLoadBytes),
      ["availableMb"] = Mb(memory.AvailableBytes),
    };
  }

  private static long Mb(long bytes) => (long)Math.Round(bytes / BytesPerMb);

  /// <summary>The collector's mode and whether a debugger is attached, for a recording's header.</summary>
  /// <returns>An object with <c>gc</c> (<c>server</c> or <c>workstation</c>), <c>concurrent</c> and
  /// <c>debugger</c>.</returns>
  public static JObject Runtime() =>
    new()
    {
      ["gc"] = System.Runtime.GCSettings.IsServerGC ? "server" : "workstation",
      ["concurrent"] =
        !AppContext.TryGetSwitch("System.GC.Concurrent", out bool concurrent)
        || concurrent,
      ["debugger"] = System.Diagnostics.Debugger.IsAttached,
    };
}
#endif
