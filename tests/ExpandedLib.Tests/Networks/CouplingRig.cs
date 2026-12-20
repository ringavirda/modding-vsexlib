using System;
using System.Collections.Generic;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Tests;

/// <summary>
/// A heavy producer drawn backward, a reversing junction on its branch, a belt, a light run, an overrunning coupling and a load, laid with the load side at the lowest keys. The belt and the coupling each join two runs.
/// </summary>
internal sealed class CouplingRig : IDisposable {
  private class Shaft(float inertia) : BlockEntity, IMpEnergyStorage {
    public float Inertia => inertia;
  }

  private sealed class Junction(float inertia) : Shaft(inertia), IMpEnergySense {
    public int SenseAt(byte slot, BlockFacing face) =>
      face == BlockFacing.SOUTH ? -1 : 1;
  }

  private sealed class Wheel(float inertia, float stallNm, float freeRadS)
    : Shaft(inertia),
      IMpEnergyProducer {
    public float DriveTorque(float speed) =>
      MathF.Max(0f, stallNm * (1f - MathF.Abs(speed) / freeRadS));

    public float DriveSlope(float speed) =>
      MathF.Abs(speed) < freeRadS ? -stallNm / freeRadS : 0f;

    public int DriveSense => -1;
  }

  private sealed class Draw(float inertia, float nm)
    : Shaft(inertia),
      IMpEnergyConsumer {
    public float LoadTorque(float speed) => nm;

    public float StandingNm => nm;
  }

  private sealed class Host : BlockEntity;

  private sealed class CellMember : BEBehaviorNetworkMember {
    public CellMember(BlockEntity be, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      DeclareConnectors(connectors);
    }
  }

  private sealed class BendMember : BEBehaviorNetworkMember, INetworkMember {
    private readonly BlockFacing _second;

    public BendMember(BlockEntity be, BlockFacing second, string connectors)
      : base(be) {
      NetworkType = "mpshaft";
      _second = second;
      DeclareConnectors(connectors);
    }

    IReadOnlyList<byte> INetworkMember.Slots(
      IBlockAccessor world,
      BlockPos pos
    ) => [NodeKey.PortBase, NodeKey.PortBase + 1];

    IEnumerable<NodeCrossing> INetworkMember.Crossings(
      IBlockAccessor world,
      NodeKey key
    ) {
      yield return new NodeCrossing(
        key.Slot == NodeKey.PortBase ? BlockFacing.WEST : _second
      );
    }
  }

  private static int _ids = 20000;

  public static readonly BlockPos Producer = new(0, 0, 0);
  public static readonly BlockPos BeltHost = new(2, 0, 1);
  public static readonly BlockPos CouplingHost = new(-1, 0, 2);
  public static readonly BlockPos Load = new(-3, 0, 2);

  /// <summary>The belt's producer-side shaft and its load-side shaft.</summary>
  public static readonly BlockPos BeltIn = new(1, 0, 1);
  public static readonly BlockPos BeltOut = new(2, 0, 2);

  /// <summary>The coupling's driver-side shaft and its driven-side shaft.</summary>
  public static readonly BlockPos CouplingIn = new(0, 0, 2);
  public static readonly BlockPos CouplingOut = new(-2, 0, 2);

  /// <summary>Every shaft cell of the rig, each with a node in slot 0.</summary>
  public static readonly BlockPos[] Cells =
  [
    Producer,
    new(1, 0, 0),
    BeltIn,
    BeltOut,
    new(1, 0, 2),
    CouplingIn,
    CouplingOut,
    Load,
  ];

  /// <summary>The speed in rad/s at which the producer's torque has fallen to nothing.</summary>
  public const float FreeRadS = 30f;

  /// <summary>Inertia in kg*m^2 of the runs the coupling joins: the driver side with the producer and the belt, and the driven side.</summary>
  public (float Driver, float Driven) Inertia { get; }

  public TestWorld World { get; } = new();

  public BEBehaviorMpBelt Belt { get; }

  public BEBehaviorMpOverrun Coupling { get; }

