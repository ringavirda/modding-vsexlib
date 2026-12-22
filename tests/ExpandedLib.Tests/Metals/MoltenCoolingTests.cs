using ExpandedLib.Industry;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The cooling law: rate from surface over volume, the open-vessel geometry and the time the game's stack
/// law takes at a rate.</summary>
public class MoltenCoolingTests {
  // Fails when the constant is not the one that puts a full shank ladle (A/V 0.899) at 6.
  [Fact]
  public void The_constant_puts_the_full_shank_ladle_at_six() {
    Assert.Equal(6f, MoltenCooling.Rate(0.899f), 0.06f);
  }

  // Fails when the sand contact is ignored, or the lined factor is not 1.
  [Fact]
  public void Sand_contact_multiplies_the_lined_rate_by_the_configured_factor() {
    float lined = MoltenCooling.Rate(3f, CoolingContact.Lined);

    Assert.Equal(
      lined * IndustryValues.MoltenSandContact,
      MoltenCooling.Rate(3f, CoolingContact.Sand),
      3
    );
    Assert.Equal(9f, MoltenCooling.Factor(CoolingContact.Sand));
    Assert.Equal(1f, MoltenCooling.Factor(CoolingContact.Lined));
  }

  // Fails when a missing surface still stamps a rate.
  [Theory]
  [InlineData(0f)]
  [InlineData(-1f)]
  public void No_surface_gives_no_rate(float surfaceOverVolume) {
    Assert.Equal(0f, MoltenCooling.Rate(surfaceOverVolume));
  }

  // Fails when the depth is not units / 2.5 over the floor, or the wall term is left out.
  [Theory]
  [InlineData(28400, 0.268)]
  [InlineData(7100, 0.699)]
  public void The_stationary_ladle_bath_follows_its_depth(
    int units,
    double expected
  ) {
    float av = MoltenCooling.OpenVessel(units, 814.7f, 101.8f);

    Assert.Equal(expected, av, 0.002);
  }

  // Fails when an empty or floorless vessel reads a surface.
  [Fact]
  public void An_empty_or_floorless_vessel_has_no_surface() {
    Assert.Equal(0f, MoltenCooling.OpenVessel(0f, 10f, 4f));
    Assert.Equal(0f, MoltenCooling.OpenVessel(10f, 0f, 4f));
  }

  // Fails when the log term is dropped (linear) or the 200 C knee is not split.
  [Theory]
  [InlineData(24f, 1585f, 1200f, 4.64)]
  [InlineData(24f, 1585f, 360f, 24.7)]
  [InlineData(6f, 1585f, 1300f, 13.2)]
  public void Cooling_time_follows_the_stack_law_in_real_minutes(
    float rate,
    float from,
    float to,
    double minutes
  ) {
    // A game hour is 120 s of the default clock.
    Assert.Equal(minutes, MoltenCooling.HoursToCool(rate, from, to) * 2.0, 0.1);
  }

  // Fails when the part under 200 C is not linear at the plain rate.
  [Fact]
  public void Under_the_knee_the_metal_falls_at_the_plain_rate() {
    Assert.Equal(10.0, MoltenCooling.HoursToCool(10f, 200f, 100f), 6);
  }

  [Fact]
  public void Already_cool_metal_takes_no_time_and_no_rate_never_cools() {
    Assert.Equal(0.0, MoltenCooling.HoursToCool(24f, 100f, 200f));
    Assert.True(
      double.IsPositiveInfinity(MoltenCooling.HoursToCool(0f, 500f, 400f))
    );
  }

  // Fails when the gate is not the 700 C config, hardened is not enough on its own, or an ungated metal takes the gate.
  [Theory]
  [InlineData("iiex:ingot-castiron", 701f, false, false)]
  [InlineData("iiex:ingot-castiron", 700f, false, true)]
  [InlineData("iiex:ingot-castiron", 900f, true, true)]
  [InlineData("game:ingot-bronze", 650f, false, false)]
  [InlineData("game:ingot-bronze", 650f, true, true)]
  [InlineData("", 650f, false, false)]
  public void Shake_out_is_ready_when_hardened_or_a_gated_metal_is_at_the_gate(
    string metal,
    float temperature,
    bool hardened,
    bool ready
  ) {
    MetalRegistry.Register(
      new MetalDef {
        Code = "castiron",
        MoltenItem = "iiex:ingot-castiron",
        ShakeoutAtGate = true,
      }
    );
    MetalRegistry.Register(
      new MetalDef { Code = "bronze", MoltenItem = "game:ingot-bronze" }
    );

    Assert.Equal(
      ready,
      MoltenCooling.ShakeoutReady(metal, temperature, hardened)
    );
  }
}
