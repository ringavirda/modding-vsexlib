using System.ComponentModel;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>Keeps a held click on a tracked control on that control while its box moves. Before 1.22, where
/// boxes carry no id, <c>Keeps</c> is true and <c>Relatch</c> false.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ControlHold {
  /// <summary>How far, in voxels (1/16 block) on each face, a click may lie outside a tracked control's box
  /// at the server's pose and still count. Covers the frames the box moves between the client's last sync and
  /// the click's arrival.</summary>
  public const float ClickToleranceVoxels = 1.5f;

  /// <summary>How far, in voxels (1/16 block) on each face, the client's pick ray may miss a latched
  /// control's boxes and still keep the hold. Covers the box's lead over the drawing and the hand's
  /// drift.</summary>
  public const float AimGraceVoxels = 1f;

  /// <summary>The control a player's hold is latched on.</summary>
  /// <param name="world">The world of the hold.</param>
  /// <param name="player">The holding player.</param>
  /// <param name="sel">The selection of the call being answered, its box id the answer when no latch is
  /// stored.</param>
  /// <returns>While the player's <c>Controls.HandUse</c> is a block interaction, the box id stored in
  /// <c>Controls.HandUsingBlockSel</c>; else <paramref name="sel"/>'s box id, which a held-item use reads as
  /// the live aim because the game never clears the stored selection. Null when neither carries one, and
  /// always null before 1.22.</returns>
  public static string? Latched(
    IWorldAccessor world,
    IPlayer player,
    BlockSelection sel
  ) {
#if GAME_GE_1_22
    EntityControls? controls = player.Entity?.Controls;
    string? stored =
      controls?.HandUse == EnumHandInteract.BlockInteract
        ? controls.HandUsingBlockSel?.SelectionBoxId
        : null;
    return stored ?? sel.SelectionBoxId;
#else
    return null;
#endif
  }

  /// <summary>Whether a step of the hold stays on its control.</summary>
  /// <remarks>Client: the aim's box id is the latch, or the player's pick ray passes any box of the latched
  /// control, in any cell, grown by <see cref="AimGraceVoxels"/>; no aim is false. Server: the step's box id
  /// is the latch; the hit point is not tested. False on either side when the latched control is
  /// <see cref="ControlState.Hidden"/> or unknown, or there is no latch.</remarks>
  /// <param name="principal">The principal's block.</param>
  /// <param name="world">The world of the hold; its <c>Side</c> picks the rule.</param>
  /// <param name="principalPos">The principal's position.</param>
  /// <param name="player">The holding player.</param>
  /// <param name="sel">The step's selection: on the client the current aim, on the server the packet's.</param>
  /// <returns>True when the hold goes on.</returns>
  public static bool Keeps(
    Block principal,
    IWorldAccessor world,
    BlockPos principalPos,
    IPlayer player,
    BlockSelection sel
  ) {
#if GAME_GE_1_22
    string? latch = Latched(world, player, sel);
    BlockEntity? entity = world.BlockAccessor.GetBlockEntity(principalPos);
    if (
      latch == null
      || BlockControls.Find(principal, latch) == null
      || ControlBoxes.StateOf(entity, latch) == ControlState.Hidden
    )
      return false;
    if (world.Side == EnumAppSide.Server)
      return sel.SelectionBoxId == latch;
    BlockSelection? aim = player.CurrentBlockSelection;
    if (aim == null)
      return false;
    if (aim.SelectionBoxId == latch)
      return true;
    return RayPasses(principal, entity, principalPos, player, latch);
#else
    return true;
#endif
  }

  /// <summary>Refuses the game's cancel of a hold whose aim only crossed into another cell of the same
  /// control, and keeps the hold's latch moving with it.</summary>
  /// <remarks>
  /// Acts on <see cref="EnumItemUseCancelReason.MovedAway"/> and on a tracked latched control only. Mutates
  /// <c>player.Entity.Controls.HandUsingBlockSel</c>: on the client it is set to a copy of the aim carrying
  /// the latched id; on the server it is set to <paramref name="cellSel"/> carrying the latched id when the
  /// packet's cell differs from the stored one, and cleared when it equals it. A cleared store answers false
  /// to a second call, so the filler and the principal may both call it.
  /// </remarks>
  /// <param name="principal">The principal's block.</param>
  /// <param name="world">The world of the hold; its <c>Side</c> picks the rule.</param>
  /// <param name="player">The holding player.</param>
  /// <param name="principalPos">The principal's position.</param>
  /// <param name="cellSel">The cancel's selection, at the cell the hold was begun or last relatched on.</param>
  /// <param name="reason">Why the game cancels.</param>
  /// <returns>True when the cancel is refused and the hold goes on; false when it stands.</returns>
  public static bool Relatch(
    Block principal,
    IWorldAccessor world,
    IPlayer player,
    BlockPos principalPos,
    BlockSelection cellSel,
    EnumItemUseCancelReason reason
  ) {
#if GAME_GE_1_22
    if (
      reason != EnumItemUseCancelReason.MovedAway
      || player.Entity?.Controls is not { } controls
      || controls.HandUsingBlockSel?.SelectionBoxId is not { } latch
      || BlockControls.Find(principal, latch)?.Track == null
    )
      return false;
    if (world.Side == EnumAppSide.Server)
    {
      BlockSelection? stored = controls.HandUsingBlockSel;
      if (stored.Position.Equals(cellSel.Position))
      {
        controls.HandUsingBlockSel = null!;
        return false;
      }
      controls.HandUsingBlockSel = WithId(cellSel, latch);
      return true;
    }
    BlockSelection? aim = player.CurrentBlockSelection;
    if (
      aim?.Position == null
      || !ControlHit.OnStructure(world, principalPos, aim.Position)
      || !Keeps(principal, world, principalPos, player, aim)
    )
      return false;
    controls.HandUsingBlockSel = WithId(aim, latch);
    return true;
#else
    return false;
#endif
  }

  /// <summary>Whether a click is on the control it names: untracked ids always, a tracked one when the hit
  /// lies in the box swept from the entity's previous pose to its pose, grown by
  /// <see cref="ClickToleranceVoxels"/>.</summary>
  /// <param name="clickedCell">The cell the click landed on, in whose coordinates the selection's
  /// <c>HitPosition</c> is given.</param>
  internal static bool Admits(
    Block principal,
    BlockEntity? entity,
    BlockSelection sel,
    BlockPos clickedCell
  ) {
#if GAME_GE_1_22
    if (
      sel.SelectionBoxId is not { } id
      || BlockControls.Find(principal, id)?.Track == null
    )
      return true;
    double x = clickedCell.X - sel.Position.X + sel.HitPosition.X;
    double y = clickedCell.Y - sel.Position.Y + sel.HitPosition.Y;
    double z = clickedCell.Z - sel.Position.Z + sel.HitPosition.Z;
    float grow = ClickToleranceVoxels / 16f;
    foreach (Cuboidf box in ControlBoxes.SweptBoxesOf(principal, entity, id))
      if (
        x >= box.X1 - grow
        && x <= box.X2 + grow
        && y >= box.Y1 - grow
        && y <= box.Y2 + grow
        && z >= box.Z1 - grow
        && z <= box.Z2 + grow
      )
        return true;
    return false;
#else
    return true;
#endif
  }

  internal static void Latch(
    IWorldAccessor world,
    IPlayer player,
    BlockSelection principalSel,
    BlockPos cell,
    string id
  ) {
#if GAME_GE_1_22
    if (world.Side != EnumAppSide.Server || player.Entity?.Controls == null)
      return;
    BlockSelection stored = principalSel.Clone();
    stored.Position = cell.Copy();
    stored.SelectionBoxId = id;
    player.Entity.Controls.HandUsingBlockSel = stored;
#endif
  }

