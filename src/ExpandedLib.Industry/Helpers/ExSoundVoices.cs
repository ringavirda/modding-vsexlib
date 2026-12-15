using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Industry.Helpers;

/// <summary>The ranked loops of one client that want to play, and which of them may: the first
/// <see cref="Cap"/> in earshot by rank, then by distance. Client main thread only.</summary>
internal sealed class ExSoundVoices {
  private const string CacheKey = "exlib:soundvoices";

  /// <summary>Most ranked loops one player hears at once.</summary>
  public const int Cap = 8;

  /// <summary>Blocks a playing loop counts as nearer than it stands, so two loops at like distances
  /// do not trade places at each step of the player.</summary>
  internal const double KeepBlocks = 2;

  private readonly List<ExSoundLoop> _asking = [];

  private ExSoundVoices() { }

  /// <summary>The voices of one client, kept in its object cache.</summary>
  internal static ExSoundVoices For(ICoreClientAPI capi) =>
    ObjectCacheUtil.GetOrCreate(capi, CacheKey, () => new ExSoundVoices());

  /// <summary>Counts <paramref name="loop"/> among the loops that want to play and tells whether it
  /// may.</summary>
  /// <param name="loop">A loop with a <see cref="ExSoundLoop.Rank"/> and a point.</param>
  /// <param name="listener">The player's camera; null before the player has joined, when only ranks
  /// are compared.</param>
  internal bool Admits(ExSoundLoop loop, Vec3d? listener) {
    int own = _asking.IndexOf(loop);
    if (own < 0) {
      own = _asking.Count;
      _asking.Add(loop);
    }
    double distance = Distance(loop, listener);
    if (distance > loop.Range)
      return false;
    int above = 0;
    for (int i = 0; i < _asking.Count; i++) {
      if (i == own)
        continue;
      ExSoundLoop other = _asking[i];
      double far = Distance(other, listener);
      if (far > other.Range || other.Rank < loop.Rank)
        continue;
      if (
        other.Rank > loop.Rank
        || far < distance
        || (far == distance && i < own)
      )
        above++;
    }
    return above < Cap;
  }

  /// <summary>Drops a loop that stopped asking; one that never asked is ignored.</summary>
  internal void Leave(ExSoundLoop loop) => _asking.Remove(loop);

  private static double Distance(ExSoundLoop loop, Vec3d? listener) {
    if (listener == null || loop.Point is not { } at)
      return 0;
    double blocks = at.DistanceTo(listener);
    return loop.IsPlaying ? blocks - KeepBlocks : blocks;
  }
}
