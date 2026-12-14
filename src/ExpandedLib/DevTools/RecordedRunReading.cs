using System.ComponentModel;

#if GAME_GE_1_22
namespace ExpandedLib.DevTools;

/// <summary>One network's state on a network pass.</summary>
/// <param name="id">The network's id, unique among every provider's networks in the half.</param>
/// <param name="type">The network type written as the row's <c>type</c>.</param>
/// <param name="speedRadS">Speed in rad/s.</param>
/// <param name="torqueNm">Torque in N m.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct RecordedRunReading(
  string id,
  string type,
  double speedRadS,
  double torqueNm
)
{
  /// <summary>The network's id, unique among every provider's networks in the half.</summary>
  public string Id { get; } = id;

  /// <summary>The network type written as the row's <c>type</c>.</summary>
  public string Type { get; } = type;

  /// <summary>Speed in rad/s.</summary>
  public double SpeedRadS { get; } = speedRadS;

  /// <summary>Torque in N m.</summary>
  public double TorqueNm { get; } = torqueNm;
}
#endif
