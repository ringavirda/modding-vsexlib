using System;

namespace ExpandedLib;

public static partial class ExlibValues {
  // The Industry module points these at its own section; without it the coded defaults answer.
  internal static Func<float> LitresPerPipeSource { get; set; } = () => 30f;
  internal static Func<float> GasLeakRateSource { get; set; } = () => 8f;
  internal static Func<float> LiquidLeakRateSource { get; set; } = () => 10f;
  internal static Func<float> EvaporationLitresPerDaySource { get; set; } =
    () => 50f;

  /// <summary>Litres a single pipe holds at 1 atm.</summary>
  [Obsolete("Moved to IndustryValues.LitresPerPipe, section exlib.industry.")]
  public static float LitresPerPipe => LitresPerPipeSource();

  /// <summary>Gas (L/s) each open end of a gas run loses at 1 atm.</summary>
  [Obsolete("Moved to IndustryValues.GasLeakRate, section exlib.industry.")]
  public static float GasLeakRate => GasLeakRateSource();

  /// <summary>Liquid (L/s) each open end of a water run drains.</summary>
  [Obsolete("Moved to IndustryValues.LiquidLeakRate, section exlib.industry.")]
  public static float LiquidLeakRate => LiquidLeakRateSource();

  /// <summary>Water (L) lost to evaporation per in-game day.</summary>
  [Obsolete(
    "Moved to IndustryValues.EvaporationLitresPerDay, section exlib.industry."
  )]
  public static float EvaporationLitresPerDay =>
    EvaporationLitresPerDaySource();
}
