using ExpandedLib.Networks;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>What a machine on an "mpshaft" run reads of the run at its own node.</summary>
/// <param name="SpeedRadS">Speed of the node in rad/s, signed: positive and negative are the two senses the run can turn, 0 at rest.</param>
/// <param name="AvailableTorqueNm">Torque in N*m, zero or more, at the node's own speed that the rest of the run can still deliver to it: the run's drive at rest, which is what a drive whose torque falls with speed offers a reader once the run has settled, less the opposing torque of every other node, the node's own load excluded.</param>
public readonly record struct MpRunReading(
  float SpeedRadS,
  float AvailableTorqueNm
) {
  /// <summary>
  /// Rate in rad/s of the angle the node's turning parts are drawn at, signed, 0 at rest and on <see cref="None"/>.
  /// It equals <see cref="SpeedRadS"/>, which already carries the sense of every junction (<see cref="IMpEnergySense"/>) the run crosses.
  /// </summary>
  public float DrawnSpeedRadS { get; init; }

  private readonly int _drawnSense;

  /// <summary>
  /// The factor from <see cref="SpeedRadS"/> and <see cref="AngleRad"/> to the values the node's turning parts are drawn with: +1, since the solved values already carry every junction's sense; +1 on <see cref="None"/>.
  /// </summary>
  public int DrawnSense {
    get => _drawnSense == 0 ? 1 : _drawnSense;
    init => _drawnSense = value < 0 ? -1 : 1;
  }

  /// <summary>
  /// <see cref="AngleRad"/> as the node's turning parts are drawn: signed and unwrapped, times <see cref="DrawnSense"/>, so it is the angle a client draws.
  /// A machine whose clip, side, strike time or sound follows its turning parts reads this, and <see cref="DrawnSpeedRadS"/>, never the solved values.
  /// </summary>
  public double DrawnAngleRad => AngleRad * DrawnSense;

  /// <summary>
  /// Count of the steps the run has taken, moving on by one at each network step, so readings with the same count come from one step.
  /// A run formed by a merge or a split counts again from 0; 0 on <see cref="None"/>.
  /// </summary>
  public long Step { get; init; }

  /// <summary>
  /// Angle in rad of the node, signed and unwrapped: the run's reference angle times the node's ratio, advancing at <see cref="SpeedRadS"/>.
  /// A run is a server-side sum of steps, so the value is the same for every reader at one <see cref="Step"/>; 0 on <see cref="None"/> and before the run's first tick.
  /// </summary>
  public double AngleRad { get; init; }

  /// <summary>
  /// Radians the node has turned, signed: it moves only as the node turns, where <see cref="AngleRad"/> also changes at once when a slipping
  /// link locks and the node takes the angle of the run it joins. Equal to <see cref="AngleRad"/> until the first such change; 0 on <see cref="None"/>.
  /// A machine that measures work by turning reads the difference of two values.
  /// </summary>
  public double TurnedRad { get; init; }

  /// <summary>
  /// Torque in N*m, zero or more, at the node's own speed that every node of the run's group opposes its drive with: loads, standing torque and mesh loss, the node's own included. 0 on <see cref="None"/>.
  /// </summary>
  public float LoadNm { get; init; }

  /// <summary>
  /// Speed in rad/s the node is settling to, signed as <see cref="SpeedRadS"/>: where the drives, along their curves,
  /// meet the present resistance with pulsing loads at their cycle mean. 0 when the drive cannot hold the run turning
  /// and on <see cref="None"/>; NaN when the drive always exceeds it or the run is not yet solved.
  /// </summary>
  public float SettlingSpeedRadS { get; init; }

  /// <summary>The reading of a node on no run: speed 0 and no torque available.</summary>
  public static MpRunReading None => default;
}

/// <summary>
/// Reads an "mpshaft" run from a machine's own node. Needs no setup: a machine already holding its
/// <see cref="BlockEntityNetworkNode"/> or <see cref="BEBehaviorNetworkMember"/> reads with one call, and the
/// reading is that of the last network tick.
/// </summary>
public static class MpRun {
  /// <summary>Reads the run at the node <paramref name="key"/>.</summary>
  /// <param name="system">The network system; null reads as no run.</param>
  /// <param name="key">The machine's node on the run.</param>
  /// <returns><see cref="MpRunReading.None"/> when <paramref name="system"/> is null or the node is on no "mpshaft" run; it never throws.</returns>
  public static MpRunReading Read(BlockNetworkModSystem? system, NodeKey key) =>
    (system?.GetNetworkAt(key) as MpShaftNetwork)?.Read(key)
    ?? MpRunReading.None;

