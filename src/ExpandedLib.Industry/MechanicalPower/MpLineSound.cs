using Vintagestory.API.Common;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>The sound one line of shafts makes as a whole
/// (<see cref="BEBehaviorTurningParts.SoundAsLine"/>).</summary>
/// <param name="Clip">The clip, looped gaplessly.</param>
/// <param name="Volume">Volume at full speed before <see cref="Helpers.ExSounds.MachineVolume"/>, 0-1,
/// whatever the line's length.</param>
/// <param name="Range">Audible distance from the nearest point of the line, blocks.</param>
/// <param name="NominalRadS">Shaft speed in rad/s at which the clip plays as recorded, above 0.</param>
public sealed record MpLineSound(
  AssetLocation Clip,
  float Volume,
  float Range,
  float NominalRadS
);
