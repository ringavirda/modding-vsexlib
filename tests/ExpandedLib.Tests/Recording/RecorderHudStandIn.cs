#if GAME_GE_1_22
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Tests;

/// <summary>Holds what the client's block info HUD holds, under its name: the recorder finds the HUD by type
/// name and reads its private <c>title</c>, <c>detail</c> and <c>currentPos</c>.</summary>
internal sealed class HudElementBlockAndEntityInfo(ICoreClientAPI capi)
  : GuiDialog(capi)
{
#pragma warning disable CS0414
  private string title = "Vice Bench";
  private string detail = "from the hud";
  private BlockPos currentPos = new(0, 0, 0);
#pragma warning restore CS0414

  /// <summary>Whether the HUD is open.</summary>
  public bool Shown { get; set; } = true;

  public override string ToggleKeyCombinationCode => "blockinfohud";

  /// <summary>Makes the HUD show the block at <paramref name="pos"/>.</summary>
  public void Aim(BlockPos pos) => currentPos = pos.Copy();

  public override bool IsOpened() => Shown;
}
#endif
