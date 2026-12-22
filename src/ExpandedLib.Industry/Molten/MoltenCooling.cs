using System;
using ExpandedLib.Industry.Metals;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Molten;

/// <summary>How the metal in a holder contacts its surroundings, which scales its cooling rate.</summary>
public enum CoolingContact {
  /// <summary>A refractory-lined vessel: ladles and canals.</summary>
  Lined,

  /// <summary>Cold sand or ground: flasks, the casting bed, puddles. Cools
  /// <see cref="IndustryConfig.MoltenSandContact"/> times faster per unit of surface.</summary>
  Sand,
}

/// <summary>
/// The one cooling law of every molten holder. The stack law stays the game's own
/// (<c>dT/dt = -rate * max(1, T / 200)</c> deg C per game hour); only the stamped rate changes, from the charge's
/// surface over volume: <c>rate = MoltenCoolingConstant * contact * (A / V)</c>.
/// </summary>
public static class MoltenCooling {
  /// <summary>Units of metal in one voxel (the density rule).</summary>
  public const float UnitsPerVoxel = 2.5f;

  /// <summary>Cooling rate ( deg C per game hour, before the <c>max(1, T / 200)</c> factor) of a charge.</summary>
  /// <param name="surfaceOverVolume">The charge's whole surface over its volume, in 1 per voxel; at most 0 gives 0.</param>
  /// <param name="contact">What the charge lies against.</param>
  public static float Rate(
    float surfaceOverVolume,
    CoolingContact contact = CoolingContact.Lined
  ) =>
    surfaceOverVolume > 0f
      ? IndustryValues.MoltenCoolingConstant
        * Factor(contact)
        * surfaceOverVolume
      : 0f;

  /// <summary>The multiplier <paramref name="contact"/> puts on the rate.</summary>
  public static float Factor(CoolingContact contact) =>
    contact == CoolingContact.Sand ? IndustryValues.MoltenSandContact : 1f;

  /// <summary>Surface over volume (1 per voxel) of metal standing in an open-topped vessel of straight walls: floor,
  /// surface and the wetted wall.</summary>
  /// <param name="units">Metal held, in units; at most 0 gives 0.</param>
  /// <param name="floorArea">Floor area, in voxel^2; at most 0 gives 0.</param>
  /// <param name="wallPerimeter">Perimeter of the floor that stands against a wall, in voxels.</param>
  public static float OpenVessel(
    float units,
    float floorArea,
    float wallPerimeter
  ) {
    if (units <= 0f || floorArea <= 0f)
      return 0f;
    float depth = units / UnitsPerVoxel / floorArea;
    return 2f / depth + wallPerimeter / floorArea;
  }

  /// <summary>Game hours metal takes to cool from <paramref name="from"/> to <paramref name="to"/> deg C at
  /// <paramref name="rate"/>, by the game's stack law; 0 when it is already at or under <paramref name="to"/>,
  /// infinity at a rate of 0 or less.</summary>
  public static double HoursToCool(float rate, float from, float to) {
    if (from <= to)
      return 0.0;
    if (rate <= 0f)
      return double.PositiveInfinity;
    double hours = 0.0;
    if (from > 200f) {
      float top = Math.Max(to, 200f);
      hours += 200.0 / rate * Math.Log(from / top);
      from = top;
    }
    if (from > to)
      hours += (from - to) / rate;
    return hours;
  }

  /// <summary>True when a sand station's metal may be shaken out: it has hardened, or its metal is gated
  /// (<see cref="Metals.MetalDef.ShakeoutAtGate"/>) and has cooled to the shake-out temperature.</summary>
  /// <param name="moltenItem">Code of the metal's molten item; empty reads as an ungated metal.</param>
  /// <param name="temperature">The metal's temperature, deg C.</param>
  /// <param name="hardened">The metal is under its hardened threshold.</param>
  public static bool ShakeoutReady(
    string moltenItem,
    float temperature,
    bool hardened
  ) =>
    hardened
    || (
      moltenItem.Length > 0
      && MetalRegistry.ShakeoutAtGateOf(new AssetLocation(moltenItem))
      && temperature <= IndustryValues.SandShakeoutTemperature
    );
}
