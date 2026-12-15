using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Assembling;

/// <summary>What hand assembly tells the rest of a server when it changes the world: the placed-block event does
/// not fire for a part set by hand.</summary>
public static class HandAssemblyEvents {
  private const string CacheKey = "exlib:handassemblyfilled";

  /// <summary>Calls <paramref name="handler"/> on the server of <paramref name="api"/> after a part has been fixed
  /// into a cell.</summary>
  /// <param name="api">The server API whose assembly is listened to.</param>
  /// <param name="handler">Called with the player and the cell filled, on the server's main thread.</param>
  public static void OnFilled(ICoreAPI api, Action<IPlayer, BlockPos> handler) {
    if (
      !api.ObjectCache.TryGetValue(CacheKey, out object? held)
      || held is not List<Action<IPlayer, BlockPos>> handlers
    )
      api.ObjectCache[CacheKey] = handlers = [];
    handlers.Add(handler);
  }

  internal static void Filled(
    IWorldAccessor world,
    IPlayer player,
    BlockPos cell
  ) {
    if (
      world.Api.ObjectCache.TryGetValue(CacheKey, out object? held)
      && held is List<Action<IPlayer, BlockPos>> handlers
    )
      foreach (Action<IPlayer, BlockPos> handler in handlers.ToArray())
        handler(player, cell);
  }
}
