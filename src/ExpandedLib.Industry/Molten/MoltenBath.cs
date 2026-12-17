using System;

namespace ExpandedLib.Industry.Molten;

/// <summary>
/// One metal with slag floating over it in one capacity, as a holder keeps it; slag alone is
/// <see cref="Metal"/> = the slag code with <see cref="Slag"/> = 0. A pure value: no world or item is touched.
/// </summary>
/// <param name="Metal">Molten-item code of the bottom layer; empty when the bath is empty.</param>
/// <param name="Units">Units of <paramref name="Metal"/>.</param>
/// <param name="Slag">Units of slag over the metal; 0 when none or when the bath is slag alone.</param>
/// <param name="Temperature">Temperature ( deg C) of the whole bath.</param>
public readonly record struct MoltenBath(
  string Metal,
  int Units,
  int Slag,
  float Temperature
) {
  /// <summary>The bath with nothing in it.</summary>
  public static MoltenBath Empty => new("", 0, 0, 0f);

  /// <summary>Total units held, metal and slag.</summary>
  public int Held => Units + Slag;

  /// <summary>Whether the bath holds nothing.</summary>
  public bool IsEmpty => Held <= 0;

  /// <summary>The code of the top layer: slag when any slag stands over the metal, else
  /// <see cref="Metal"/>. A surface is drawn in its material.</summary>
  public string Top => TopOf(MoltenMetal.SlagCode);

  /// <summary>Adds <paramref name="units"/> of <paramref name="code"/> up to the room left in
  /// <paramref name="capacity"/> (capacity less <see cref="Held"/>). An empty bath takes any code;
  /// the bath's metal adds to <see cref="Units"/>; slag on a metal adds to <see cref="Slag"/>; a
  /// metal on slag alone goes under it, the slag becoming the upper layer; a second metal is
  /// refused. The temperature becomes the mean by units of the bath and the amount taken.</summary>
  /// <param name="code">Molten-item code arriving; an empty code is refused.</param>
  /// <param name="units">Units offered.</param>
  /// <param name="temperature">Temperature ( deg C) of the arriving units.</param>
  /// <param name="capacity">The holder's capacity in units, for both layers together.</param>
  /// <param name="taken">Units accepted, 0 when refused.</param>
  /// <returns>The bath after the add; this bath when nothing was taken.</returns>
  public MoltenBath Add(
    string code,
    int units,
    float temperature,
    int capacity,
    out int taken
  ) =>
    AddTo(code, units, temperature, capacity, MoltenMetal.SlagCode, out taken);

  /// <summary>Takes up to <paramref name="units"/> of the metal, never slag over it. When the metal is
  /// gone and slag stands, the bath becomes slag alone, drawn by the next call.</summary>
  /// <param name="units">Units wanted.</param>
  /// <param name="code">The code of the units drawn; empty when nothing was.</param>
  /// <param name="taken">Units drawn.</param>
  /// <returns>The bath after the draw.</returns>
  public MoltenBath Draw(int units, out string code, out int taken) =>
    DrawFrom(units, MoltenMetal.SlagCode, out code, out taken);

  internal string TopOf(string slagCode) => Slag > 0 ? slagCode : Metal;

  internal MoltenBath AddTo(
    string code,
    int units,
    float temperature,
    int capacity,
    string slagCode,
    out int taken
  ) {
    taken = 0;
    if (code.Length == 0 || units <= 0)
      return this;
    int room = capacity - Held;
    if (room <= 0)
      return this;

    bool slagArrives = code == slagCode;
    bool slagAlone = Units > 0 && Metal == slagCode;
    MoltenBath result;
    if (IsEmpty)
      result = new MoltenBath(code, 0, 0, temperature);
    else if (slagAlone && !slagArrives)
      result = new MoltenBath(code, 0, Units, Temperature);
    else if (slagArrives || code == Metal)
      result = this;
    else
      return this;

    taken = Math.Min(units, room);
    float mean =
      (result.Held * result.Temperature + taken * temperature)
      / (result.Held + taken);
    return slagArrives && !slagAlone && !IsEmpty
      ? result with {
        Slag = result.Slag + taken,
        Temperature = mean,
      }
      : result with {
        Units = result.Units + taken,
        Temperature = mean,
      };
  }

  internal MoltenBath DrawFrom(
    int units,
    string slagCode,
    out string code,
    out int taken
  ) {
    code = "";
    taken = Math.Min(units, Units);
    if (taken <= 0) {
      taken = 0;
      return this;
    }
    code = Metal;
    int left = Units - taken;
    if (left > 0)
      return this with { Units = left };
    return Slag > 0 ? new MoltenBath(slagCode, Slag, 0, Temperature) : Empty;
  }
}
