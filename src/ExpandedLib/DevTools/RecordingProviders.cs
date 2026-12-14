#if GAME_GE_1_22
using System.ComponentModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;

namespace ExpandedLib.DevTools;

/// <summary>The recording providers of each API. A mod adds its providers from its mod system's StartServerSide
/// and StartClientSide; a recording that starts later reads them, one already running keeps the set it began
/// with.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class RecordingProviders
{
  private sealed class Lists
  {
    public readonly List<IRecordingHeaderProvider> Headers = [];
    public readonly List<IRecordingEntryProvider> Entries = [];
  }

  private static readonly ConditionalWeakTable<ICoreAPI, Lists> Tables = new();
  private static readonly object Gate = new();

  /// <summary>Adds a header provider for <paramref name="api"/>'s side. Adding the same instance twice keeps
  /// one.</summary>
  /// <param name="api">The server or client API the provider records for.</param>
  /// <param name="provider">The provider to add.</param>
  /// <exception cref="ArgumentNullException">api or provider is null.</exception>
  public static void Add(ICoreAPI api, IRecordingHeaderProvider provider)
  {
    ArgumentNullException.ThrowIfNull(api);
    ArgumentNullException.ThrowIfNull(provider);
    lock (Gate)
    {
      List<IRecordingHeaderProvider> list = Tables
        .GetOrCreateValue(api)
        .Headers;
      if (!list.Any(p => ReferenceEquals(p, provider)))
        list.Add(provider);
    }
  }

  /// <summary>Adds an entry provider for <paramref name="api"/>'s side. Adding the same instance twice keeps
  /// one.</summary>
  /// <param name="api">The server or client API the provider records for.</param>
  /// <param name="provider">The provider to add.</param>
  /// <exception cref="ArgumentNullException">api or provider is null.</exception>
  public static void Add(ICoreAPI api, IRecordingEntryProvider provider)
  {
    ArgumentNullException.ThrowIfNull(api);
    ArgumentNullException.ThrowIfNull(provider);
    lock (Gate)
    {
      List<IRecordingEntryProvider> list = Tables.GetOrCreateValue(api).Entries;
      if (!list.Any(p => ReferenceEquals(p, provider)))
        list.Add(provider);
    }
  }

  /// <summary>The header providers added for <paramref name="api"/>, in registration order, as a snapshot; empty
  /// when none.</summary>
  internal static IReadOnlyList<IRecordingHeaderProvider> Headers(ICoreAPI api)
  {
    lock (Gate)
      return Tables.TryGetValue(api, out Lists? lists)
        ? [.. lists.Headers]
        : [];
  }

  /// <summary>The entry providers added for <paramref name="api"/>, in registration order, as a snapshot; empty
  /// when none.</summary>
  internal static IReadOnlyList<IRecordingEntryProvider> Entries(ICoreAPI api)
  {
    lock (Gate)
      return Tables.TryGetValue(api, out Lists? lists)
        ? [.. lists.Entries]
        : [];
  }
}
#endif
