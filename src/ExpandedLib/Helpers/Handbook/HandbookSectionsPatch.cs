#if GAME_GE_1_22
using System.Collections.Generic;
using ExpandedLib.Catalogues;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace ExpandedLib.Helpers;

/// <summary>Adds the generated process lists to an item's handbook page, joined to vanilla's own Created by and
/// Ingredient for sections, then the generated sections of <see cref="HandbookSections"/>.</summary>
[HarmonyPatch(
  typeof(CollectibleBehaviorHandbookTextAndExtraInfo),
  nameof(CollectibleBehaviorHandbookTextAndExtraInfo.GetHandbookInfo)
)]
internal static class HandbookSectionsPatch
{
  public static void Postfix(
    ItemSlot inSlot,
    ICoreClientAPI capi,
    ActionConsumable<string> openDetailPageFor,
    ref RichTextComponentBase[] __result
  )
  {
    CollectibleObject? collectible = inSlot.Itemstack?.Collectible;
    if (collectible == null)
      return;

    var page = new List<RichTextComponentBase>(__result);
    foreach (
      HandbookSection list in HandbookSections.ProcessLists(capi, collectible)
    )
      HandbookSectionsRender.Join(capi, list, openDetailPageFor, page);
    HandbookSectionsRender.Add(
      capi,
      HandbookSections.For(capi, collectible),
      openDetailPageFor,
      page
    );
    if (page.Count > __result.Length)
      __result = [.. page];
  }

  internal static string PageCode(ICoreClientAPI capi, ItemStack stack) =>
    HandbookPages.PageCode(capi, stack);
}
#endif
