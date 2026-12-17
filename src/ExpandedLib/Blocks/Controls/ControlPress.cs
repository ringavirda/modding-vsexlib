using System.ComponentModel;
using System.Runtime.CompilerServices;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>Makes one press of the use button work a control once. While the button is down the game starts the
/// interaction again every 0.25 s once a step declines; a press spent by <see cref="Take"/> answers its steps
/// true until it ends, so no second start comes.</summary>
/// <remarks><see cref="BlockStructureFiller"/>, <see cref="BlockFilledMegastructure"/> and
/// <see cref="BlockNetworkNode"/> hold and end the press. A principal of another base, or one that answers its own
/// cell's step, stop or cancel without the base, asks <see cref="Holds"/> and calls <see cref="End"/> itself.
/// The press is kept per player entity, so the client's and the server's are apart.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ControlPress {
  private sealed class Press(BlockPos principal, int slot) {
    public readonly BlockPos Principal = principal;
    public readonly int Slot = slot;
    public BlockPos Cell = principal;
  }

  private static readonly ConditionalWeakTable<EntityPlayer, Press> Presses =
    new();

  /// <summary>Spends the player's press on the principal: it goes on, with no further effect, until the button is
  /// let go, the aim leaves the principal's cells or another hotbar slot is picked.</summary>
  /// <remarks>Called from the click's start on both sides, the client included when only the server acts. Replaces
  /// an earlier press of the player. Does nothing for a player without an entity.</remarks>
  /// <param name="player">The clicking player.</param>
  /// <param name="principal">The principal's position, not the footprint cell clicked.</param>
  public static void Take(IPlayer player, BlockPos principal) {
    if (player.Entity is not { } entity)
      return;
    Presses.Remove(entity);
    Presses.Add(entity, new Press(principal.Copy(), SlotOf(player)));
  }

  /// <summary>Whether the player's press is spent on the principal and still goes on. Ends a press whose hotbar
  /// slot is no longer the active one; what the slot holds is not read.</summary>
  /// <param name="player">The holding player.</param>
  /// <param name="principal">The principal's position.</param>
  /// <returns>True when a step of the hold is to answer true and do nothing.</returns>
  public static bool Holds(IPlayer player, BlockPos principal) {
    if (Of(player) is not { } press || !press.Principal.Equals(principal))
      return false;
    if (press.Slot == SlotOf(player))
      return true;
    End(player);
    return false;
  }

  /// <summary>Ends the player's press; the next start works the control again. Does nothing when there is
  /// none.</summary>
  /// <param name="player">The player who let go.</param>
  public static void End(IPlayer player) {
    if (player.Entity is { } entity)
      Presses.Remove(entity);
  }

  /// <summary>Names the footprint cell the press began on, which the server tells a crossing from a leaving
  /// by.</summary>
  internal static void Begun(IPlayer player, BlockPos cell) {
    if (Of(player) is { } press)
      press.Cell = cell.Copy();
  }

  /// <summary>Refuses the game's cancel of a spent press whose aim only crossed into another cell of the same
  /// principal; any other cancel ends the press.</summary>
  /// <remarks>On the client sets <c>Controls.HandUsingBlockSel</c> to a copy of the aim. The client then sends the
  /// new cell when it crossed and the old one when it left, which the server reads.</remarks>
  /// <param name="cell">The cell the cancel names.</param>
  /// <returns>True when the hold goes on.</returns>
  internal static bool Relatch(
    IWorldAccessor world,
    IPlayer player,
    BlockPos principal,
    BlockPos cell,
    EnumItemUseCancelReason reason
  ) {
    if (
      reason == EnumItemUseCancelReason.MovedAway
      && Holds(player, principal)
      && Of(player) is { } press
    ) {
      if (world.Side == EnumAppSide.Server) {
        if (!press.Cell.Equals(cell)) {
          press.Cell = cell.Copy();
          return true;
        }
      } else if (
          player.CurrentBlockSelection is { Position: { } aimed } aim
          && ControlHit.OnStructure(world, principal, aimed)
        ) {
        player.Entity.Controls.HandUsingBlockSel = aim.Clone();
        return true;
      }
    }
    End(player);
    return false;
  }

  private static Press? Of(IPlayer player) =>
    player.Entity is { } entity && Presses.TryGetValue(entity, out Press? press)
      ? press
      : null;

  private static int SlotOf(IPlayer player) =>
    player.InventoryManager?.ActiveHotbarSlotNumber ?? 0;
}
