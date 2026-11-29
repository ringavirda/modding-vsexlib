#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Recording;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the <c>player</c> and <c>damage</c> entries of the server half: each threshold, the fields an entry
/// carries, the position interval, the damage source and health after, the header's values and the hook's removal.</summary>
public sealed class RecorderPlayerTests : IDisposable
{
  private readonly RecorderRig _rig = new();

  public void Dispose() => _rig.Dispose();

  private IReadOnlyList<JObject> Of(string kind) =>
    [.. _rig.Entries().Where(e => (string?)e["kind"] == kind)];

  private void Wait(int ms) => _rig.World.AdvanceBlockEntityTime(ms);

  private void BeginSettled()
  {
    _rig.Begin();
    Wait(1200);
  }

  public static IEnumerable<object[]> Thresholds() =>
    [
      ["health", "currenthealth", "health", 20.0, 0.5],
      ["health", "maxhealth", "maxHealth", 20.0, 0.5],
      ["hunger", "currentsaturation", "satiety", 1500.0, 10.0],
      ["hunger", "fruitLevel", "fruit", 0.0, 10.0],
      ["hunger", "vegetableLevel", "vegetable", 0.0, 10.0],
      ["hunger", "proteinLevel", "protein", 0.0, 10.0],
      ["hunger", "grainLevel", "grain", 0.0, 10.0],
      ["hunger", "dairyLevel", "dairy", 0.0, 10.0],
      ["bodyTemp", "bodytemp", "bodyTemp", 37.0, 0.5],
    ];

  // Fails when a field's threshold is raised, so a change of 1.2 steps is not written.
  [Theory]
  [MemberData(nameof(Thresholds))]
  public void A_change_past_the_threshold_gives_one_entry_with_only_that_field(
    string tree,
    string key,
    string field,
    double start,
    double step
  )
  {
    BeginSettled();

    _rig.Vital(tree, key, (float)(start + step * 1.2));
    Wait(300);

    JObject entry = Assert.Single(Of("player"));
    Assert.Equal(start + step * 1.2, (double)entry[field]!, 2);
    Assert.Equal(
      [field],
      entry.Properties().Select(p => p.Name).Except(["kind", "t", "costMs"])
    );
    Wait(300);
    Assert.Single(Of("player"));
  }

  // Fails when a field's threshold is lowered, so a change of 0.6 steps is written.
  [Theory]
  [MemberData(nameof(Thresholds))]
  public void A_change_below_the_threshold_gives_none(
    string tree,
    string key,
    string field,
    double start,
    double step
  )
  {
    BeginSettled();

    _rig.Vital(tree, key, (float)(start + step * 0.6));
    Wait(300);

    Assert.Empty(Of("player"));
  }

  // Fails when the last value compared is the one just read and not the one last written: two changes of 0.3
  // are then never written.
  [Fact]
  public void Small_changes_add_up_against_the_last_written_value()
  {
    BeginSettled();

    _rig.Vital("health", "currenthealth", 19.7f);
    Wait(300);
    Assert.Empty(Of("player"));
    _rig.Vital("health", "currenthealth", 19.4f);
    Wait(300);

    Assert.Equal(19.4, (double)Assert.Single(Of("player"))["health"]!, 2);
  }

  // Fails when a change of game mode is not written, or when the entry carries the fields that did not change.
  [Fact]
  public void A_game_mode_change_gives_one_entry_with_the_mode_alone()
  {
    BeginSettled();

    _rig.Player.WorldData.CurrentGameMode.Returns(EnumGameMode.Creative);
    Wait(300);

    JObject entry = Assert.Single(Of("player"));
    Assert.Equal("Creative", (string?)entry["gameMode"]);
    Assert.Null(entry["health"]);
    Assert.Null(entry["pos"]);
  }

  // Fails when a tick with nothing changed writes an entry.
  [Fact]
  public void An_unchanged_tick_gives_none()
  {
    BeginSettled();

    Wait(3000);

    Assert.Empty(Of("player"));
  }

  // Fails when the distance is not checked, or its limit is raised past 2 blocks.
  [Fact]
  public void Moving_two_blocks_gives_a_position_entry_and_half_a_block_none()
  {
    BeginSettled();

    _rig.Player.Entity.Pos.SetPos(101, 64, 200.5);
    Wait(300);
    Assert.Empty(Of("player"));
    _rig.Player.Entity.Pos.SetPos(102.5, 64, 200.5);
    Wait(300);

    JObject entry = Assert.Single(Of("player"));
    Assert.Equal([102.5, 64, 200.5], entry["pos"]!.Select(v => (double)v));
    Assert.NotNull(entry["look"]);
    Assert.Null(entry["health"]);
  }

  // Fails when the turn limit is raised past 20 degrees, lowered under 10, or when a yaw across 360 degrees
  // is measured the long way round.
  [Fact]
  public void Turning_past_15_degrees_gives_an_entry_and_across_the_wrap_none()
  {
    BeginSettled();

    _rig.Player.Entity.Pos.Yaw = (float)(10 * Math.PI / 180);
    Wait(300);
    Assert.Empty(Of("player"));
    _rig.Player.Entity.Pos.Yaw = (float)(20 * Math.PI / 180);
    Wait(300);
    JObject turned = Assert.Single(Of("player"));
    Assert.Equal(20, (double)turned["look"]![0]!, 1);

    Wait(1200);
    _rig.Player.Entity.Pos.Yaw = (float)(355 * Math.PI / 180);
    Wait(300);
    Assert.Equal(2, Of("player").Count);
    Wait(1200);
    _rig.Player.Entity.Pos.Yaw = (float)(5 * Math.PI / 180);
    Wait(300);
    Assert.Equal(2, Of("player").Count);
  }

