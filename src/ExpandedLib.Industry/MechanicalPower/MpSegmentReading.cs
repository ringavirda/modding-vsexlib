using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Networks;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Industry.MechanicalPower;

/// <summary>What the torque path last measured at one shaft segment, as a block entity shows it: the torque is the peak over the last second.</summary>
/// <param name="TorqueNm">Largest torque a joint of the segment carried at any step of the last second, N*m, zero or more.</param>
/// <param name="RatingNm">The segment's working torque, N*m.</param>
/// <param name="Strain">Permanent set as a fraction of failure, 0 to 1.</param>
/// <param name="SpeedRadS">Segment speed in rad/s, signed.</param>
/// <param name="Size">The segment's size class.</param>
public readonly record struct MpSegmentReading(
  float TorqueNm,
  float RatingNm,
  float Strain,
  float SpeedRadS,
  MpShaftSize Size
) {
  /// <summary>The key of the reading's sub-tree.</summary>
  public const string TreeKey = "mpReading";

  /// <summary>Writes the reading into <paramref name="host"/> under <see cref="TreeKey"/>, replacing an earlier one.</summary>
  public void WriteTo(ITreeAttribute host) {
    var tree = new TreeAttribute();
    tree.SetFloat("t", TorqueNm);
    tree.SetFloat("r", RatingNm);
    tree.SetFloat("s", Strain);
    tree.SetFloat("w", SpeedRadS);
    tree.SetInt("z", (int)Size);
    host[TreeKey] = tree;
  }

  /// <summary>Reads the reading written by <see cref="WriteTo"/>.</summary>
  /// <returns>False, with <paramref name="reading"/> default, when <paramref name="host"/> holds none.</returns>
  public static bool TryReadFrom(
    ITreeAttribute host,
    out MpSegmentReading reading
  ) {
    reading = default;
    var tree = host.GetTreeAttribute(TreeKey);
    if (tree == null)
      return false;
    reading = new MpSegmentReading(
      tree.GetFloat("t"),
      tree.GetFloat("r"),
      tree.GetFloat("s"),
      tree.GetFloat("w"),
      (MpShaftSize)tree.GetInt("z")
    );
    return true;
  }
}

/// <summary>Decides when a segment's reading is worth writing, and with which torque: every second the torque is the peak sampled over that second, written when it is past 2 % of rating from the last one written or the strain is past 1 % from it.</summary>
internal sealed class MpReadingGate {
  /// <summary>Torque change, as a fraction of rating, that earns a write.</summary>
  public const float TorqueFraction = 0.02f;

  /// <summary>Strain change that earns a write.</summary>
  public const float StrainStep = 0.01f;

  /// <summary>Length of the window the torque peak is held over, and least time between two writes of one segment, seconds.</summary>
  public const float MinIntervalS = 1f;

  private struct Slot {
    public MpSegmentReading Written;
    public float WindowStartS;
    public float PeakNm;
  }

  private readonly Dictionary<NodeKey, Slot> _slots = [];

  /// <summary>True when <paramref name="reading"/> of <paramref name="key"/>, sampled at <paramref name="nowS"/> (seconds on any steady clock), closes a window whose peak should be written. A segment never written is admitted at once with the sample as it is.</summary>
  /// <param name="admitted">The reading to write: <paramref name="reading"/> with its torque replaced by the peak of the window just closed; default when false is returned.</param>
  public bool TryAdmit(
    NodeKey key,
    MpSegmentReading reading,
    float nowS,
    out MpSegmentReading admitted
  ) {
    admitted = default;
    if (!_slots.TryGetValue(key, out var slot)) {
      _slots[key] = new Slot {
        Written = reading,
        WindowStartS = nowS,
        PeakNm = reading.TorqueNm,
      };
      admitted = reading;
      return true;
    }
    slot.PeakNm = MathF.Max(slot.PeakNm, reading.TorqueNm);
    if (nowS - slot.WindowStartS < MinIntervalS) {
      _slots[key] = slot;
      return false;
    }
    var candidate = reading with { TorqueNm = slot.PeakNm };
    slot.WindowStartS = nowS;
    slot.PeakNm = reading.TorqueNm;
    bool torque =
      MathF.Abs(candidate.TorqueNm - slot.Written.TorqueNm)
      > TorqueFraction * candidate.RatingNm;
    bool strain =
      MathF.Abs(candidate.Strain - slot.Written.Strain) > StrainStep;
    if (torque || strain) {
      slot.Written = candidate;
      admitted = candidate;
    }
    _slots[key] = slot;
    return torque || strain;
  }

  /// <summary>Forgets every segment not in <paramref name="keys"/>, so one placed there again is admitted as never written.</summary>
  public void Retain(IReadOnlySet<NodeKey> keys) {
    foreach (var key in _slots.Keys.Where(k => !keys.Contains(k)).ToList())
      _slots.Remove(key);
  }
}
