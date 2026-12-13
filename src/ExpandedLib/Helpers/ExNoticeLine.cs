namespace ExpandedLib.Helpers;

/// <summary>The notice line a client is showing: its text and the time it was set.</summary>
internal sealed class ExNoticeLine {
  /// <summary>Milliseconds a line stays, as the game's error line does.</summary>
  internal const long ShownMs = 5000;

  private string? _text;
  private long _setAtMs;

  /// <summary>The code the showing line was sent under, null before the first.</summary>
  internal string? Code { get; private set; }

  /// <summary>Replaces the showing line, restarting its time.</summary>
  /// <param name="nowMs">The client's in-world elapsed milliseconds.</param>
  internal void Set(string code, string text, long nowMs) {
    Code = code;
    _text = text;
    _setAtMs = nowMs;
  }

  /// <summary>Removes the showing line.</summary>
  internal void Clear() => _text = null;

  /// <summary>The line to draw at <paramref name="nowMs"/>, null when none was set or it has run out.</summary>
  internal string? TextAt(long nowMs) =>
    _text != null && nowMs - _setAtMs < ShownMs ? _text : null;
}
