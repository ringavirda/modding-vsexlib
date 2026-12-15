using Vintagestory.API.Common;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>The sound one line of shafts makes as a whole
/// (<see cref="BEBehaviorTurningParts.SoundAsLine"/>).</summary>
/// <param name="Clip">The clip, looped gaplessly.</param>
/// <param name="Volume">Volume at full speed before <see cref="Helpers.ExSounds.MachineVolume"/>, 0-1,
/// whatever the line's length.</param>
/// <param name="Range">Audible distance from the nearest point of the line, blocks.</param>
/// <param name="NominalRadS">Shaft speed in rad/s at which the clip plays as recorded, above 0.</param>
/// <param name="BasePitch">Pitch of the clip at the nominal speed, 1 = as recorded.</param>
/// <param name="LowPass">The game's low-pass value of the clip, 0 to 1, 1 for none
/// (<see cref="Helpers.ExSoundLoop.LowPass"/>).</param>
/// <param name="Rank">The place of the line's voice under the cap on voices one player hears.</param>
public sealed record MpLineSound(
  AssetLocation Clip,
  float Volume,
  float Range,
  float NominalRadS,
  float BasePitch = 1f,
  float LowPass = 1f,
  Helpers.SoundRank Rank = Helpers.SoundRank.Line
);
