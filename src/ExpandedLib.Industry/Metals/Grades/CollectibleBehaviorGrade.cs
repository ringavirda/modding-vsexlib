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
/// speed and attack power, and adds the info line. A ladder with an anchor moves each stat of a member
/// toward the member's anchor twin by the grade's <see cref="GradeStep.Toward"/> share; a stat whose twin
/// is lower, or a member with no twin, takes the grade's factor instead. Before 1.22 only the carry and the
/// info line apply.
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
        GradeLadders.Shared.For(item) is not { } ladder
        || item.GetCollectibleBehavior<CollectibleBehaviorGrade>(false) != null
      )
        continue;
      var grade = new CollectibleBehaviorGrade(item);
      grade.Initialize(new JsonObject(new JObject()));
#if GAME_GE_1_22
      grade.Bind(api, ladder);
#endif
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

  private ICoreAPI? _api;
  private Item? _twin;

  private void Bind(ICoreAPI api, GradeLadder ladder)
  {
    _api = api;
    _twin = null;
    if (ladder.Anchor == null)
      return;
    string[] path = collObj.Code.Path.Split('-');
    if (!path.Contains(ladder.Code))
      return;
    string twinPath = string.Join(
      '-',
      path.Select(p => p == ladder.Code ? ladder.Anchor : p)
    );
    _twin = api.World.GetItem(new AssetLocation(collObj.Code.Domain, twinPath));
  }

  // The factor that takes a stat from its own value toward the twin's by the grade's share; the grade's flat
  // factor when there is no twin or the twin's value is lower.
  private static float Ratio(
    float own,
    float? twin,
    float toward,
    float flat
  ) =>
    toward > 0f && own > 0f && twin is { } t && t >= own
      ? (own + toward * (t - own)) / own
      : flat;

  private float MaterialRatio(GradeStep step, EnumBlockMaterial material) =>
    _twin?.MiningSpeed is { } twin
    && collObj.MiningSpeed is { } own
    && own.TryGetValue(material, out float o)
    && twin.TryGetValue(material, out float t)
      ? Ratio(o, t, step.Toward, step.Speed)
      : step.Speed;

  // Vanilla reads this one only for the item info, which multiplies every listed material by it, so it
  // answers for the material the item mines fastest.
  private float HeadlineRatio(GradeStep step) =>
    collObj.MiningSpeed is { Count: > 0 } own && _twin != null
      ? MaterialRatio(step, own.MaxBy(m => m.Value).Key)
      : step.Speed;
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
    return (int)
      Math.Round(
        durability
          * Ratio(
            collObj.Durability,
            _twin?.Durability,
            step.Toward,
            step.Durability
          )
      );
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

  /// <summary>The ratio on the item's speed for <paramref name="block"/>'s material; the game's mining path
  /// reads this one. With no block, or an armour piece, it answers as <see cref="GetMiningSpeedModifier"/>.</summary>
  public override float GetMiningSpeed(
    ItemStack itemstack,
    BlockSelection blockSel,
    Block block,
    IPlayer forPlayer,
    ref EnumHandling bhHandling
  )
  {
    if (
      block == null
      || blockSel == null
      || _api == null
      || collObj is ItemWearable
      || Scaling(itemstack) is not { } step
    )
      return GetMiningSpeedModifier(itemstack, ref bhHandling);
    bhHandling = EnumHandling.Handled;
    return MaterialRatio(
      step,
      block.GetBlockMaterial(_api.World.BlockAccessor, blockSel.Position)
    );
  }

  /// <summary>The ratio the item info multiplies its listed speeds by; the game's mining path does not read
  /// it, so the speed is not applied twice.</summary>
  public override float GetMiningSpeedModifier(
    ItemStack itemstack,
    ref EnumHandling bhHandling
  )
  {
    if (collObj is ItemWearable || Scaling(itemstack) is not { } step)
      return 1f;
    bhHandling = EnumHandling.Handled;
    return HeadlineRatio(step);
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
    return attackPower
      * Ratio(
        collObj.AttackPower,
        _twin?.AttackPower,
        step.Toward,
        step.Attack
      );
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
