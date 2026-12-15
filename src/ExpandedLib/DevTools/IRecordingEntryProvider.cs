#if GAME_GE_1_22
using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.Common;

namespace ExpandedLib.DevTools;

/// <summary>Writes a mod's entries into a recording. Registered per API with
/// <see cref="RecordingProviders.Add(ICoreAPI, IRecordingEntryProvider)"/>; each recording half asks every
/// provider for a session when it starts.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRecordingEntryProvider
{
  /// <summary>Opens the provider's session for one recording half. Main thread, at the half's start, after its
  /// header is written. The session is disposed when the half stops or its player leaves.</summary>
  /// <param name="api">The half's side: a server API for the server half, a client API for the client half.</param>
  /// <param name="sink">Where the session writes its entries; valid until the session is disposed.</param>
  /// <returns>The session; null when the provider has nothing to record on this side.</returns>
  IRecordingSession? Begin(ICoreAPI api, IRecordingSink sink);

  /// <summary>The block code domains whose block entity trees the half tracks (the <c>tree</c> entry). The half
  /// tracks the union over every provider, taken once at its start; with none it tracks no tree.</summary>
  /// <param name="api">The half's side: a server API for the server half, a client API for the client half.</param>
  /// <returns>Domains; empty by default. Never null.</returns>
  IEnumerable<string> TrackedDomains(ICoreAPI api) => [];
}
#endif
