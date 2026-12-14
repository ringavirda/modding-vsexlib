#if GAME_GE_1_22
using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace ExpandedLib.Recording;

/// <summary>The recipe a crafted stack came from.</summary>
internal static class RecorderRecipes
{
  /// <summary>The recipe the player's crafting grid has matched.</summary>
  /// <returns><c>output</c>, the code of <paramref name="crafted"/>, and <c>name</c>, the matched grid recipe's
  /// name, left out when the player has no crafting grid or it matches none.</returns>
  public static JObject? Matching(IServerPlayer player, ItemStack crafted)
  {
    if (crafted.Collectible == null)
      return null;
    var recipe = new JObject
    {
      ["output"] = crafted.Collectible.Code.ToString(),
    };
    object? grid = player.InventoryManager.GetOwnInventory(
      GlobalConstants.craftingInvClassName
    );
    object? matched = grid
      ?.GetType()
      .GetField("MatchingRecipe", BindingFlags.Public | BindingFlags.Instance)
      ?.GetValue(grid);
    if ((matched as GridRecipe)?.Name is { } name)
      recipe["name"] = name.ToString();
    return recipe;
  }
}
#endif
