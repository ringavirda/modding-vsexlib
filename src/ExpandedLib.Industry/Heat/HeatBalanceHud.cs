using System;
using System.Text;
using ExpandedLib.Blocks;
using Vintagestory.API.Config;

namespace ExpandedLib.Industry.Heat;

/// <summary>The lang keys a <see cref="HeatBalance"/> ledger reads, supplied by the machine.</summary>
/// <param name="Temp">Internal temperature line (one temperature arg).</param>
/// <param name="HeatOk">At-or-above-threshold line (one temperature arg: the threshold).</param>
/// <param name="HeatStall">Below-threshold line (one temperature arg: the threshold).</param>
/// <param name="HeatIn">Heat-in line (temperature, fuel %, preheat temperature).</param>
/// <param name="HeatLoss">Heat-loss line (total, charge-mass, ambient temperatures).</param>
/// <param name="BlastNone">No-blast line (one temperature arg: the blast temperature).</param>
/// <param name="BlastHot">Preheated-blast line (one temperature arg: the blast temperature).</param>
/// <param name="BlastCold">Cold-blast line (one temperature arg: the blast temperature); empty for a machine that
/// prints no line for a cold blast.</param>
public readonly record struct HeatBalanceLedgerKeys(
  string Temp,
  string HeatOk,
  string HeatStall,
  string HeatIn,
  string HeatLoss,
  string BlastNone,
  string BlastHot,
  string BlastCold
);

/// <summary>Formats the shared part of a furnace or converter heat-balance readout.</summary>
public static class HeatBalanceHud {
  /// <summary>Appends the shared ledger lines to <paramref name="sb"/>: five, or four when the blast is cold and the keys
  /// name no cold-blast line.</summary>
  /// <param name="temp">Formats a temperature for display.</param>
  /// <param name="thresholdTemp">Temperature the machine must hold to keep working.</param>
  public static void AppendLedger(
    StringBuilder sb,
    in HeatBalance hb,
    float internalTemp,
    float thresholdTemp,
    in HeatBalanceLedgerKeys keys,
    Func<float, string> temp
  ) => AppendLedger(null, sb, hb, internalTemp, thresholdTemp, keys, temp);

  /// <summary>Appends the shared ledger lines to <paramref name="sb"/> as
  /// <see cref="AppendLedger(StringBuilder, in HeatBalance, float, float, in HeatBalanceLedgerKeys, Func{float, string})"/>
  /// does, leaving out each line whose key <paramref name="block"/>'s <c>infoLines</c> do not declare.</summary>
  /// <param name="block">The block whose entity writes the info; null writes every line.</param>
  /// <param name="temp">Formats a temperature for display.</param>
  /// <param name="thresholdTemp">Temperature the machine must hold to keep working.</param>
  public static void AppendLedger(
    Vintagestory.API.Common.Block? block,
    StringBuilder sb,
    in HeatBalance hb,
    float internalTemp,
    float thresholdTemp,
    in HeatBalanceLedgerKeys keys,
    Func<float, string> temp
  ) {
    bool Writes(string key) => block is null || InfoLines.Writes(block, key);

    if (Writes(keys.Temp))
      sb.AppendLine(Lang.Get(keys.Temp, temp(internalTemp)));

    string heat = internalTemp >= thresholdTemp ? keys.HeatOk : keys.HeatStall;
    if (Writes(heat))
      sb.AppendLine(Lang.Get(heat, temp(thresholdTemp)));

    if (Writes(keys.HeatIn))
      sb.AppendLine(
        Lang.Get(
          keys.HeatIn,
          temp(hb.TIn),
          (int)Math.Round(hb.FuelFrac * 100f),
          temp(hb.PreheatGain)
        )
      );

    if (Writes(keys.HeatLoss))
      sb.AppendLine(
        Lang.Get(
          keys.HeatLoss,
          temp(hb.TLoss),
          temp(hb.ChargeLoss),
          temp(hb.AmbientLoss)
        )
      );

    string blastKey =
      !hb.BlastSupplied ? keys.BlastNone
      : hb.IsHotBlast ? keys.BlastHot
      : keys.BlastCold;
    if (blastKey.Length > 0 && Writes(blastKey))
      sb.AppendLine(Lang.Get(blastKey, temp(hb.BlastTemp)));
  }
}