  /// <summary>Writes the run at the node <paramref name="key"/>, at the node's own speed, into <paramref name="host"/> as <paramref name="ownInertia"/>
  /// of it, for a flywheel's block entity to save with its own state; replaces an earlier entry. Server side.</summary>
  /// <param name="system">The network system; null writes nothing.</param>
  /// <param name="key">The flywheel's node on the run.</param>
  /// <param name="host">The flywheel's tree.</param>
  /// <param name="ownInertia">The inertia in kg*m^2 the node stands for: the weight its speed carries when runs meet
  /// on load.</param>
  /// <returns>False, writing nothing, when the node is on no "mpshaft" run.</returns>
  public static bool SaveRun(
    BlockNetworkModSystem? system,
    NodeKey key,
    ITreeAttribute host,
    float ownInertia
  ) {
    if (system?.GetNetworkAt(key) is not MpShaftNetwork run)
      return false;
    run.SaveRun(key, host, ownInertia);
    return true;
  }

  /// <summary>Takes the run <see cref="SaveRun"/> wrote into <paramref name="host"/> back into the run the node
  /// <paramref name="key"/> has joined on load; the node enters it at its saved speed at the next step, and rigidly
  /// joined nodes meet at the momentum mean. Server side.</summary>
  /// <param name="system">The network system; null restores nothing.</param>
  /// <param name="key">The flywheel's node on the run.</param>
  /// <param name="host">The flywheel's tree.</param>
  /// <returns>False when the node is on no "mpshaft" run, the tree holds no readable run, or the node already turns
  /// in its run, which keeps its live speed.</returns>
  public static bool TryRestoreRun(
    BlockNetworkModSystem? system,
    NodeKey key,
    ITreeAttribute host
  ) =>
    system?.GetNetworkAt(key) is MpShaftNetwork run
    && run.TryRestoreRun(key, host);

  /// <summary>The torque a link with a port in the cell at <paramref name="pos"/> was asked to carry locked when it last
  /// started to slip over its <see cref="IMpEnergyLink.CapNm"/>, held until it stops slipping: a belt's or gear's load
  /// against its grip. Server side; the client holds no runs.</summary>
  /// <param name="system">The network system; null reads as no run.</param>
  /// <param name="pos">The cell of a port of the link; of several such links slipping over their caps, the largest demand counts.</param>
  /// <returns>N*m at the link's input node's own speed, above its cap; 0 when the cell is on no "mpshaft" run or holds no
  /// such link, while the link holds or is open, and while it slips for another reason than its cap: freewheeling or
  /// engaged with its sides apart. It never throws.</returns>
  public static float DemandNm(BlockNetworkModSystem? system, BlockPos pos) =>
    (system?.GetNetworkAt(pos) as MpShaftNetwork)?.DemandNm(pos) ?? 0f;

  /// <summary>The torque a link with a port in the cell at <paramref name="pos"/> puts on the line that drives it, as the run last solved it. Server side; the client holds no runs.</summary>
  /// <param name="system">The network system; null reads as no run.</param>
  /// <param name="pos">The cell of a port of the link; of several links with a port in it, the largest drag counts.</param>
  /// <returns>N*m at the driving end's own speed, zero or more: the link's torque past its ratio, or the torque it slips at while it slips; 0 when the cell is on no "mpshaft" run or holds no link.</returns>
  public static float DragNm(BlockNetworkModSystem? system, BlockPos pos) =>
    (system?.GetNetworkAt(pos) as MpShaftNetwork)?.DragNm(pos) ?? 0f;

  /// <summary>Reads the run at the centre node of <paramref name="node"/>'s cell.</summary>
  /// <param name="node">The block entity holding the machine's node.</param>
  /// <returns><see cref="MpRunReading.None"/> while the block entity is not yet on a run.</returns>
  public static MpRunReading ReadRun(this BlockEntityNetworkNode node) =>
    Read(node.NetworkSystem, NodeKey.Centre(node.Pos));

  /// <summary>Reads the run at the centre node of <paramref name="member"/>'s cell.</summary>
  /// <param name="member">The membership behavior the machine's node is held by.</param>
  /// <returns><see cref="MpRunReading.None"/> while the behavior is not yet on a run.</returns>
  public static MpRunReading ReadRun(this BEBehaviorNetworkMember member) =>
    Read(member.NetworkSystem, NodeKey.Centre(member.Blockentity.Pos));
}
