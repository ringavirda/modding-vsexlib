using System;
using ExpandedLib.Networks;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>
/// One mesh between two gears of parallel shafts in different cells, held by a <see cref="BEBehaviorMpMesh"/>. The end
/// that fitted it holds it as a link; the far end keeps a record that is not engaged and reads the holder's strain.
/// </summary>
public sealed class MpMesh : IMpEnergyLink {
  private readonly BEBehaviorMpMesh _owner;
  private readonly int _zFrom;
  private readonly int _zTo;
  private readonly float _ratingNm;
  private readonly float _ultimateNm;
  private float _strain;
  private float _sentStrain;
  private bool _slipped;
  private bool _carried;
  private bool _fromDrives;

  internal MpMesh(
    BEBehaviorMpMesh owner,
    NodeKey from,
    NodeKey to,
    int zFrom,
    int zTo,
    float ratingNm,
    float ultimateNm,
    float efficiency,
    bool held
  ) {
    _owner = owner;
    From = from;
    To = to;
    _zFrom = zFrom;
    _zTo = zTo;
    _ratingNm = ratingNm;
    _ultimateNm = ultimateNm;
    Efficiency = efficiency;
    Held = held;
  }

  internal bool Held { get; }

  internal int ZFrom => _zFrom;

  internal int ZTo => _zTo;

  internal float RatingNm => _ratingNm;

  internal float UltimateNm => _ultimateNm;

  internal float OwnStrain {
    get => _strain;
    set => _strain = _sentStrain = value;
  }

  internal bool OwnSlipped {
    get => _slipped;
    set => _slipped = value;
  }

  private MpMesh Holder => Held ? this : _owner.HeldMeshAt(FarCell) ?? this;

  /// <summary>Port key of the holder's wheel, in the cell that fitted the mesh.</summary>
  public NodeKey From { get; }

  /// <summary>Port key of the partner's wheel, in the other cell.</summary>
  public NodeKey To { get; }

  /// <summary>Tooth count of the wheel at <see cref="To"/> over that at <see cref="From"/>.</summary>
  public float Ratio => (float)_zTo / _zFrom;

  /// <inheritdoc/>
  public int Sign => -1;

  /// <inheritdoc/>
  public float Efficiency { get; }

  /// <summary>Accumulated strain, 0 to 1; saved with the block. At 1 the mesh is worn out. At the back end it reads the holder's.</summary>
  public float Strain {
    get => Holder._strain;
    set => Holder.SetStrain(value);
  }

  /// <summary>The cell of the partner's wheel as seen from the behaviour that lists this mesh: the cell at <see cref="To"/> for the holder, the one at <see cref="From"/> for the back record.</summary>
  public BlockPos FarCell => Held ? To.Pos : From.Pos;

  /// <summary>False at the back end, which only records the mesh the other end holds.</summary>
  public bool Engaged => Held;

  /// <summary>Torque (N*m), at the input shaft, the mesh carries before it slips: its ultimate.</summary>
  public float CapNm => _ultimateNm;

  /// <summary>True once <see cref="Strain"/> has reached 1 or the mesh has slipped. Catching up a standing run on the fit is not a slip: a mesh counts one only after it has carried.</summary>
  public bool WornOut => Holder._strain >= 1f || Holder._slipped;

  /// <inheritdoc/>
  public float SlipTorque(float relativeSpeed) => _ultimateNm;

  /// <summary>Torque (N*m) at the input shaft while the mesh brings two runs it was fitted between to one speed: its rating taken to the input's speed, held under <paramref name="boundNm"/>, so the catch strains neither wheel.</summary>
  /// <param name="relativeSpeed">rad/s, input side over output side taken to the input's speed.</param>
  /// <param name="boundNm">N*m, 0 or more: the least rating on the path at the input shaft; infinity when nothing on the path is rated.</param>
  /// <returns>N*m, 0 or more.</returns>
  public float CatchTorque(float relativeSpeed, float boundNm) =>
    MathF.Min(boundNm, _ratingNm / Ratio);

  /// <inheritdoc/>
  public void Advance(float dt, float hours, float slipPowerW) {
    if (slipPowerW > 0f && _carried)
      _slipped = true;
  }

  /// <summary>Adds strain of <c>(torque / rating - 1)</c> per <c>MpStrainTauHours</c> while the carried torque is over the rating, and notes which end drives.</summary>
  public void Carried(float torqueNm, bool fromDrives, float hours) {
    _carried = true;
    _fromDrives = fromDrives;
    if (torqueNm <= _ratingNm || hours <= 0f)
      return;
    SetStrain(
      MathF.Min(
        1f,
        _strain
          + (torqueNm / _ratingNm - 1f)
            * hours
            / IndustryValues.MpStrainTauHours
      )
    );
  }

  private void SetStrain(float value) {
    _strain = value;
    if (
      MathF.Abs(_strain - _sentStrain) >= MpReadingGate.StrainStep
      || (_strain >= 1f && _sentStrain < 1f)
    ) {
      _sentStrain = _strain;
      _owner.Blockentity.MarkDirty();
    }
  }

  /// <summary>Raises <see cref="BEBehaviorMpMesh.Stripped"/> with the end that was driven in the last step that carried torque, or <see cref="From"/> when it never carried, then takes this mesh off.</summary>
  public void Break() => _owner.Strip(this, _fromDrives ? To : From);
}
