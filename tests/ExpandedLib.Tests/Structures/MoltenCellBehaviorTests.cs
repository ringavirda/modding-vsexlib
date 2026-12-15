using System.Linq;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// The composable molten-cell behaviour (<see cref="BEBehaviorMoltenCell"/>): per-cell metal state
/// and the push/drain/soak/thermal contract, melt-point classification, recovery, and the save
/// round-trip. The fixture melts iron at 1500 C: liquid above 1200, hardened below 450.
/// </summary>
[Collection("MetalRegistry")] // MoltenMetal.SlagCode reads the process-wide registry
public class MoltenCellBehaviorTests {
  public MoltenCellBehaviorTests() => MetalRegistry.Clear();

  private const string Iron = "game:ingot-iron";
  private const string Steel = "game:ingot-steel";
  private const string Slag = "game:ingot-slag";
  private const float IronMelt = 1500f;

  #region Fixture

  private static TestWorld NewWorld() {
    var world = new TestWorld();
    world.RegisterItem(Iron, IronMelt);
    world.RegisterItem(Steel, IronMelt);
    world.RegisterItem("game:metalbit-iron");
    world.RegisterItem(Slag, 720f);
    world.RegisterItem("game:metalbit-slag");
    return world;
  }

  // A cell behaviour attached to a placed, API-linked filler BE, configured from the given props.
  private static BEBehaviorMoltenCell NewCell(
    TestWorld world,
    string props = "{}"
  ) {
    var filler = TestBlocks.Configure(
      new BlockStructureFiller(),
      "exlib:structurefiller",
      70
    );
    var be = new BlockEntityStructureFiller();
    world.Place(new BlockPos(0, 0, 0), filler, be);
    world.Attach(be);
    var cell = new BEBehaviorMoltenCell(be);
    be.Behaviors.Add(cell);
    cell.ConfigureFromFiller(null, null, new JsonObject(JToken.Parse(props)));
    return cell;
  }

  #endregion

  #region Config

  [Fact]
  public void Config_reads_capacity_flow_source_and_drain_fitting() {
    var cell = NewCell(
      NewWorld(),
      "{ \"capacity\": 300, \"flowSource\": true, \"drainFitting\": true }"
    );

    Assert.Equal(300, cell.MaxUnitCapacity);
    Assert.True(cell.IsFlowSource);
    Assert.True(cell.AcceptsSubMinimumFlow);
  }

  [Fact]
  public void SetCapacity_overrides_the_declared_capacity_and_clears_back_to_it() {
    var cell = NewCell(NewWorld(), "{ \"capacity\": 200 }");
    Assert.Equal(200, cell.MaxUnitCapacity);

    // A rammed mold pattern raises the cavity size at runtime.
    cell.SetCapacity(136);
    Assert.Equal(136, cell.MaxUnitCapacity);

    // Shake-out drops the override back to the declared capacity.
    cell.ClearCapacity();
    Assert.Equal(200, cell.MaxUnitCapacity);
  }

  [Fact]
  public void SetCapacity_of_zero_or_less_reverts_to_the_declared_capacity() {
    var cell = NewCell(NewWorld(), "{ \"capacity\": 200 }");
    cell.SetCapacity(0);
    Assert.Equal(200, cell.MaxUnitCapacity);
  }

  [Fact]
  public void The_pattern_capacity_override_survives_a_save_round_trip() {
    var world = NewWorld();
    var cell = NewCell(world, "{ \"capacity\": 200 }");
    cell.SetCapacity(297);

    var tree = new TreeAttribute();
    cell.ToTreeAttributes(tree);

    var restored = NewCell(world, "{ \"capacity\": 200 }");
    restored.FromTreeAttributes(tree, world.World);
    Assert.Equal(297, restored.MaxUnitCapacity);
  }

  [Fact]
  public void Config_defaults_a_plain_cell() {
    var cell = NewCell(NewWorld());

    Assert.Equal(BEBehaviorMoltenCell.DefaultCapacity, cell.MaxUnitCapacity);
    Assert.False(cell.IsFlowSource);
    Assert.False(cell.AcceptsSubMinimumFlow);
  }

  #endregion

  #region Push / drain

  [Fact]
  public void PushMetal_fills_up_to_capacity_and_reports_what_it_accepted() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");

    int accepted = cell.PushMetalRaw(150, Iron, 1500f, w.World);

