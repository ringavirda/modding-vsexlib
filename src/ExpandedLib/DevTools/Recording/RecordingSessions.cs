#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.DevTools;

/// <summary>The sessions the entry providers opened for one recording half. A session that throws is logged once,
/// disposed and left out of every later call.</summary>
internal sealed class RecordingSessions : IDisposable
{
  private readonly ICoreAPI api;
  private readonly List<IRecordingSession> open = [];

  /// <summary>Opens one session per provider that has one for this side; a provider whose Begin throws is
  /// logged and left out.</summary>
  public RecordingSessions(
    ICoreAPI api,
    IReadOnlyList<IRecordingEntryProvider> providers,
    IRecordingSink sink
  )
  {
    this.api = api;
    foreach (IRecordingEntryProvider provider in providers)
      try
      {
        if (provider.Begin(api, sink) is { } session)
          open.Add(session);
      }
      catch (Exception e)
      {
        Report(provider.GetType().Name, e);
      }
  }

  /// <summary>The union of the domains the providers track; a provider that throws is logged and left out.</summary>
  public static IReadOnlyCollection<string> Domains(
    ICoreAPI api,
    IReadOnlyList<IRecordingEntryProvider> providers
  )
  {
    var domains = new HashSet<string>();
    foreach (IRecordingEntryProvider provider in providers)
      try
      {
        domains.UnionWith(provider.TrackedDomains(api));
      }
      catch (Exception e)
      {
        api.Logger.Error(
          "Play recording provider {0} failed its tracked domains: {1}",
          provider.GetType().Name,
          e.Message
        );
      }
    return domains;
  }

  /// <summary>Checks the arguments of an <see cref="IRecordingSink.Write"/>.</summary>
  /// <exception cref="ArgumentException">kind is null or empty, or fields holds kind, t or costMs.</exception>
  /// <exception cref="ArgumentNullException">fields is null.</exception>
  public static void CheckWrite(string kind, JObject fields)
  {
    if (string.IsNullOrEmpty(kind))
      throw new ArgumentException("the entry kind is empty", nameof(kind));
    ArgumentNullException.ThrowIfNull(fields);
    foreach (string reserved in new[] { "kind", "t", "costMs" })
      if (fields.ContainsKey(reserved))
        throw new ArgumentException(
          $"the fields hold '{reserved}', which the sink writes",
          nameof(fields)
        );
  }

  /// <summary>Calls <see cref="IRecordingSession.Tick"/> on every open session.</summary>
  public void Tick()
  {
    for (int i = open.Count - 1; i >= 0; i--)
      if (i < open.Count)
        try
        {
          open[i].Tick();
        }
        catch (Exception e)
        {
          Drop(open[i], e);
        }
  }

  /// <summary>Calls <see cref="IRecordingSession.NetworksAt"/> on every open session, in the order they
  /// opened.</summary>
  public void NetworksAt(BlockPos pos, JArray rows)
  {
    foreach (IRecordingSession session in open.ToArray())
      try
      {
        session.NetworksAt(pos, rows);
      }
      catch (Exception e)
      {
        Drop(session, e);
      }
  }

  /// <summary>Calls <see cref="IRecordingSession.RunsIn"/> on every open session, in the order they
  /// opened.</summary>
  public void RunsIn(
    System.Func<BlockPos, bool> inBox,
    ICollection<RecordedRunReading> into
  )
  {
    foreach (IRecordingSession session in open.ToArray())
      try
      {
        session.RunsIn(inBox, into);
      }
      catch (Exception e)
      {
        Drop(session, e);
      }
  }

  /// <summary>The first non-null <see cref="IRecordingSession.LandedAt"/> of the open sessions.</summary>
  /// <returns>The cell the block stands in; <paramref name="placing"/> when no session answers.</returns>
  public BlockPos LandedAt(Block? held, BlockPos placing)
  {
    foreach (IRecordingSession session in open.ToArray())
      try
      {
        if (session.LandedAt(held, placing) is { } at)
          return at;
      }
      catch (Exception e)
      {
        Drop(session, e);
      }
    return placing;
  }

  /// <summary>The first non-null <see cref="IRecordingSession.AnimatedAt"/> of the open sessions.</summary>
  /// <returns>The position to sample; <paramref name="looked"/> when no session answers.</returns>
  public BlockPos AnimatedAt(BlockPos looked)
  {
    foreach (IRecordingSession session in open.ToArray())
      try
      {
        if (session.AnimatedAt(looked) is { } at)
          return at;
      }
      catch (Exception e)
      {
        Drop(session, e);
      }
    return looked;
  }

  /// <summary>Calls <see cref="IRecordingSession.PoseAt"/> on every open session, in the order they
  /// opened.</summary>
  public void PoseAt(BlockPos pos, JObject into)
  {
    foreach (IRecordingSession session in open.ToArray())
      try
      {
        session.PoseAt(pos, into);
      }
      catch (Exception e)
      {
        Drop(session, e);
      }
  }

  /// <summary>Disposes every open session; a session that throws is logged. Safe to call again.</summary>
  public void Dispose()
  {
    foreach (IRecordingSession session in open.ToArray())
      Drop(session, null);
  }

  private void Drop(IRecordingSession session, Exception? cause)
  {
    open.Remove(session);
    if (cause != null)
      Report(session.GetType().Name, cause);
    try
    {
      session.Dispose();
    }
    catch (Exception e)
    {
      Report(session.GetType().Name, e);
    }
  }

  private void Report(string who, Exception e) =>
    api.Logger.Error("Play recording session {0} failed: {1}", who, e.Message);
}
#endif
