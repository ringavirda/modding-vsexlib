namespace ExpandedLib.Industry.Helpers;

/// <summary>The place of a power train loop among the loops one player hears at once. When more than
/// <see cref="ExSoundVoices.Cap"/> are in earshot the lowest rank falls silent first, and within a
/// rank the farthest.</summary>
public enum SoundRank {
  /// <summary>The one voice of a line of shafts.</summary>
  Line,

  /// <summary>A belt, running or slipping.</summary>
  Belt,

  /// <summary>A flywheel.</summary>
  Flywheel,

  /// <summary>Gears in mesh.</summary>
  Gears,

  /// <summary>A water wheel and its water.</summary>
  Wheel,

  /// <summary>A driven machine or an engine; the last to fall silent.</summary>
  Machine,
}
