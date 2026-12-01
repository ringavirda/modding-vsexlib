using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Registries;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace ExpandedLib.Industry.Metals;

/// <summary>
/// A metal plate whose ingot and work item live in the plate's own domain. Vanilla's
/// <c>ItemMetalPlate</c> looks both up in the game domain and throws for a plate emitted by
/// <see cref="MetalFamilyEmitter"/> in another one.
/// </summary>
[ItemRegister]
internal sealed class ItemDomainMetalPlate : ItemMetalPlate, IAnvilWorkable {
  public new List<SmithingRecipe> GetMatchingRecipes(ItemStack stack) {
    Item? ingot = api.World.GetItem(
      new AssetLocation(Code.Domain, "ingot-" + Variant["metal"])
    );
    if (ingot == null)
      return [];

    var basemat = new ItemStack(ingot);
    return api.GetSmithingRecipes()
      .Where(r => r.Ingredient.SatisfiesAsIngredient(basemat))
      .Where(r =>
        r.Output.ResolvedItemstack.Collectible.Code != stack.Collectible.Code
      )
      .OrderBy(r => r.Output.ResolvedItemstack.Collectible.Code)
      .ToList();
  }

  public new ItemStack? TryPlaceOn(ItemStack stack, BlockEntityAnvil beAnvil) {
    if (!CanWork(stack))
      return null;

    Item? workItem = api.World.GetItem(
      new AssetLocation(Code.Domain, "workitem-" + Variant["metal"])
    );
    if (workItem == null)
      return null;

    var workItemStack = new ItemStack(workItem);
    workItemStack.Collectible.SetTemperature(
      api.World,
      workItemStack,
      stack.Collectible.GetTemperature(api.World, stack)
    );

    if (beAnvil.WorkItemStack == null) {
      CreateVoxels(ref beAnvil.Voxels);
    } else {
      if (
        !string.Equals(
          beAnvil.WorkItemStack.Collectible.Variant["metal"],
          stack.Collectible.Variant["metal"]
        )
      ) {
        if (api.Side == EnumAppSide.Client)
          (api as ICoreClientAPI)?.TriggerIngameError(
            this,
            "notequal",
            Lang.Get("Must be the same metal to add voxels")
          );
        return null;
      }

      if (AddVoxels(ref beAnvil.Voxels) == 0) {
        if (api.Side == EnumAppSide.Client)
          (api as ICoreClientAPI)?.TriggerIngameError(
            this,
            "requireshammering",
            Lang.Get("Try hammering down before adding additional voxels")
          );
        return null;
      }
    }

    return workItemStack;
  }
}