  /// <param name="producerInertia">kg*m^2 of the producer.</param>
  /// <param name="lightInertia">kg*m^2 of each shaft between the belt and the coupling.</param>
  /// <param name="loadInertia">kg*m^2 of the driven cell.</param>
  /// <param name="producerNm">The producer's torque at rest, N*m; it falls to nothing at 30 rad/s.</param>
  /// <param name="loadNm">The constant torque the driven cell draws, N*m.</param>
  public CouplingRig(
    float producerInertia,
    float lightInertia,
    float loadInertia,
    float producerNm,
    float loadNm
  ) {
    World.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    Put(Producer, new Wheel(producerInertia, producerNm, FreeRadS), "e");
    Put(new BlockPos(1, 0, 0), new Junction(1f), "ws");
    Put(BeltIn, new Shaft(lightInertia), "ne");
    var beltHost = new Host();
    Put(BeltHost, beltHost, new BendMember(beltHost, BlockFacing.SOUTH, "ws"));
    Belt = new BEBehaviorMpBelt(beltHost);
    Belt.Connect(NodeKey.Port(BeltHost, 0), NodeKey.Port(BeltHost, 1), 1, 1);
    beltHost.Behaviors.Add(Belt);
    Put(BeltOut, new Shaft(lightInertia), "nw");
    Put(new BlockPos(1, 0, 2), new Shaft(lightInertia), "we");
    Put(CouplingIn, new Shaft(lightInertia), "we");
    var couplingHost = new Host();
    Put(
      CouplingHost,
      couplingHost,
      new BendMember(couplingHost, BlockFacing.EAST, "we")
    );
    Coupling = new BEBehaviorMpOverrun(couplingHost);
    Coupling.Connect(
      NodeKey.Port(CouplingHost, 1),
      NodeKey.Port(CouplingHost, 0)
    );
    couplingHost.Behaviors.Add(Coupling);
    Put(CouplingOut, new Shaft(lightInertia), "we");
    Put(Load, new Draw(loadInertia, loadNm), "e");
    Inertia = (
      producerInertia + 1f + 4f * lightInertia,
      lightInertia + loadInertia
    );
  }

  private void Put(BlockPos pos, BlockEntity be, string connectors) =>
    Put(pos, be, new CellMember(be, connectors));

  private void Put(BlockPos pos, BlockEntity be, BEBehaviorNetworkMember member) {
    be.Behaviors.Add(member);
    be.Behaviors.Add(new BEBehaviorTurningParts(be));
    int id = _ids++;
    World.Place(
      pos,
      TestBlocks.Configure(new Block(), $"test:rig{id}", id),
      be
    );
    World.Initialize(be);
  }

  public MpShaftNetwork Run => (MpShaftNetwork)World.NetworkAt(Load)!;

  public void Tick(int steps = 1) {
    for (int i = 0; i < steps; i++)
      Run.OnTick(World.Accessor, 0.2f, World.Networks);
  }

  /// <summary>Signed store speed of the shaft at <paramref name="pos"/>, rad/s.</summary>
  public float SpeedAt(BlockPos pos) =>
    Run.Store.NodeSpeed(Run.Store.IndexOf(NodeKey.Centre(pos)));

  /// <summary>The sign, +1 or -1, of the ratio the shaft at <paramref name="pos"/> is drawn with.</summary>
  public float DrawnAt(BlockPos pos) {
    var tree = new TreeAttribute();
    World.GetBlockEntity(pos)!.ToTreeAttributes(tree);
    return MathF.Sign(
      ((ITreeAttribute)tree["turnRun"]).GetTreeAttribute("s0").GetFloat("r")
    );
  }

  /// <summary>Speed of the shaft at <paramref name="pos"/> in its group's reference sense, rad/s: the store's speed through the sign of its drawn ratio.</summary>
  public float OwnSpeedAt(BlockPos pos) => SpeedAt(pos) * DrawnAt(pos);

  /// <summary>Speed of the producer in the sense it drives, rad/s: positive while it drives the line forward.</summary>
  public float DriveSpeed => -SpeedAt(Producer);

  /// <summary>True while the two ports of the link block at <paramref name="host"/> are in one run.</summary>
  public bool Joined(BlockPos host) =>
    Run.Store.GroupOf(Run.Store.IndexOf(NodeKey.Port(host, 0)))
    == Run.Store.GroupOf(Run.Store.IndexOf(NodeKey.Port(host, 1)));

  public void Dispose() => World.Dispose();
}
