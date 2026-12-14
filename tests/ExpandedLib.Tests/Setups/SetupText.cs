#if GAME_GE_1_22
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace ExpandedLib.Tests.Setups;

internal sealed class SetupTextBlock : Block
{
  public override bool OnBlockInteractStart(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel
  )
  {
    if (byPlayer.InventoryManager.ActiveHotbarSlot.Empty)
      (byPlayer as IServerPlayer)?.SendIngameError("setuptext-emptyhand");
    return true;
  }

  public override WorldInteraction[] GetPlacedBlockInteractionHelp(
    IWorldAccessor world,
    BlockSelection selection,
    IPlayer forPlayer
  ) =>
    [
      new WorldInteraction { ActionLangCode = "setuptext:help-first" },
      new WorldInteraction { ActionLangCode = "setuptext:help-second" },
      new WorldInteraction
      {
        ActionLangCode = "setuptext:help-hidden",
        ShouldApply = (_, _, _) => false,
      },
    ];
}

internal sealed class SetupTextItem : Item
{
  public override void GetHeldItemInfo(
    ItemSlot inSlot,
    StringBuilder dsc,
    IWorldAccessor world,
    bool withDebugInfo
  )
  {
    dsc.AppendLine(Lang.Get("setuptext:note-first"));
    dsc.AppendLine(Lang.Get("setuptext:note-second"));
  }
}
#endif
