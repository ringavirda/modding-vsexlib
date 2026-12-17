using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// Covers <see cref="MoltenBath"/>: one metal with slag floating over it in one capacity, slag
/// going under a metal that arrives after it, drawing the metal only. Runs against slag code
/// "game:ingot-slag" so a catalogue registered by another test cannot move it.
/// </summary>
[Collection("MetalRegistry")] // MoltenMetal.SlagCode reads the process-wide registry
public class MoltenBathTests {
  public MoltenBathTests() => MetalRegistry.Clear();

  private const string Iron = "game:ingot-iron";
  private const string Copper = "game:ingot-copper";
  private const string Slag = "game:ingot-slag";

  private static MoltenBath Add(
    MoltenBath bath,
    string code,
    int units,
    float temperature,
    int capacity,
    out int taken
  ) => bath.AddTo(code, units, temperature, capacity, Slag, out taken);

  private static MoltenBath Draw(
    MoltenBath bath,
    int units,
    out string code,
    out int taken
  ) => bath.DrawFrom(units, Slag, out code, out taken);

  // Fails when the room counts the metal's units only: the slag finds 60 of room and not 50.
  [Fact]
  public void Slag_floats_on_iron_and_iron_goes_under_slag_with_the_room_of_both() {
    var bath = Add(MoltenBath.Empty, Iron, 40, 1500f, 100, out int a);
    bath = Add(bath, Slag, 30, 1400f, 100, out int b);
    Assert.Equal((40, 30), (a, b));
    Assert.Equal(new MoltenBath(Iron, 40, 30, bath.Temperature), bath);
    Assert.Equal(Slag, bath.TopOf(Slag));
    Assert.Equal(70, bath.Held);

    bath = Add(bath, Slag, 50, 1400f, 100, out int c);
    Assert.Equal(30, c);
    Assert.Equal(100, bath.Held);

    var under = Add(MoltenBath.Empty, Slag, 40, 1400f, 100, out _);
    Assert.Equal(Slag, under.TopOf(Slag));
    under = Add(under, Iron, 20, 1500f, 100, out int d);
    Assert.Equal(20, d);
    Assert.Equal((Iron, 20, 40), (under.Metal, under.Units, under.Slag));
    Assert.Equal(Slag, under.TopOf(Slag));
    Assert.Equal(
      Iron,
      Add(MoltenBath.Empty, Iron, 5, 1500f, 100, out _).TopOf(Slag)
    );
  }

  // Fails when the metal check is skipped while slag stands: copper goes in beside iron and slag.
  [Fact]
  public void Iron_and_copper_refuse_each_other_with_and_without_slag_between() {
    var iron = Add(MoltenBath.Empty, Iron, 40, 1500f, 100, out _);
    Add(iron, Copper, 10, 1300f, 100, out int plain);
    Assert.Equal(0, plain);

    var layered = Add(iron, Slag, 20, 1400f, 100, out _);
    var after = Add(layered, Copper, 10, 1300f, 100, out int taken);
    Assert.Equal(0, taken);
    Assert.Equal(layered, after);
  }

  // Fails when Draw runs on into the slag: 50 asked of 30 iron gives 50.
  [Fact]
  public void Draw_gives_the_iron_to_the_last_unit_then_the_slag_on_the_next_call() {
    var bath = Add(MoltenBath.Empty, Iron, 30, 1500f, 100, out _);
    bath = Add(bath, Slag, 20, 1400f, 100, out _);

    bath = Draw(bath, 50, out string first, out int a);
    Assert.Equal((Iron, 30), (first, a));
    Assert.Equal((Slag, 20, 0), (bath.Metal, bath.Units, bath.Slag));

    bath = Draw(bath, 50, out string second, out int b);
    Assert.Equal((Slag, 20), (second, b));
    Assert.True(bath.IsEmpty);
  }

  // Fails when the incoming temperature is taken whole: 1400 instead of the 1460 mean.
  [Fact]
  public void The_mean_temperature_is_by_the_units_of_both_layers() {
    var bath = Add(MoltenBath.Empty, Iron, 30, 1500f, 200, out _);
    bath = Add(bath, Slag, 20, 1400f, 200, out _);
    Assert.Equal(1460f, bath.Temperature, 1);

    bath = Add(bath, Slag, 50, 1300f, 200, out _);
    Assert.Equal(1380f, bath.Temperature, 1);
  }
}
