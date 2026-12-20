using System.Collections.Generic;
using ExpandedLib.Networks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>A node that drives a mechanical-energy run, such as an engine generator.</summary>
public interface IMpEnergyProducer {
  /// <summary>Drive torque (N*m) applied at the run's current shaft speed <paramref name="speed"/>
  /// (rad/s). It must change no state: the run also calls it at trial speeds.</summary>
  float DriveTorque(float speed);

  /// <summary>Slope of <see cref="DriveTorque"/> against speed (N*m per rad/s) at
  /// <paramref name="speed"/> (rad/s); zero or negative. The implicit shaft step reads it; 0 by
  /// default.</summary>
  float DriveSlope(float speed) => 0f;

  /// <summary>+1 when the producer drives its node forward, -1 when it drives it backward. An "mpshaft" run
  /// passes <see cref="DriveTorque"/> and <see cref="DriveSlope"/> the node's speed taken in this sense and
  /// applies the torque along it; an "mpenergy" run does not read it. +1 by default.</summary>
  int DriveSense => 1;
}

/// <summary>A node that stores energy: a flywheel, or the small inherent inertia of a cast-iron
/// shaft or gear.</summary>
public interface IMpEnergyStorage {
  /// <summary>Rotational inertia (kg*m^2) this node adds to the run.</summary>
  float Inertia { get; }
}

/// <summary>A node that loads the run: a heavy machine such as a rolling pass, hammer or
/// crusher.</summary>
public interface IMpEnergyConsumer {
  /// <summary>Resisting torque (N*m) imposed at the run's current shaft speed <paramref name="speed"/>
  /// (rad/s), or 0 when idle.</summary>
  float LoadTorque(float speed);

  /// <summary>Slope of <see cref="LoadTorque"/> against speed (N*m per rad/s) at
  /// <paramref name="speed"/> (rad/s); zero or positive. 0 by default.</summary>
  float LoadSlope(float speed) => 0f;

  /// <summary>Coulomb standing torque (N*m) this machine adds to the run while it turns, constant
  /// with speed. 0 by default.</summary>
  float StandingNm => 0f;
}

/// <summary>A consumer whose load pulses within a cycle, such as cams or a stroke: it gives the load averaged over a
/// whole cycle, which the run reads to find the speed it is settling to.</summary>
public interface IMpEnergyMeanLoad : IMpEnergyConsumer {
  /// <summary>Resisting torque (N*m), zero or more, averaged over one whole cycle at node speed
  /// <paramref name="speed"/> (rad/s, signed as for <see cref="IMpEnergyConsumer.LoadTorque"/>). Called once each
  /// network step at the present speed; it must change no state.</summary>
  float MeanLoadTorque(float speed);
}

/// <summary>A consumer whose pulses are too uneven for a peak window to read steadily, such as cams whose lifts beat
/// against the network step: it declares the torque its pulses demand, which the shaft segment's reading shows in
/// place of what the network sampled of them. The reading is this figure plus the gated peak of whatever else the
/// segment's joints carry beyond the load's own sampled torque and <see cref="IMpEnergyConsumer.StandingNm"/>.</summary>
public interface IMpEnergyReadingLoad : IMpEnergyConsumer {
  /// <summary>Torque (N*m), zero or more, the load demands of the run at its steadiest: the same at every speed, and
  /// including <see cref="IMpEnergyConsumer.StandingNm"/>, which the segment's reading does not add again.</summary>
  float ReadingTorqueNm { get; }
}

/// <summary>A node that knows which way the run turns, since shaft speed itself is unsigned.</summary>
public interface IMpEnergyDirection {
  /// <summary>True when the run turns in reverse.</summary>
  bool IsReversed { get; }
}

/// <summary>The size class of a shaft segment, which decides what it may join and what it
/// rates.</summary>
public enum MpShaftSize {
  /// <summary>Not a shaft: a machine port or a hub.</summary>
  None,

  /// <summary>The wrought line shaft.</summary>
  Line,

  /// <summary>The cast main shaft.</summary>
  Main,
}

/// <summary>A shaft or bevel cell of a rigid run, with the numbers the torque path rates it
/// by.</summary>
public interface IMpEnergySegment {
  /// <summary>The segment's size class.</summary>
  MpShaftSize Size { get; }

  /// <summary>Working torque (N*m) the segment carries without taking set.</summary>
  float RatingNm { get; }

