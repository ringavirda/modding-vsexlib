#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using ExpandedLib.Industry;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A ladder with an anchor: each stat of a member moves toward its twin's by the grade's share, and falls
/// back to the grade's factor where the twin is lower or absent.</summary>
[Collection("Grades")] // the ladders and the GradeEffects option are process-wide
public sealed class GradeAnchorTests : IDisposable
{
  private const string Ladder = """
    {
      "code": "iron",
      "anchor": "meteoriciron",
      "grades": [
        { "grade": 1, "name": "test:g1", "durability": 1.0, "speed": 1.0, "attack": 1.0 },
        { "grade": 2, "name": "test:g2", "durability": 1.2, "speed": 1.1, "attack": 1.04, "toward": 0.5 },
        { "grade": 3, "name": "test:g3", "durability": 1.4, "speed": 1.2, "attack": 1.08, "toward": 1.0 }
      ],
      "members": [ "test:*-iron" ]
    }
    """;

  private readonly TestWorld _world = new();
  private readonly bool _effects = IndustryValues.GradeEffects;
  private readonly Item _pick;
  private readonly Item _hoe;
  private readonly Item _knife;
  private readonly Item _armour;
  private readonly Block _stone = new()
  {
    BlockMaterial = EnumBlockMaterial.Stone,
  };
  private readonly Block _soil = new()
  {
    BlockMaterial = EnumBlockMaterial.Soil,
  };
  private readonly Block _wood = new()
  {
    BlockMaterial = EnumBlockMaterial.Wood,
  };

  public GradeAnchorTests()
  {
    _pick = Tool(
      "pickaxe",
      1000,
      2f,
      new() { [EnumBlockMaterial.Stone] = 6f, [EnumBlockMaterial.Soil] = 3f }
    );
    Tool(
      "pickaxe",
      1300,
      3f,
      new() { [EnumBlockMaterial.Stone] = 8f, [EnumBlockMaterial.Soil] = 2f },
      "meteoriciron"
    );
    _hoe = Tool("hoe", 500, 2.25f, new() { [EnumBlockMaterial.Soil] = 4.5f });
    Tool(
      "hoe",
      600,
      0.5f,
      new() { [EnumBlockMaterial.Soil] = 5f },
      "meteoriciron"
    );
    _knife = Tool("knife", 400, 3f, new() { [EnumBlockMaterial.Plant] = 4f });
    _armour = new ItemWearable
    {
      Code = new AssetLocation("test:armorbody-iron"),
      ItemId = 910,
      Durability = 500,
    };
    _world.Register(_armour);
    _world.Register(
      new ItemWearable
      {
        Code = new AssetLocation("test:armorbody-meteoriciron"),
        ItemId = 911,
        Durability = 600,
      }
    );

    GradeLadders.Shared.Clear();
    GradeLadderLoader.Load(
      [("test:config/gradeladders/iron.json", Ladder)],
      GradeLadders.Shared
    );
    GradeLadders.Shared.Resolve(_world.Api.World.Collectibles);
    CollectibleBehaviorGrade.Attach(_world.Api);
  }

  private Item Tool(
    string kind,
    int durability,
    float attack,
    Dictionary<EnumBlockMaterial, float> speeds,
    string metal = "iron"
  )
  {
    Item item = _world.RegisterItem($"test:{kind}-{metal}");
    item.Durability = durability;
    item.AttackPower = attack;
    item.MiningSpeed = speeds;
    return item;
  }

  public void Dispose()
  {
    IndustryValues.Edit(c => c.GradeEffects = _effects);
    GradeLadders.Shared.Clear();
    _world.Dispose();
  }

  private static ItemStack Stack(Item item, int grade)
  {
    var stack = new ItemStack(item);
    stack.Attributes.SetInt(Grades.Attribute, grade);
    return stack;
  }

  private float Speed(Item item, int grade, Block block)
  {
    var handling = EnumHandling.PassThrough;
    return item.GetCollectibleBehavior<CollectibleBehaviorGrade>(false)!
      .GetMiningSpeed(
        Stack(item, grade),
        new BlockSelection { Position = new BlockPos(1, 1, 1) },
        block,
        null!,
        ref handling
      );
  }

