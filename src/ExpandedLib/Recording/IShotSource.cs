#if GAME_GE_1_22
using System;

namespace ExpandedLib.Recording;

/// <summary>Where a client recording gets its screenshots from.</summary>
internal interface IShotSource : IDisposable
{
  /// <summary>Asks for one screenshot of the frame being shown.</summary>
  /// <param name="completed">Called once, on any thread, with the JPEG bytes and no error, or no bytes and the
  /// reason the shot failed; and the milliseconds spent scaling and encoding off the render thread.</param>
  void Request(Action<byte[]?, string?, double> completed);
}
#endif
