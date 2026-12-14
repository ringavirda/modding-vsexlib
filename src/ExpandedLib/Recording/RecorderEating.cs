#if GAME_GE_1_22
using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace ExpandedLib.Recording;

/// <summary>The behaviour added to the recording player's entity that tells the recorder the player ate:
/// <c>Collectible.tryEatStop</c> calls <c>ReceiveSaturation</c>, which calls each behaviour, before it takes the
/// eaten item out of the slot.</summary>
internal sealed class RecorderEating(Entity entity, Action ate)
  : EntityBehavior(entity)
{
  public override string PropertyName() => "exlibrecordereating";

  /// <summary>Calls <c>ate</c>.</summary>
  public override void OnEntityReceiveSaturation(
    float saturation,
    EnumFoodCategory foodCat = EnumFoodCategory.Unknown,
    float saturationLossDelay = 10,
    float nutritionGainMultiplier = 1f
  ) => ate();
}
#endif