    Assert.Equal(100, accepted); // capped at capacity
    Assert.Equal(100, cell.CellAmount);
    Assert.Equal(Iron, cell.CellMetalType);
  }

  [Fact]
  public void PushMetal_refuses_a_different_metal_while_occupied() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 1500f, w.World);

    int accepted = cell.PushMetalRaw(40, Steel, 1500f, w.World);

    Assert.Equal(0, accepted);
    Assert.Equal(40, cell.CellAmount);
    Assert.Equal(Iron, cell.CellMetalType);
  }

  [Fact]
  public void PushMetal_temperature_averages_same_metal() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 1600f, w.World);

    cell.PushMetalRaw(40, Iron, 1200f, w.World);

    // (40*1600 + 40*1200) / 80 = 1400
    Assert.Equal(1400f, cell.CellTemperature, 1);
  }

  [Fact]
  public void DrainMetal_removes_units_and_empties_at_zero() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(100, Iron, 1500f, w.World);

    Assert.Equal(30, cell.DrainMetal(30));
    Assert.Equal(70, cell.CellAmount);

    cell.DrainMetal(70);
    Assert.Equal(0, cell.CellAmount);
    Assert.Equal("", cell.CellMetalType);
    Assert.True(cell.IsCellEmpty);
  }

  [Fact]
  public void SoakHeat_raises_temperature_without_adding_volume() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 1200f, w.World);

    Assert.True(cell.SoakHeat(w.World, 1500f));
    Assert.Equal(1500f, cell.CellTemperature, 1);
    Assert.Equal(40, cell.CellAmount); // volume unchanged

    // Not hotter than current -> no soak.
    Assert.False(cell.SoakHeat(w.World, 1400f));
  }

  #endregion

  #region Thermal + classification

  [Fact]
  public void UpdateThermal_latches_solidified_below_the_melting_point() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 800f, w.World); // already below the 1500 melt

    Assert.False(cell.Solidified);
    cell.UpdateThermal(w.World);
    Assert.True(cell.Solidified);
  }

  [Fact]
  public void UpdateThermal_never_latches_when_the_cell_does_not_solidify() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100, \"solidifies\": false }");
    cell.PushMetalRaw(40, Iron, 800f, w.World);

    cell.UpdateThermal(w.World);

    Assert.False(cell.Solidified);
  }

  [Fact]
  public void A_hot_cell_stays_liquid_through_a_thermal_tick() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 1600f, w.World);

    cell.UpdateThermal(w.World);

    Assert.False(cell.Solidified);
    Assert.True(cell.HasMoltenMetal);
  }

  // One real second of a server tick at the default calendar speed, in game hours.
  private const double HoursPerSecond = 1.0 / 120.0;

  // Fails on 1.20/1.21 when the thermal tick rebases the stack every call: those versions cool a
  // stack only once 1/85 game hour has passed since its last update.
  [Fact]
  public void A_cell_ticked_every_second_cools() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 1600f, w.World);

    for (int i = 0; i < 120; i++) {
      w.AdvanceHours(HoursPerSecond);
      cell.UpdateThermal(w.World);
    }

    Assert.True(cell.CellTemperature < 1600f - 10f, $"{cell.CellTemperature}");
  }

  [Theory]
  [InlineData(1300f, MoltenState.Liquid)]
  [InlineData(1100f, MoltenState.Cooling)]
  [InlineData(400f, MoltenState.Hardened)]
  public void CellState_classifies_against_the_melting_point(
    float temp,
    MoltenState expected
  ) {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, temp, w.World);

    Assert.Equal(expected, cell.CellState);
    Assert.Equal(expected == MoltenState.Hardened, cell.IsHardened);
  }

  [Fact]
  public void GlowLightLevel_is_zero_when_empty_and_positive_when_hot() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    Assert.Equal(0, cell.GlowLightLevel);

    cell.PushMetalRaw(40, Iron, 1500f, w.World);
    Assert.True(cell.GlowLightLevel > 0);
  }

  #endregion

  #region Recovery + clearing

  [Fact]
  public void GetRecoveryDrop_yields_the_metal_bit() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(50, Iron, 900f, w.World);

    ItemStack? drop = cell.GetRecoveryDrop(w.World);

    Assert.NotNull(drop);
    Assert.Equal("game:metalbit-iron", drop!.Collectible.Code.ToString());
    Assert.Equal(10, drop.StackSize); // 50 / 5 units each
  }

  [Fact]
  // Fails when GetSpillRecoveryDrop ignores its share and returns the whole charge or a fixed share.
  public void GetSpillRecoveryDrop_returns_the_given_share_of_the_charge() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(80, Iron, 300f, w.World);

    ItemStack? drop = cell.GetSpillRecoveryDrop(w.World, 0.75f);
    ItemStack? full = cell.GetSpillRecoveryDrop(w.World, 1f);

    Assert.NotNull(drop);
    Assert.Equal("game:metalbit-iron", drop!.Collectible.Code.ToString());
    Assert.Equal(12, drop.StackSize); // 80 * 0.75 = 60 units, 5 per bit
    Assert.Equal(16, full!.StackSize);
  }

  [Fact]
  // Fails when a share under one bit still drops a bit.
  public void GetSpillRecoveryDrop_is_null_under_one_bit_and_when_empty() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    Assert.Null(cell.GetSpillRecoveryDrop(w.World, 0.75f));

    cell.PushMetalRaw(6, Iron, 300f, w.World);
    Assert.Null(cell.GetSpillRecoveryDrop(w.World, 0.75f));
  }

  [Fact]
  public void ClearContents_empties_the_cell_and_lifts_the_latch() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 800f, w.World);
    cell.UpdateThermal(w.World);
    Assert.True(cell.Solidified);

    cell.ClearContents();

    Assert.Equal(0, cell.CellAmount);
    Assert.False(cell.Solidified);
    Assert.Equal("", cell.CellMetalType);
  }

  #endregion

  #region Slag over metal

  // Fails when SoundAmount follows CellAmount: the iron run in after the slag raises it to 50.
  [Fact]
  public void A_cell_remembers_the_iron_standing_when_slag_first_came() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.RunIn(30, Iron, 1500f, w.World);
    cell.RunIn(20, Slag, 1400f, w.World);
    cell.RunIn(20, Iron, 1500f, w.World);

    Assert.Equal(50, cell.CellAmount);
    Assert.Equal(20, cell.SlagAmount);
    Assert.Equal(70, cell.HeldAmount);
    Assert.Equal(30, cell.SoundAmount);
    Assert.Equal(Slag, cell.SurfaceMetal);
  }

  // Fails when the sound count is taken from what stood when the slag alone lay there: 40 not 0.
  [Fact]
  public void Iron_run_under_slag_alone_leaves_nothing_sound() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.RunIn(40, Slag, 1400f, w.World);
    Assert.Equal(0, cell.SoundAmount);
    cell.RunIn(30, Iron, 1500f, w.World);

    Assert.Equal(Iron, cell.CellMetalType);
    Assert.Equal(30, cell.CellAmount);
    Assert.Equal(40, cell.SlagAmount);
    Assert.Equal(0, cell.SoundAmount);
  }

  // Fails when PushMetalRaw calls RunIn: the slag lies on the iron.
  [Fact]
  public void PushMetalRaw_still_refuses_the_other_material() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(40, Iron, 1500f, w.World);

    Assert.Equal(0, cell.PushMetalRaw(20, Slag, 1400f, w.World));
    Assert.Equal(0, cell.SlagAmount);
    Assert.Equal(40, cell.HeldAmount);
  }

  // Fails when DrainMetal takes the slag with the iron: 50 drawn at once, or the slag lost.
  [Fact]
  public void Draining_gives_the_iron_first_then_the_slag() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.RunIn(30, Iron, 1500f, w.World);
    cell.RunIn(20, Slag, 1400f, w.World);

    Assert.Equal(30, cell.DrainMetal(50));
    Assert.Equal(Slag, cell.CellMetalType);
    Assert.Equal(20, cell.CellAmount);
    Assert.Equal(0, cell.SlagAmount);
    Assert.Equal(20, cell.DrainMetal(50));
    Assert.True(cell.IsCellEmpty);
  }

  // Fails when the recovery or the clear leaves the slag out: one drop, or slag left standing.
  [Fact]
  public void Recovery_and_clearing_cover_the_slag_too() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.RunIn(30, Iron, 1500f, w.World);
    cell.RunIn(20, Slag, 1400f, w.World);

    var drops = cell.GetRecoveryDrops(w.World);
    Assert.Equal(
      ["game:metalbit-iron", "game:metalbit-slag"],
      drops.Select(d => d.Collectible.Code.ToString())
    );
    Assert.Equal([6, 4], drops.Select(d => d.StackSize));
    cell.ClearContents();
    Assert.Equal(0, cell.SlagAmount);
    Assert.Equal(0, cell.HeldAmount);
  }

  #endregion

  #region Serialization

  // Fails when the slag keys are not written: the restored cell holds the iron alone.
  [Fact]
  public void Slag_and_the_sound_count_round_trip_and_an_old_tree_reads_none() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.RunIn(30, Iron, 1500f, w.World);
    cell.RunIn(20, Slag, 1400f, w.World);
    cell.RunIn(10, Iron, 1500f, w.World);

    var tree = new TreeAttribute();
    cell.ToTreeAttributes(tree);
    var restored = NewCell(w, "{ \"capacity\": 100 }");
    restored.FromTreeAttributes(tree, w.World);
    Assert.Equal(20, restored.SlagAmount);
    Assert.Equal(40, restored.CellAmount);
    Assert.Equal(30, restored.SoundAmount);

    var plain = new TreeAttribute();
    plain.SetInt("mc_amount", 40);
    plain.SetString("mc_type", Iron);
    var old = NewCell(w, "{ \"capacity\": 100 }");
    old.FromTreeAttributes(plain, w.World);
    Assert.Equal(0, old.SlagAmount);
    Assert.Equal(40, old.SoundAmount);
    var written = new TreeAttribute();
    old.ToTreeAttributes(written);
    Assert.False(written.HasAttribute("mc_slag"));
  }

  [Fact]
  public void State_round_trips_through_the_save_tree() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");
    cell.PushMetalRaw(60, Iron, 1300f, w.World);

    var tree = new TreeAttribute();
    cell.ToTreeAttributes(tree);

    var restored = NewCell(w, "{ \"capacity\": 100 }");
    restored.FromTreeAttributes(tree, w.World);

    Assert.Equal(60, restored.CellAmount);
    Assert.Equal(Iron, restored.CellMetalType);
    Assert.Equal(1300f, restored.CellTemperature, 1);
  }

  [Fact]
  public void An_empty_cell_never_persists_as_solidified() {
    var w = NewWorld();
    var cell = NewCell(w, "{ \"capacity\": 100 }");

    // A phantom flag from an old save: solidified with no metal.
    var tree = new TreeAttribute();
    tree.SetInt("mc_amount", 0);
    tree.SetString("mc_type", Iron);
    tree.SetBool("mc_solid", true);
    cell.FromTreeAttributes(tree, w.World);

    Assert.False(cell.Solidified);
    Assert.Equal("", cell.CellMetalType);
  }

  private const string CellClass = "exlib.BEBehaviorMoltenCell";

  // A filler cell hosting one molten cell, as a sand bed declares its slots.
  private static BEBehaviorMoltenCell HostedCell(TestWorld w, BlockPos pos) {
    w.RegisterBlockEntityBehaviorFactory(
      CellClass,
      be => new BEBehaviorMoltenCell(be)
    );
    w.PlaceFiller(
      pos,
      [new FillerBehavior(CellClass, null, Props("{ \"capacity\": 100 }"))]
    );
    return w.GetBlockEntity(pos)!.GetBehavior<BEBehaviorMoltenCell>()!;
  }

  private static JsonObject Props(string json) => new(JToken.Parse(json));

  // Fails when the filler replays its loaded tree into hosted behaviours on the client only.
  [Fact]
  public void A_hosted_cell_keeps_its_metal_through_a_server_reload() {
    var w = NewWorld();
    var pos = new BlockPos(0, 1, 0);
    HostedCell(w, pos).PushMetalRaw(60, Iron, 1300f, w.World);

    BlockEntity fresh = w.Reload(pos)!;

    var cell = fresh.GetBehavior<BEBehaviorMoltenCell>()!;
    Assert.Equal(60, cell.CellAmount);
    Assert.Equal(Iron, cell.CellMetalType);
    Assert.Equal(1300f, cell.CellTemperature, 1);
  }

  // Fails when the server keeps its load tree past the first replay, so a later declaration inherits the old metal.
  [Fact]
  public void A_declaration_made_after_the_load_starts_empty() {
    var w = NewWorld();
    var pos = new BlockPos(0, 1, 0);
    HostedCell(w, pos).PushMetalRaw(60, Iron, 1300f, w.World);
    var fresh = (BlockEntityStructureFiller)w.Reload(pos)!;

    fresh.SetHostedBehaviors([
      new FillerBehavior(CellClass, null, Props("{ \"capacity\": 200 }")),
    ]);

    Assert.Equal(0, fresh.GetBehavior<BEBehaviorMoltenCell>()!.CellAmount);
  }

  #endregion
}
