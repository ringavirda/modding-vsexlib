using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ExpandedLib.Registries;

namespace ExpandedLib.Industry.Helpers;

/// <summary>The player's machine-sound volume, 0-3 in tenths, applied to
/// <see cref="ExSounds.MachineVolume"/>.</summary>
[PreferenceRegister]
internal sealed class SoundVolumePreference : IExPreference {
  public string Key => "sound";

  public IReadOnlyList<string> Options { get; } =
    Enumerable
      .Range(0, 31)
      .Select(tenths =>
        (tenths / 10f).ToString("0.#", CultureInfo.InvariantCulture)
      )
      .ToArray();

  public string Default => "1";

  /// <summary>Applies <paramref name="value"/>; a stored value outside 0-3 is clamped and one that is
  /// not a finite number applies <see cref="Default"/>.</summary>
  public void Apply(string value) {
    bool number =
      float.TryParse(
        value,
        NumberStyles.Float,
        CultureInfo.InvariantCulture,
        out float volume
      ) && float.IsFinite(volume);
    ExSounds.MachineVolume = number
      ? volume
      : float.Parse(Default, CultureInfo.InvariantCulture);
  }
}
