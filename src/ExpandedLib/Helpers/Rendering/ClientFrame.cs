using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ExpandedLib.Helpers;

/// <summary>The frame time a render-frame handler integrates, held at zero while the game is paused.</summary>
public static class ClientFrame {
  /// <summary>The frame time to advance an animation, an ease or an angle by.</summary>
  /// <param name="api">The api of the caller; a server api or null never pauses.</param>
  /// <param name="deltaTime">Seconds since the last frame, 0 or more.</param>
  /// <returns>0 while <paramref name="api"/> is a client whose game is paused, otherwise <paramref name="deltaTime"/>.</returns>
  public static float Dt(ICoreAPI? api, float deltaTime) =>
    api is ICoreClientAPI { IsGamePaused: true } ? 0f : deltaTime;
}