  // Fails when a pitch change is ignored.
  [Fact]
  public void Looking_down_past_15_degrees_gives_an_entry()
  {
    BeginSettled();

    _rig.Player.Entity.Pos.Pitch = (float)(30 * Math.PI / 180);
    Wait(300);

    Assert.Equal(30, (double)Assert.Single(Of("player"))["look"]![1]!, 1);
  }

  // Fails when the interval is dropped, so the second move within the same second is written too.
  [Fact]
  public void A_second_move_within_the_second_gives_none_until_it_has_passed()
  {
    BeginSettled();
    _rig.Player.Entity.Pos.SetPos(102.5, 64, 200.5);
    Wait(100);
    Assert.Single(Of("player"));

    _rig.Player.Entity.Pos.SetPos(105, 64, 200.5);
    Wait(300);
    Assert.Single(Of("player"));
    Wait(1000);
    Assert.Single(Of("player"));
    Wait(100);

    Assert.Equal(2, Of("player").Count);
    Assert.Equal(105, (double)Of("player")[1]["pos"]![0]!, 2);
  }

  // Fails when the header leaves the player out or reads another tree's value.
  [Fact]
  public void The_server_header_holds_the_values_at_start()
  {
    _rig.Vital("health", "currenthealth", 17);
    _rig.Vital("hunger", "grainLevel", 33);
    _rig.Vital("bodyTemp", "bodytemp", 36.5f);
    _rig.Begin();

    var control = _rig
      .Channels.SentToClients.OfType<RecorderControlPacket>()
      .First(c => c.Op == RecorderOp.Start);
    JObject player = (JObject)JObject.Parse(control.HeaderJson)["player"]!;

    Assert.Equal(17, (double)player["health"]!);
    Assert.Equal(20, (double)player["maxHealth"]!);
    Assert.Equal(1500, (double)player["satiety"]!);
    Assert.Equal(33, (double)player["grain"]!);
    Assert.Equal(36.5, (double)player["bodyTemp"]!);
    Assert.Equal("Guest", (string?)player["gameMode"]);
    Assert.Equal([100.5, 64, 200.5], player["pos"]!.Select(v => (double)v));
  }

  // Fails when the entry leaves out the block and its position, the type, or the health after.
  [Fact]
  public void A_block_damage_gives_an_entry_with_its_source_and_health_after()
  {
    BeginSettled();

    _rig.Damage(
      new DamageSource
      {
        Source = EnumDamageSource.Block,
        Type = EnumDamageType.Fire,
        SourceBlock = TestBlocks.Configure(new Block(), "game:fire", 9),
        SourcePos = new Vec3d(103.5, 64.2, 201.9),
      },
      3
    );

    JObject entry = Assert.Single(Of("damage"));
    Assert.Equal(3, (double)entry["amount"]!);
    Assert.Equal("Fire", (string?)entry["type"]);
    Assert.Equal("Block", (string?)entry["source"]!["kind"]);
    Assert.Equal("game:fire", (string?)entry["source"]!["block"]);
    Assert.Equal([103, 64, 201], entry["source"]!["pos"]!.Select(v => (int)v));
    Assert.Equal(17, (double)entry["healthAfter"]!);
    Assert.NotNull(entry["costMs"]);
  }

  // Fails when the entity code of the source is left out.
  [Fact]
  public void An_entity_damage_names_the_entity()
  {
    BeginSettled();
    var attacker = _rig.World.Made<Vintagestory.API.Common.Entities.Entity>();
    attacker.Code = new AssetLocation("game:drifter-normal");

    _rig.Damage(
      new DamageSource
      {
        Source = EnumDamageSource.Entity,
        Type = EnumDamageType.SlashingAttack,
        SourceEntity = attacker,
      },
      4.25f
    );

    JObject entry = Assert.Single(Of("damage"));
    Assert.Equal("game:drifter-normal", (string?)entry["source"]!["entity"]);
    Assert.Equal(4.25, (double)entry["amount"]!, 2);
    Assert.Equal(15.75, (double)entry["healthAfter"]!, 2);
  }

  // Fails when healing is written as damage.
  [Fact]
  public void Healing_gives_no_damage_entry()
  {
    BeginSettled();

    _rig.Damage(
      new DamageSource
      {
        Source = EnumDamageSource.Unknown,
        Type = EnumDamageType.Heal,
      },
      2
    );

    Assert.Empty(Of("damage"));
  }

  // Fails when damage of nothing is written.
  [Fact]
  public void Damage_of_nothing_gives_no_entry()
  {
    BeginSettled();

    _rig.Damage(
      new DamageSource
      {
        Source = EnumDamageSource.Block,
        Type = EnumDamageType.Fire,
      },
      0
    );

    Assert.Empty(Of("damage"));
  }

  // Fails when the stop leaves the behaviour on the entity.
  [Fact]
  public void Stopping_removes_the_damage_behaviour()
  {
    BeginSettled();
    RecorderDamage hook = _rig.DamageHook!;

    _rig.System.Stop(_rig.Player);

    _rig.Player.Entity.Received().RemoveBehavior(hook);
  }

  // Fails when a recording dropped without a stop leaves the behaviour on the entity.
  [Fact]
  public void A_disconnect_removes_the_damage_behaviour()
  {
    BeginSettled();
    RecorderDamage hook = _rig.DamageHook!;

    _rig.World.Api.Event.PlayerDisconnect += Raise.Event<PlayerDelegate>(
      _rig.Player
    );

    _rig.Player.Entity.Received().RemoveBehavior(hook);
  }
}
#endif