#if GAME_GE_1_22
  private static BlockSelection WithId(BlockSelection sel, string id)
  {
    BlockSelection copy = sel.Clone();
    copy.SelectionBoxId = id;
    return copy;
  }

  private static bool RayPasses(
    Block principal,
    BlockEntity? entity,
    BlockPos principalPos,
    IPlayer player,
    string latch
  )
  {
    if (player.Entity is not { } body)
      return false;
    Vec3d origin = body.Pos.XYZ.Add(body.LocalEyePos);
    Vec3d dir = origin
      .AheadCopy(1, body.Pos.Pitch, body.Pos.Yaw)
      .SubCopy(origin.X, origin.Y, origin.Z);
    float grow = AimGraceVoxels / 16f;
    foreach (Cuboidf box in ControlBoxes.BoxesOf(principal, entity, latch))
      if (
        RayHits(
          origin,
          dir,
          box.X1 + principalPos.X - grow,
          box.Y1 + principalPos.Y - grow,
          box.Z1 + principalPos.Z - grow,
          box.X2 + principalPos.X + grow,
          box.Y2 + principalPos.Y + grow,
          box.Z2 + principalPos.Z + grow
        )
      )
        return true;
    return false;
  }

  private static bool RayHits(
    Vec3d origin,
    Vec3d dir,
    double x1,
    double y1,
    double z1,
    double x2,
    double y2,
    double z2
  )
  {
    double near = 0;
    double far = double.PositiveInfinity;
    return Slab(origin.X, dir.X, x1, x2, ref near, ref far)
      && Slab(origin.Y, dir.Y, y1, y2, ref near, ref far)
      && Slab(origin.Z, dir.Z, z1, z2, ref near, ref far);
  }

  private static bool Slab(
    double o,
    double d,
    double lo,
    double hi,
    ref double near,
    ref double far
  )
  {
    if (System.Math.Abs(d) < 1e-12)
      return o >= lo && o <= hi;
    double a = (lo - o) / d;
    double b = (hi - o) / d;
    near = System.Math.Max(near, System.Math.Min(a, b));
    far = System.Math.Min(far, System.Math.Max(a, b));
    return near <= far;
  }
#endif
}
