using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ExpandedLib.Industry;
using ExpandedLib.Industry.Metals;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>The grade behaviour: where it attaches, the grade it gives a crafted output, the factors it puts on the item and its info line.</summary>
[Collection("Grades")] // the ladders and the GradeEffects option are process-wide
public sealed class CollectibleBehaviorGradeTests : IDisposable {
  private readonly GradeFixture _f = new();
  private readonly bool _effects = IndustryValues.GradeEffects;

  public void Dispose() {
    IndustryValues.Edit(c => c.GradeEffects = _effects);
    _f.Dispose();
  }

  private static void Effects(bool on) =>
    IndustryValues.Edit(c => c.GradeEffects = on);

#if GAME_GE_1_22
  private static GridRecipe Recipe(string copyFrom, Item output)
  {
    var ingredients = new[]
    {
      Ingredient("A", "test:*-iron"),
      Ingredient("B", "test:*"),
    };
    return new GridRecipe
    {
      Width = 2,
      Height = 1,
      Ingredients = ingredients.ToDictionary(i => i.Id),
      ResolvedIngredients = ingredients,
      Output = new CraftingRecipeIngredient
      {
        Type = EnumItemClass.Item,
        Code = output.Code,
        ResolvedItemStack = new ItemStack(output),
      },
      CopyAttributesFrom = copyFrom,
    };
  }

  private static CraftingRecipeIngredient Ingredient(string id, string code) =>
    new()
    {
      Id = id,
      Type = EnumItemClass.Item,
      Code = new AssetLocation(code),
      MatchingType = EnumRecipeMatchType.AdvancedWildcard,
    };

  private ItemStack Craft(
    ItemStack first,
    ItemStack second,
    string? copyFrom = null
  )
  {
    var output = new DummySlot();
    Recipe(copyFrom!, _f.Pickaxe)
      .GenerateOutputStack(
        [new DummySlot(first), new DummySlot(second)],
        output
      );
    return output.Itemstack;
  }
#endif

  #region Attachment

  // Fails when Attach gives the behaviour to every item, not only the ladder's members.
  [Fact]
  public void Attached_to_members_only() {
    Assert.NotEmpty(
      _f.Ingot.CollectibleBehaviors.OfType<CollectibleBehaviorGrade>()
    );
    Assert.NotEmpty(
      _f.Armour.CollectibleBehaviors.OfType<CollectibleBehaviorGrade>()
    );
    Assert.Empty(_f.Stick.CollectibleBehaviors);
  }

  // Fails when Attach appends instead of prepending: an item's own behaviours would put their info lines first.
  [Fact]
  public void Attached_first() {
    using var f = new GradeFixture(attach: false);
    f.Head.CollectibleBehaviors = [new Probe(f.Head)];

    int attached = CollectibleBehaviorGrade.Attach(f.World.Api);

    Assert.Equal(5, attached);
    Assert.IsType<CollectibleBehaviorGrade>(f.Head.CollectibleBehaviors[0]);
    Assert.IsType<Probe>(f.Head.CollectibleBehaviors[1]);
    Assert.Equal(0, CollectibleBehaviorGrade.Attach(f.World.Api));
  }

  private sealed class Probe(CollectibleObject collObj)
    : CollectibleBehavior(collObj);

  #endregion

#if GAME_GE_1_22
  #region Crafting

  // Fails when the output takes the highest grade of its inputs, not the lowest.
  [Fact]
  public void Craft_takes_the_lowest_member()
  {
    ItemStack output = Craft(
      GradeFixture.Stack(_f.Head, 3),
      GradeFixture.Stack(_f.Head)
    );

    Assert.Equal(1, Grades.Of(output));
    Assert.False(output.Attributes.HasAttribute(Grades.Attribute));
  }

  // Fails when a non-member input is read as a plain 1: the stick drags a No. 2 head to No. 1.
  [Fact]
  public void Stick_is_not_counted()
  {
    ItemStack output = Craft(
      GradeFixture.Stack(_f.Head, 2),
      GradeFixture.Stack(_f.Stick)
    );

    Assert.Equal(2, Grades.Of(output));
  }

  // Fails when the carry is skipped for an output that already holds a grade copied from an input.
  [Fact]
  public void Copied_grade_is_overridden()
  {
    ItemStack output = Craft(
      GradeFixture.Stack(_f.Head, 3),
      GradeFixture.Stack(_f.Ingot, 2),
      copyFrom: "A"
    );

    Assert.Equal(2, Grades.Of(output));
  }

  // Fails when the carry is skipped altogether.
  [Fact]
  public void Craft_carries_the_head_grade_to_the_tool()
  {
    ItemStack output = Craft(
      GradeFixture.Stack(_f.Head, 3),
      GradeFixture.Stack(_f.Stick)
    );

    Assert.Equal(3, Grades.Of(output));
  }

  #endregion
#endif

#if GAME_GE_1_22
  #region Stats

  // Fails when the factor is read from the grade below: No. 3 gives 1150.
  [Fact]
  public void No3_durability_is_x130()
  {
    Assert.Equal(
      1300,
      _f.Pickaxe.GetMaxDurability(GradeFixture.Stack(_f.Pickaxe, 3))
    );
    Assert.Equal(
      1150,
      _f.Pickaxe.GetMaxDurability(GradeFixture.Stack(_f.Pickaxe, 2))
    );
    Assert.Equal(
      1000,
      _f.Pickaxe.GetMaxDurability(GradeFixture.Stack(_f.Pickaxe))
    );
  }

