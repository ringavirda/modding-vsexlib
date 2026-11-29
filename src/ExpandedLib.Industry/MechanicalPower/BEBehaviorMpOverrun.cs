using System;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>
/// An overrunning 1:1 coupling between two "mpshaft" runs: locked while the driver side is not behind the driven side,
/// slipping at 0.8 of <c>MpOverrunCapNm</c>, and catching a driven side it is engaged onto at <see cref="CatchTorque"/>.
/// Declared on ports 0 and 1 with <c>sense</c> 1, -1 or <c>"line"</c> (<see cref="TakesLine"/>); the thrown flag and a
/// taken driver are saved.
/// </summary>
[BlockEntityBehaviorRegister]
public class BEBehaviorMpOverrun(BlockEntity blockentity)
  : BlockEntityBehavior(blockentity),
    IMpEnergyLink {
  private const float SlipFraction = 0.8f;

  private NodeKey _from;
  private NodeKey _to;
  private int _sense = 1;
  private bool _connected;
  private int _savedFromSlot = -1;
  private int _savedSense = 1;
  private bool _carried;

  /// <summary>True while the coupling is thrown out and joins nothing.</summary>
  public bool Thrown { get; set; }

  /// <summary>True when the run picks the driver side and <see cref="Sense"/>: from standstill of the driven side, the
  /// side that reaches a producer past no other overrun drives, in the way it first turns. Set before
  /// <see cref="Connect"/> for a reload to restore the taken driver; declared by <c>"sense": "line"</c>.</summary>
  public bool TakesLine { get; set; }

  /// <summary>True once a <see cref="TakesLine"/> coupling has taken or carried its turning line since both its sides
  /// last stood; while false, the run takes the side that alone reaches a producer as driver at once. Set by the
  /// network and saved; the block entity is marked dirty when it changes.</summary>
  public bool Carried {
    get => _carried;
    internal set {
      if (_carried == value)
        return;
      _carried = value;
      Blockentity.MarkDirty();
    }
  }

  /// <summary>The way the driver side must turn to drive: +1 or -1 in the signed speed of the driver port (<see cref="From"/>) itself.</summary>
  public int Sense => _sense;

  public NodeKey From => _from;

  public NodeKey To => _to;

  public float Ratio => 1f;

  public int Sign => 1;

  public float Efficiency => 1f;

  /// <summary>True while the driven side runs ahead of the driver side and the coupling carries nothing; set each step by the network.</summary>
  public bool Overrunning { get; private set; }

  /// <summary>True while the coupling overruns because its driver side turns against <see cref="Sense"/>: the
  /// coupling of the other hand would carry the drive. Set each step by the network.</summary>
  public bool AgainstSense { get; private set; }

  public bool Engaged => _connected && !Thrown;

  public float CapNm => ExlibValues.MpOverrunCapNm;

  public float SlipTorque(float relativeSpeed) =>
    _sense * relativeSpeed < 0f ? 0f : SlipFraction * CapNm;

  /// <summary>Torque (N*m) at the driver port while the coupling catches a driven side it engaged onto: 0 while the
  /// driven side runs ahead, else <c>MpOverrunCatchFactor</c> times <paramref name="drivenNm"/>, held under
  /// <paramref name="boundNm"/> and under 0.8 of <see cref="CapNm"/>.</summary>
  /// <param name="relativeSpeed">rad/s, driver side over driven side.</param>
  /// <param name="drivenNm">N*m, 0 or more: the rated and standing torque of the driven line at the coupling.</param>
  /// <param name="boundNm">N*m, 0 or more: the least rating on the path at the coupling; infinity when nothing on
  /// the path is rated.</param>
  /// <returns>N*m, 0 or more; 0 joins the sides by momentum.</returns>
  public float CatchTorque(
    float relativeSpeed,
    float drivenNm,
    float boundNm
  ) =>
    _sense * relativeSpeed < 0f
      ? 0f
      : MathF.Min(
        MathF.Min(ExlibValues.MpOverrunCatchFactor * drivenNm, boundNm),
        SlipFraction * CapNm
      );

  public bool Freewheels(int heading) => _sense * heading < 0;

  public void SetFreewheeling(bool freewheeling, float inputSpeed) {
    Overrunning = freewheeling;
    AgainstSense = freewheeling && _sense * inputSpeed < 0f;
  }

  public override void Initialize(ICoreAPI api, JsonObject properties) {
    base.Initialize(api, properties);
    if (_connected)
      return;
    if (properties?["sense"].AsString() == "line")
      TakesLine = true;
    Connect(
      NodeKey.Port(Blockentity.Pos, 0),
      NodeKey.Port(Blockentity.Pos, 1),
      TakesLine ? 1 : properties?["sense"].AsInt(1) ?? 1
    );
  }

  /// <summary>Fits the coupling between two sides of a shaft, engaged.</summary>
  /// <param name="from">Port key of the driver side.</param>
  /// <param name="to">Port key of the driven side.</param>
  /// <param name="sense">The way the driver side turns to drive; below zero for the mirrored coupling, otherwise 1.</param>
  public void Connect(NodeKey from, NodeKey to, int sense = 1) {
    _from = from;
    _to = to;
    _sense = sense < 0 ? -1 : 1;
    _connected = true;
    RestoreTaken();
  }

  /// <summary>Sets the driver side and the way it drives, as the run takes them for a <see cref="TakesLine"/>
  /// coupling; the block entity is marked dirty.</summary>
  /// <param name="from">Port key of the driver side, one of the two ports the coupling was connected between.</param>
  /// <param name="to">Port key of the driven side.</param>
  /// <param name="sense">The way the driver side turns to drive, in its own signed speed; below zero for backward.</param>
  public void Take(NodeKey from, NodeKey to, int sense) {
    _from = from;
    _to = to;
    _sense = sense < 0 ? -1 : 1;
    Blockentity.MarkDirty();
  }

  // A saved driver applies to the ports Connect set, swapping them when the saved driver slot is the driven one.
  private void RestoreTaken() {
    if (!TakesLine || _savedFromSlot < 0)
      return;
    if (_to.Slot == _savedFromSlot)
      (_from, _to) = (_to, _from);
    _sense = _savedSense;
    _savedFromSlot = -1;
  }

  public override void ToTreeAttributes(ITreeAttribute tree) {
    base.ToTreeAttributes(tree);
    tree.SetBool("mpOverrunThrown", Thrown);
    if (TakesLine && _connected) {
      tree.SetInt("mpOverrunFrom", _from.Slot);
      tree.SetInt("mpOverrunSense", _sense);
      tree.SetBool("mpOverrunCarried", _carried);
    }
  }

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor worldAccessForResolve
  ) {
    base.FromTreeAttributes(tree, worldAccessForResolve);
    Thrown = tree.GetBool("mpOverrunThrown");
    _savedFromSlot = tree.GetInt("mpOverrunFrom", -1);
    _savedSense = tree.GetInt("mpOverrunSense", 1) < 0 ? -1 : 1;
    _carried = tree.GetBool("mpOverrunCarried");
    if (_connected)
      RestoreTaken();
  }
}
