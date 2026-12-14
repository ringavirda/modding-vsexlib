#if GAME_GE_1_22
using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace ExpandedLib.Recording;

/// <summary>Tells the recorder when the game is about to wear or break a recording player's tool: the game has no
/// event for either.</summary>
internal static class RecorderToolPatches
{
  [HarmonyPatch(
    typeof(CollectibleObject),
    nameof(CollectibleObject.DamageItem),
    typeof(IWorldAccessor),
    typeof(Entity),
    typeof(ItemSlot),
    typeof(int),
    typeof(bool)
  )]
  internal static class Wear
  {
    internal static void Prefix(
      IWorldAccessor world,
      Entity byEntity,
      ItemSlot itemSlot
    ) => Arm(world, byEntity, itemSlot, broken: false);
  }

  [HarmonyPatch(
    typeof(CollectibleObject),
    nameof(CollectibleObject.DestroyItem),
    typeof(IWorldAccessor),
    typeof(Entity),
    typeof(ItemSlot)
  )]
  internal static class Break
  {
    internal static void Prefix(
      IWorldAccessor world,
      Entity byEntity,
      ItemSlot itemSlot
    ) => Arm(world, byEntity, itemSlot, broken: true);
  }

  // Nothing thrown here may reach the tool: the game's own damage runs next and alone.
  private static void Arm(
    IWorldAccessor world,
    Entity byEntity,
    ItemSlot itemSlot,
    bool broken
  )
  {
    try
    {
      if (
        world.Api.Side == EnumAppSide.Server
        && byEntity is EntityPlayer
        && world.Api.ModLoader.GetModSystem<PlayRecorderModSystem>()
          is { } recorder
      )
        recorder.Tooled(byEntity, itemSlot, broken);
    }
    catch (Exception e)
    {
      world.Api.Logger.Error(
        "Play recording tool use not noted: {0}",
        e.Message
      );
    }
  }
}
#endif
