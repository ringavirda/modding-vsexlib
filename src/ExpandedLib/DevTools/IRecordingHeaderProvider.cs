#if GAME_GE_1_22
using System.ComponentModel;
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.DevTools;

/// <summary>Adds a mod's part to a recording's header. Registered per API with
/// <see cref="RecordingProviders.Add(ICoreAPI, IRecordingHeaderProvider)"/>; read once at the start of each
/// recording half, on the main thread.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRecordingHeaderProvider
{
  /// <summary>The mod ids whose builds, Harmony patches and JSON patches the header lists. The header lists the
  /// union over every provider, in registration order, duplicates dropped; with no provider those three
  /// sections are empty.</summary>
  /// <param name="api">The half's side: a server API for the server half, a client API for the client half.</param>
  /// <returns>Mod ids; empty for none. Never null.</returns>
  IEnumerable<string> Owners(ICoreAPI api);

  /// <summary>Header sections of the provider's own, written after <c>builds</c> and before <c>harmony</c>, in the
  /// order given. The value is built when the header is written; one that throws is written as
  /// <c>{"error": message}</c>. A key the header already holds is left out and logged as a warning.</summary>
  /// <param name="api">The half's side: a server API for the server half, a client API for the client half.</param>
  /// <returns>Key and builder pairs; empty for none. Never null.</returns>
  IEnumerable<KeyValuePair<string, Func<JToken>>> Sections(ICoreAPI api);
}
#endif