  /// <summary>Working torque (N*m) the segment carries without taking set through the joint on <paramref name="face"/>,
  /// in the units of <see cref="RatingNm"/>. <see cref="RatingNm"/> by default, so a segment rated as one piece keeps
  /// its behaviour. Read when the run builds its joints, on a topology change, not on every step.</summary>
  /// <param name="face">The face of the segment's own cell the joint crosses.</param>
  float RatingAcross(BlockFacing face) => RatingNm;

  /// <summary>Coulomb standing torque (N*m) of the segment's journals, constant with speed.</summary>
  float StandingNm { get; }

  /// <summary>Torsional stiffness (N*m per rad) to a neighbour in the same run.</summary>
  float StiffnessNmPerRad { get; }

  /// <summary>Accumulated permanent set as a fraction of failure, 0 to 1; saved with the block.</summary>
  float Strain { get; set; }

  /// <summary>Takes a reading the torque path chose to write; the block entity keeps it in its tree
  /// (<see cref="MpSegmentReading.WriteTo"/>) and marks itself dirty. Does nothing by default.</summary>
  void StoreReading(MpSegmentReading reading) { }

  /// <summary>Takes whether the segment stands in a run held at rest by a ring whose ratios or senses disagree, which frees
  /// when a piece of the ring leaves. Called when the segment joins a run and whenever the answer changes; the block
  /// entity keeps it for its block info. Does nothing by default.</summary>
  /// <param name="jammed">True while the run is jammed.</param>
  void StoreJammed(bool jammed) { }

  /// <summary>Torque (N*m) at which the segment parts at once, whatever its strain; zero or less for
  /// none. 0 by default.</summary>
  float UltimateNm => 0f;

  /// <summary>Called each step while the segment is at strain 1 or past its
  /// <see cref="UltimateNm"/> and shaft failure is on; the block entity breaks the shaft. Does nothing
  /// by default.</summary>
  void Part() { }
}

/// <summary>A segment whose geared faces are rated and worn apart from the rest of the cell: the strain of a mesh face
/// is its own, and a face that wears out strips instead of parting the cell. The implementer is also an
/// <see cref="IMpEnergySegment"/>.</summary>
public interface IMpEnergyMeshes {
  /// <summary>The faces of the cell that carry a mesh, as the joints cross them now; empty for none. The faces are
  /// those <see cref="IMpEnergySegment.RatingAcross"/> is asked about.</summary>
  IReadOnlyCollection<BlockFacing> MeshFaces { get; }

  /// <summary>Accumulated strain of the mesh on <paramref name="face"/>, 0 to 1; saved with the block by the
  /// implementer. Rises at (load - 1) per <c>MpStrainTauHours</c> of in-game time while the face is past its
  /// rating and never falls.</summary>
  float MeshStrain(BlockFacing face);

  /// <summary>Takes the strain the torque path worked out for the mesh on <paramref name="face"/>; the block entity
  /// keeps it and marks itself dirty.</summary>
  void SetMeshStrain(BlockFacing face, float strain);

  /// <summary>Torque (N*m) at which the mesh on <paramref name="face"/> strips at once, whatever its strain; zero or
  /// less to use <see cref="IMpEnergySegment.UltimateNm"/>. 0 by default.</summary>
  float MeshUltimateNm(BlockFacing face) => 0f;

  /// <summary>Called each step while the mesh on <paramref name="face"/> is at strain 1 or its joint carries at least
  /// its <see cref="MeshUltimateNm"/>, or the segment's <see cref="IMpEnergySegment.UltimateNm"/> when that is 0,
  /// and shaft failure is on; the block entity strips the mesh.</summary>
  void Strip(BlockFacing face);
}

/// <summary>A flywheel whose rim strains when the run turns it past its rim limit.</summary>
public interface IMpEnergyRim {
  /// <summary>Speed (rad/s) at which the rim moves at its safe limit; zero or less for no limit.</summary>
  float RimLimitRadS { get; }

  /// <summary>Accumulated rim strain, 0 to 1; saved with the block. Rises at (speed / limit - 1) per
  /// <c>MpStrainTauHours</c> of in-game time while the wheel is past its limit and never falls.</summary>
  float RimStrain { get; set; }

  /// <summary>Called each step while <see cref="RimStrain"/> is 1 and shaft failure is on; the block
  /// entity drops the wheel as scrap.</summary>
  void Burst();
}

/// <summary>A block that joins two runs turning at different speeds without being a node of
/// either: a frame, a belt, a clutch.</summary>
public interface IMpEnergyLink {
  /// <summary>Port key of the input side.</summary>
  NodeKey From { get; }

  /// <summary>Port key of the output side.</summary>
  NodeKey To { get; }

  /// <summary>Speed ratio, input over output, above zero.</summary>
  float Ratio { get; }

