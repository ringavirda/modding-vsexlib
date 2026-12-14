#if GAME_GE_1_22
namespace ExpandedLib.Recording;

/// <summary>What the recorder reads off a network that turns: implemented explicitly by a network type, so the
/// recorder samples it without the type's public surface changing.</summary>
internal interface IRecordedRun
{
  /// <summary>The network's reference speed in rad/s, signed.</summary>
  float SpeedRadS { get; }

  /// <summary>The torque the network carries, in N*m, zero or more.</summary>
  float TorqueNm { get; }
}
#endif
