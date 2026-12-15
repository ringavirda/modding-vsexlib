using System;
using System.Diagnostics;
using Vintagestory.API.Common;

namespace ExpandedLib.DevTools;

/// <summary>The clock both halves of a recording stamp their entries from. It runs while the game is paused,
/// as the world's elapsed time does not; a test world answers it from its own clock through
/// <see cref="OverrideKey"/>.</summary>
internal sealed class RecordingClock {
  /// <summary>The object cache key under which a <see cref="Func{TResult}"/> of milliseconds replaces the real
  /// clock.</summary>
  internal const string OverrideKey = "exlib:recordingclock";

  private static readonly long Origin = Stopwatch.GetTimestamp();

  private readonly ICoreAPI _api;
  private readonly long _start;

  internal RecordingClock(ICoreAPI api) {
    _api = api;
    _start = Read();
  }

  /// <summary>Milliseconds since the clock was made.</summary>
  internal long Now => Read() - _start;

  private long Read() =>
    _api.ObjectCache.TryGetValue(OverrideKey, out object? source)
    && source is Func<long> read
      ? read()
      : (long)Stopwatch.GetElapsedTime(Origin).TotalMilliseconds;
}