  // Fails when only GetMiningSpeedModifier is overridden: the game's mining path reads GetMiningSpeed.
  [Fact]
  public void Mining_speed_scales_through_GetMiningSpeed()
  {
    var handling = EnumHandling.PassThrough;

    float speed = _f.Behaviour(_f.Pickaxe)
      .GetMiningSpeed(
        GradeFixture.Stack(_f.Pickaxe, 3),
        null!,
        null!,
        null!,
        ref handling
      );

    Assert.Equal(1.1f, speed);
    Assert.Equal(EnumHandling.Handled, handling);
    float plain = _f.Pickaxe.GetMiningSpeedModifier(
      GradeFixture.Stack(_f.Pickaxe)
    );
    Assert.Equal(
      plain * 1.1f,
      _f.Pickaxe.GetMiningSpeedModifier(GradeFixture.Stack(_f.Pickaxe, 3)),
      3
    );
  }

  // Fails when attack power is not scaled.
  [Fact]
  public void Attack_power_scales()
  {
    Assert.Equal(
      2.2f,
      _f.Pickaxe.GetAttackPower(GradeFixture.Stack(_f.Pickaxe, 3)),
      3
    );
    Assert.Equal(
      2f,
      _f.Pickaxe.GetAttackPower(GradeFixture.Stack(_f.Pickaxe)),
      3
    );
  }

  // Fails when the wearable check is removed: armour gains attack power and mining speed.
  [Fact]
  public void Armour_scales_durability_only()
  {
    ItemStack graded = GradeFixture.Stack(_f.Armour, 3);
    ItemStack plain = GradeFixture.Stack(_f.Armour);

    Assert.Equal(650, _f.Armour.GetMaxDurability(graded));
    Assert.Equal(3f, _f.Armour.GetAttackPower(graded), 3);
    Assert.Equal(
      _f.Armour.GetMiningSpeedModifier(plain),
      _f.Armour.GetMiningSpeedModifier(graded),
      3
    );
  }

  // Fails when the clamp is removed: a No. 3 pick worn to 1300 stays at 1300 once the option is off.
  [Fact]
  public void Remaining_durability_never_exceeds_max()
  {
    ItemStack stack = GradeFixture.Stack(_f.Pickaxe, 3);
    stack.Attributes.SetInt("durability", 1300);
    Assert.Equal(1300, _f.Pickaxe.GetRemainingDurability(stack));

    Effects(false);

    Assert.Equal(1000, _f.Pickaxe.GetRemainingDurability(stack));
  }

  // Fails when the clamp touches remaining durability below the maximum.
  [Fact]
  public void Remaining_durability_below_max_is_kept()
  {
    ItemStack stack = GradeFixture.Stack(_f.Pickaxe, 3);
    stack.Attributes.SetInt("durability", 400);

    Assert.Equal(400, _f.Pickaxe.GetRemainingDurability(stack));
  }

  // Fails when the durability check is removed: a head or plate at vanilla's default durability of 1 gains attack and mining speed.
  [Fact]
  public void Item_without_durability_is_not_scaled()
  {
    ItemStack graded = GradeFixture.Stack(_f.Head, 3);

    Assert.Equal(1, _f.Head.GetMaxDurability(graded));
    Assert.Equal(2f, _f.Head.GetAttackPower(graded), 3);
    Assert.Equal(
      _f.Head.GetMiningSpeedModifier(GradeFixture.Stack(_f.Head)),
      _f.Head.GetMiningSpeedModifier(graded),
      3
    );
  }

  // Fails when the option is not read: durability, attack and mining speed stay scaled with it off.
  [Fact]
  public void Option_off_scales_nothing()
  {
    ItemStack graded = GradeFixture.Stack(_f.Pickaxe, 3);
    float plainSpeed = _f.Pickaxe.GetMiningSpeedModifier(
      GradeFixture.Stack(_f.Pickaxe)
    );
    Effects(false);

    Assert.Equal(1000, _f.Pickaxe.GetMaxDurability(graded));
    Assert.Equal(2f, _f.Pickaxe.GetAttackPower(graded), 3);
    Assert.Equal(plainSpeed, _f.Pickaxe.GetMiningSpeedModifier(graded), 3);
    Assert.Equal(3, Grades.Of(graded));
  }

  #endregion
#endif

  #region Item info

  // Fails when the line names the wrong grade: the index is off by one.
  [Fact]
  public void Line_names_the_grade() {
    Assert.Equal(
      "test:grade-iron-3" + Environment.NewLine,
      LineOf(_f.Pickaxe, GradeFixture.Stack(_f.Pickaxe, 3))
    );
    Assert.Equal(
      "test:grade-iron-2" + Environment.NewLine,
      LineOf(_f.Ingot, GradeFixture.Stack(_f.Ingot, 2))
    );
  }

  // Fails when a plain member shows a line.
  [Fact]
  public void No_line_on_grade_one() =>
    Assert.Equal("", LineOf(_f.Pickaxe, GradeFixture.Stack(_f.Pickaxe)));

  // Fails when the line is gated on the option.
  [Fact]
  public void Option_off_keeps_the_line() {
    Effects(false);

    Assert.Equal(
      "test:grade-iron-2" + Environment.NewLine,
      LineOf(_f.Pickaxe, GradeFixture.Stack(_f.Pickaxe, 2))
    );
  }

  // The behaviour's own contribution, apart from the item's class lines.
  private string LineOf(Item item, ItemStack stack) {
    var text = new StringBuilder();
    _f.Behaviour(item)
      .GetHeldItemInfo(new DummySlot(stack), text, null!, false);
    return text.ToString();
  }

  #endregion
}
