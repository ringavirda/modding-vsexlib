using System;
using System.Linq;
using System.Text;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;
#if GAME_GE_1_22
using CraftingRecipe = Vintagestory.API.Common.IRecipeBase;
#elif GAME_GE_1_21
using CraftingRecipe = Vintagestory.API.Common.GridRecipe;
#endif

namespace ExpandedLib.Industry.Metals;

/// <summary>
/// Carries a stack's <see cref="Grades"/> grade onto what is crafted from it, scales durability, mining
/// speed and attack power by the ladder's factors where durability is above 1, and adds the info line.
/// Before 1.22 the behaviour hooks for durability, mining speed and attack power do not exist, so
/// there only the grade carry and the info line apply.
/// </summary>
[CollectibleBehaviorRegister("graded")]
public sealed class CollectibleBehaviorGrade(CollectibleObject collObj)
  : CollectibleBehavior(collObj) {
  /// <summary>Gives every item of <paramref name="api"/>'s world that belongs to a ladder in
  /// <see cref="GradeLadders.Shared"/> a <see cref="CollectibleBehaviorGrade"/> at the head of its
  /// behaviours, so its info line leads whatever attaches later. An item that already has one is left.</summary>
  /// <returns>How many items gained the behaviour.</returns>
  public static int Attach(ICoreAPI api) {
    int attached = 0;
    foreach (Item item in api.World.Items) {
      if (
        GradeLadders.Shared.For(item) == null
        || item.GetCollectibleBehavior<CollectibleBehaviorGrade>(false) != null
      )
        continue;
      var grade = new CollectibleBehaviorGrade(item);
      grade.Initialize(new JsonObject(new JObject()));
      item.CollectibleBehaviors = [grade, .. item.CollectibleBehaviors];
      attached++;
    }
    return attached;
  }

#if GAME_GE_1_22
  // Vanilla's default durability of 1 marks an item that does not wear out (an ingot, a head, a
  // plate); the factors would otherwise give it a printed attack power.
  private bool Wears => collObj.Durability > 1;

  private GradeStep? Scaling(ItemStack stack) =>
    Wears && ExlibValues.GradeEffects ? Grades.StepOf(stack) : null;
#endif

  /// <summary>Sets the output to the lowest grade among the input slots' members, replacing a grade
  /// the recipe copied. The default crafting handling still runs.</summary>
  public override void OnCreatedByCrafting(
    ItemSlot[] allInputSlots,
    ItemSlot outputSlot,
#if GAME_GE_1_21
    CraftingRecipe byRecipe,
#endif
    ref EnumHandling bhHandling
  ) {
    if (outputSlot.Itemstack is { } output)
      Grades.Set(output, Grades.Lowest(allInputSlots.Select(s => s.Itemstack)));
  }

#if GAME_GE_1_22
  /// <inheritdoc/>
  public override int GetMaxDurability(
    ItemStack itemstack,
    int durability,
    ref EnumHandling bhHandling
  )
  {
    if (Scaling(itemstack) is not { } step)
      return durability;
    bhHandling = EnumHandling.Handled;
    return (int)Math.Round(durability * step.Durability);
  }

  /// <inheritdoc/>
  public override int GetRemainingDurability(
    ItemStack itemstack,
    int remainingDurability,
    ref EnumHandling bhHandling
  )
  {
    if (!Wears || Grades.StepOf(itemstack) == null)
      return remainingDurability;
    int max = collObj.GetMaxDurability(itemstack);
    if (remainingDurability <= max)
      return remainingDurability;
    bhHandling = EnumHandling.Handled;
    return max;
  }

  /// <inheritdoc/>
  public override float GetMiningSpeed(
    ItemStack itemstack,
    BlockSelection blockSel,
    Block block,
    IPlayer forPlayer,
    ref EnumHandling bhHandling
  ) => GetMiningSpeedModifier(itemstack, ref bhHandling);

  /// <inheritdoc/>
  public override float GetMiningSpeedModifier(
    ItemStack itemstack,
    ref EnumHandling bhHandling
  )
  {
    if (collObj is ItemWearable || Scaling(itemstack) is not { } step)
      return 1f;
    bhHandling = EnumHandling.Handled;
    return step.Speed;
  }

  /// <inheritdoc/>
  public override float GetAttackPower(
    ItemStack itemstack,
    float attackPower,
    ref EnumHandling bhHandling
  )
  {
    if (collObj is ItemWearable || Scaling(itemstack) is not { } step)
      return attackPower;
    bhHandling = EnumHandling.Handled;
    return attackPower * step.Attack;
  }
#endif

  /// <summary>Adds the grade's name on a line of its own for grade 2 and above; grade 1 adds none.
  /// The line does not depend on the grade effects option.</summary>
  public override void GetHeldItemInfo(
    ItemSlot inSlot,
    StringBuilder dsc,
    IWorldAccessor world,
    bool withDebugInfo
  ) {
    if (Grades.StepOf(inSlot.Itemstack) is { Grade: > 1 } step)
      dsc.AppendLine(Lang.Get(step.Name));
  }
}
