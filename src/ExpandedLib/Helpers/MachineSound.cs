using System;
using Vintagestory.API.Common;

namespace ExpandedLib;

/// <summary>Plays the core library's own one-shots at a world point. With the industry module
/// loaded they go through its sound helpers and so follow the player's machine-sound volume; without
/// it they play as the game's raw call.</summary>
internal static class MachineSound {
  internal delegate void PlayerFn(
    IWorldAccessor world,
    double x,
    double y,
    double z,
    AssetLocation sound,
    IPlayer? byPlayer,
    bool randomizePitch,
    float range,
    float volume
  );

  /// <summary>Set by the industry module on load; null when it is absent.</summary>
  internal static PlayerFn? Player;

  internal static void Play(
    IWorldAccessor world,
    AssetLocation sound,
    double x,
    double y,
    double z,
    IPlayer? byPlayer = null,
    bool randomizePitch = true,
    float range = 32f,
    float volume = 1f
  ) {
    if (Player != null)
      Player(world, x, y, z, sound, byPlayer, randomizePitch, range, volume);
    else
      world.PlaySoundAt(
        sound,
        x,
        y,
        z,
        byPlayer,
        randomizePitch,
        range,
        volume
      );
  }
}