  // Fails when the share is not applied: No. 2 reads the twin's 1300 or the flat 1.2 (1200).
  [Fact]
  public void Durability_moves_toward_the_twin_by_the_share()
  {
    Assert.Equal(1150, _pick.GetMaxDurability(Stack(_pick, 2)));
    Assert.Equal(1300, _pick.GetMaxDurability(Stack(_pick, 3)));
  }

  // Fails when the lower-twin check is dropped: the hoe's attack falls from 2.25 to 0.5 at No. 3.
  [Fact]
  public void A_lower_twin_stat_takes_the_flat_factor()
  {
    Assert.Equal(2.25f * 1.08f, _hoe.GetAttackPower(Stack(_hoe, 3)), 3);
    Assert.Equal(2.25f * 1.04f, _hoe.GetAttackPower(Stack(_hoe, 2)), 3);
    Assert.Equal(550, _hoe.GetMaxDurability(Stack(_hoe, 2)));
  }

  // Fails when attack is read from the grade's factor only: the pick's No. 3 attack stays 2 * 1.08.
  [Fact]
  public void Attack_moves_toward_the_twin()
  {
    Assert.Equal(3f, _pick.GetAttackPower(Stack(_pick, 3)), 3);
    Assert.Equal(2.5f, _pick.GetAttackPower(Stack(_pick, 2)), 3);
  }

  // Fails when the ratio is taken for one material and used for all: soil would follow stone.
  [Fact]
  public void Mining_speed_follows_the_twin_per_material()
  {
    Assert.Equal(7f, 6f * Speed(_pick, 2, _stone), 3);
    Assert.Equal(8f, 6f * Speed(_pick, 3, _stone), 3);
    Assert.Equal(3f * 1.2f, 3f * Speed(_pick, 3, _soil), 3);
    Assert.Equal(1.2f, Speed(_pick, 3, _wood), 3);
  }

  // Fails when the info modifier is also given the material ratio in the mining path, or the flat factor: it must
  // answer the fastest material's ratio, the one the mining path gives for stone.
  [Fact]
  public void The_info_modifier_answers_for_the_fastest_material()
  {
    float ratio = _pick.GetMiningSpeedModifier(Stack(_pick, 3));
    Assert.Equal(8f / 6f, ratio, 3);
    Assert.Equal(ratio, Speed(_pick, 3, _stone), 3);
  }

  // Fails when a member with no twin is not given the factors.
  [Fact]
  public void A_member_without_a_twin_takes_the_factors()
  {
    ItemStack knife = Stack(_knife, 3);
    Assert.Equal(560, _knife.GetMaxDurability(knife));
    Assert.Equal(3f * 1.08f, _knife.GetAttackPower(knife), 3);
    Assert.Equal(1.2f, Speed(_knife, 3, _wood), 3);
    Assert.Equal(1.2f, Speed(_knife, 3, _stone), 3);
  }

  // Fails when armour is given the anchor's attack or speed, or ignores the twin's durability.
  [Fact]
  public void Armour_takes_the_twins_durability_only()
  {
    Assert.Equal(550, _armour.GetMaxDurability(Stack(_armour, 2)));
    Assert.Equal(600, _armour.GetMaxDurability(Stack(_armour, 3)));
    Assert.Equal(1f, _armour.GetMiningSpeedModifier(Stack(_armour, 3)));
    Assert.Equal(
      _armour.AttackPower,
      _armour.GetAttackPower(Stack(_armour, 3)),
      3
    );
  }

  // Fails when the option is not read on the anchored path.
  [Fact]
  public void Option_off_scales_nothing()
  {
    IndustryValues.Edit(c => c.GradeEffects = false);

    Assert.Equal(1000, _pick.GetMaxDurability(Stack(_pick, 3)));
    Assert.Equal(2f, _pick.GetAttackPower(Stack(_pick, 3)), 3);
    Assert.Equal(1f, Speed(_pick, 3, _stone), 3);
  }

  // Fails when the clamp is removed: a pick worn to 1300 as No. 3 keeps 1300 once the option is off.
  [Fact]
  public void A_worn_tool_is_clamped_to_its_new_maximum()
  {
    ItemStack stack = Stack(_pick, 3);
    stack.Attributes.SetInt("durability", 1300);
    IndustryValues.Edit(c => c.GradeEffects = false);

    Assert.Equal(1000, _pick.GetRemainingDurability(stack));
  }
}
#endif
