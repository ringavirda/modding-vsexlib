#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Bills;

/// <summary>The readers of the bill's edges and the melts of its molten codes. Emptied when a world
/// starts loading (<see cref="Registries.ExWorldState"/>).</summary>
public static class BillSources
{
  private static readonly object Gate = new();
  private static readonly List<(string Key, IBillSource Source)> Sources = [];
  private static readonly Dictionary<string, IBillMelt> Melts = new();
  private static readonly Dictionary<string, string> Stations = new();
  private static readonly HashSet<string> Worked = new();

  /// <summary>Registers a reader under <paramref name="key"/>; one already under the key is
  /// replaced in place. Readers are asked in registration order, which breaks a tie between two
  /// edges of one department.</summary>
  public static void Register(string key, IBillSource source)
  {
    lock (Gate)
    {
      int at = Sources.FindIndex(s => s.Key == key);
      if (at < 0)
        Sources.Add((key, source));
      else
        Sources[at] = (key, source);
    }
    Bill.Invalidate();
  }

  /// <summary>Registers the melt that answers <paramref name="moltenCode"/>; one already
  /// registered for it is replaced.</summary>
  public static void RegisterMelt(string moltenCode, IBillMelt melt)
  {
    lock (Gate)
      Melts[moltenCode] = melt;
    Bill.Invalidate();
  }

  /// <summary>Registers the block a station key stands for: a reader names the station of an edge by
  /// a machine key that is no block code, and the handbook prints the block's name. One already
  /// registered for the key is replaced.</summary>
  /// <param name="station">The station an edge carries.</param>
  /// <param name="blockCode">A block code or a wildcard of codes; the first match is named.</param>
  public static void RegisterStation(string station, string blockCode)
  {
    lock (Gate)
      Stations[station] = blockCode;
  }

  /// <summary>Registers a block a declared product is worked on rather than made at: the product's
  /// made-by line names no station when the block it was declared at is <paramref name="blockCode"/>.</summary>
  /// <param name="blockCode">The block code exactly as the declaration gives it.</param>
  public static void RegisterWorkedBlock(string blockCode)
  {
    lock (Gate)
      Worked.Add(blockCode);
  }

  /// <summary>Registers exlib's own readers: the grid, construction and process sources.</summary>
  internal static void RegisterCore()
  {
    Register("exlib:grid", new GridBillSource());
    Register("exlib:construction", new ConstructionBillSource());
    Register("exlib:process", new ProcessBillSource());
  }

  /// <summary>Every registered edge, readers in registration order.</summary>
  internal static List<BillEdge> All(IWorldAccessor world)
  {
    (string Key, IBillSource Source)[] sources;
    lock (Gate)
      sources = [.. Sources];
    return [.. sources.SelectMany(s => s.Source.Edges(world))];
  }

  internal static string BlockOf(string station)
  {
    lock (Gate)
      return Stations.GetValueOrDefault(station, station);
  }

  internal static bool IsWorkedBlock(string blockCode)
  {
    lock (Gate)
      return Worked.Contains(blockCode);
  }

  internal static IBillMelt? MeltOf(string moltenCode)
  {
    lock (Gate)
      return Melts.GetValueOrDefault(moltenCode);
  }

  internal static void ResetForWorld()
  {
    lock (Gate)
    {
      Sources.Clear();
      Melts.Clear();
      Stations.Clear();
      Worked.Clear();
    }
    Bill.Invalidate();
  }
}
#endif