  /// <summary>+1 when the output turns the same way as the input, -1 when it turns against it.</summary>
  int Sign { get; }

  /// <summary>Torque (N*m), at the input node's own speed, the link carries locked before it slips; 0 for a link that always slips.</summary>
  float CapNm { get; }

  /// <summary>Fraction of the carried torque delivered, 0 to 1.</summary>
  float Efficiency { get; }

  /// <summary>False while the link is released, as a disengaged clutch.</summary>
  bool Engaged { get; }

  /// <summary>Torque (N*m) the link carries while slipping at <paramref name="relativeSpeed"/>
  /// (rad/s, input side over output side taken to the input's speed), at the input's own speed and
  /// never negative; 0.8 of <see cref="CapNm"/> by default.</summary>
  float SlipTorque(float relativeSpeed) => 0.8f * CapNm;

  /// <summary>Torque (N*m), at the input shaft and never negative, the link carries while it slips from the moment it
  /// engages with its sides apart until they meet; <see cref="SlipTorque"/> by default.</summary>
  /// <param name="relativeSpeed">rad/s, input side over output side taken to the input's speed.</param>
  /// <param name="boundNm">N*m, 0 or more: the least rating on the path, reflected to the input shaft; infinity when nothing on the path is rated.</param>
  /// <returns>N*m, 0 or more.</returns>
  float CatchTorque(float relativeSpeed, float boundNm) =>
    SlipTorque(relativeSpeed);

  /// <summary>True when a locked link must let go rather than carry the torque it is under: the torque would
  /// leave the input side running ahead of the output side in direction <paramref name="heading"/>. False by
  /// default.</summary>
  /// <param name="heading">+1 or -1, the way the input side would run ahead of the output side, in the
  /// signed speed of the input port (<see cref="From"/>) itself.</param>
  bool Freewheels(int heading) => false;

  /// <summary>Called each step on every link of the run with whether the link is slipping with its input side
  /// behind the output side in a direction it <see cref="Freewheels"/>; does nothing by default.</summary>
  /// <param name="freewheeling">True while the link is overrunning, false when it is locked, open or slipping under load.</param>
  /// <param name="inputSpeed">Signed speed (rad/s) of the input port (<see cref="From"/>) in its own drawn sense; 0 when
  /// the run holds no such node.</param>
  void SetFreewheeling(bool freewheeling, float inputSpeed) { }

  /// <summary>Called once a step on every link of the run, engaged or not.</summary>
  /// <param name="dt">Step length in seconds.</param>
  /// <param name="hours">In-game hours the step spans; 0 when the calendar is unavailable.</param>
  /// <param name="slipPowerW">Power (W) the link dissipated slipping over the step; 0 while it was locked or open.</param>
  void Advance(float dt, float hours, float slipPowerW) { }

  /// <summary>Called each step on every engaged link that is locked or slipping over its <see cref="CapNm"/>, with the torque it was asked to carry; does nothing by default.</summary>
  /// <param name="torqueNm">N*m, 0 or more, carried at the output port's own speed.</param>
  /// <param name="fromDrives">True when the input side drives the output side, false when the output side drives the input.</param>
  /// <param name="hours">In-game hours the step spans; 0 when the calendar is unavailable.</param>
  void Carried(float torqueNm, bool fromDrives, float hours) { }

  /// <summary>True once the link is worn out and breaks when shaft failure is on. False by default.</summary>
  bool WornOut => false;

  /// <summary>Called when the run finds the link <see cref="WornOut"/> with shaft failure on; the block
  /// entity opens the link and drops it. Does nothing by default.</summary>
  void Break() { }
}

/// <summary>A block entity or behaviour that holds a changing set of links, read afresh each time the run is built, so one cell can hold several.</summary>
public interface IMpEnergyLinkHolder {
  /// <summary>The links the holder owns now, each once; a link the holder only records for the end that owns it is not listed. Empty when it holds none.</summary>
  IEnumerable<IMpEnergyLink> Links { get; }
}

/// <summary>A block that will own links once placed, or a belt about to be strung to a cell, so the "mpshaft" network can try their joints before the block entity exists. A link may end at a key in another cell of the run.</summary>
public interface IMpEnergyLinkSource {
  /// <summary>The links the block would hold standing at <paramref name="pos"/>, their port keys in that cell.</summary>
  /// <param name="world">The accessor the placement reads.</param>
  /// <param name="pos">The cell the block would fill.</param>
  IEnumerable<IMpEnergyLink> LinksAt(IBlockAccessor world, BlockPos pos);
}
