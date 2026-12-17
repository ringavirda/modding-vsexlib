using System;
using Vintagestory.API.Common;

namespace ExpandedLib.Blocks;

/// <summary>Whether a block entity's cell still holds a block, for the client-side registrations that a
/// ghost entity must not make.</summary>
public static class BlockEntityCell {
  /// <summary>Whether <paramref name="entity"/> is a client-side entity standing in a cell that holds air: the
  /// client broke the block before a late entity update from the server made the entity again, and nothing will
  /// remove it. Such an entity registers no renderer, animator, sound or tick listener and draws nothing.</summary>
  /// <param name="entity">The block entity, initialised or not; its position is read.</param>
  /// <returns>False on the server, and for an entity with no <see cref="BlockEntity.Api"/> yet.</returns>
  public static bool IsOverAir(this BlockEntity entity) {
    ArgumentNullException.ThrowIfNull(entity);
    return entity.Api is { Side: EnumAppSide.Client } api
      && api.World.BlockAccessor.GetBlock(entity.Pos).Id == 0;
  }
}
