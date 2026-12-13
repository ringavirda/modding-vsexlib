#if GAME_GE_1_22
using System.ComponentModel;
using System;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.DevTools;

/// <summary>Where a session writes its entries. Safe from any thread.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRecordingSink
{
  /// <summary>Writes one entry. The sink takes <paramref name="fields"/> over: it puts <c>kind</c> and <c>t</c>
  /// (ms since the half started, stamped at this call) in front and <c>costMs</c> at the end; the caller keeps no
  /// reference to it. On a client the entry is added at once; on a server it is queued and sent on the next
  /// listener pass, before the log lines. A write after the half stopped is dropped.</summary>
  /// <param name="kind">The entry kind; a kind of the provider's own, not one the recorder writes.</param>
  /// <param name="fields">The entry's fields, without kind, t or costMs.</param>
  /// <param name="started">Stopwatch.GetTimestamp() taken before the caller began building the entry, so costMs
  /// counts the caller's work; 0 counts only the sink's.</param>
  /// <exception cref="ArgumentException">kind is null or empty, or fields already holds kind, t or costMs.</exception>
  /// <exception cref="ArgumentNullException">fields is null.</exception>
  void Write(string kind, JObject fields, long started = 0);
}
#endif
