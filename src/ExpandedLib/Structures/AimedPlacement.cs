using System.ComponentModel;
using ExpandedLib.Assembling;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
#if GAME_GE_1_22
using ExpandedLib.Recording;
#endif

namespace ExpandedLib.Structures;

/// <summary>The single block a click with a held item or block would add, and where: what its placement ghost
/// draws.</summary>
/// <param name="placed">The variant drawn, in its own turn.</param>
/// <param name="cell">The cell it is drawn in, in world coordinates.</param>
/// <param name="refusal">The failure code the click would be refused with; null when it would be taken.</param>
/// <param name="mesh">What the ghost draws in place of <paramref name="placed"/>'s own mesh; null draws that.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class AimedPlacement(
  Block placed,
  BlockPos cell,
  string? refusal,
  MeshData? mesh = null
) {
  /// <summary>The variant drawn, in its own turn.</summary>
  public Block Placed { get; } = placed;

  /// <summary>The cell it is drawn in, in world coordinates.</summary>
  public BlockPos Cell { get; } = cell;

  /// <summary>The failure code the click would be refused with; null when it would be taken. A refused ghost is
  /// drawn in the refusing colour.</summary>
  public string? Refusal { get; } = refusal;

  /// <summary>What the ghost draws in place of <see cref="Placed"/>'s own mesh, in block units from the corner of
  /// <see cref="Cell"/>, tinted by <see cref="Placed"/>'s colour; null draws that mesh. The ghost uploads each
  /// instance once, so an answer that does not change returns the same instance.</summary>
  public MeshData? Mesh { get; } = mesh;

  /// <summary>Draws the ghost of what <paramref name="aims"/> answers while the player holds
  /// <paramref name="held"/>, in the look of the hand assembly ghost. Client side only; run it once per
  /// collectible from its <c>OnLoaded</c>.</summary>
  /// <param name="held">The item or block that shows the ghost while it is in the main hand.</param>
  /// <param name="capi">The client API the tick and the renderer register on; the client disposes the renderer
  /// with the world.</param>
  /// <param name="aims">What a click at the selection would add; null draws nothing. It is asked every 50 ms
  /// while <paramref name="held"/> is held and a block is aimed at, so it must change nothing and send no
  /// message. For a block the selection is the one its <c>TryPlaceBlock</c> is given: the aimed cell when that
  /// is replaceable, else the cell across the face with <c>DidOffset</c> set. For an item it is the aim itself.</param>
  public static void Preview(
    CollectibleObject held,
    ICoreClientAPI capi,
    System.Func<IPlayer, BlockSelection, AimedPlacement?> aims
  ) {
    var ghost = new MegablockShapePreview(
      capi,
      held,
      player => Aim(capi.World, held, player, aims),
      "placement"
    );
#if GAME_GE_1_22
    PlacingProjections.Register(capi, ghost);
#endif
    capi.Event.RegisterRenderer(
      ghost,
      HandAssemblyClient.Stage,
      "exlib:placement-ghost"
    );
    capi.Event.RegisterGameTickListener(_ => ghost.Tick(), 50);
  }

  private static ShapeAim? Aim(
    IWorldAccessor world,
    CollectibleObject held,
    IPlayer player,
    System.Func<IPlayer, BlockSelection, AimedPlacement?> aims
  ) {
    if (player.CurrentBlockSelection is not { } selection)
      return null;
    BlockSelection at = held is Block block
      ? CollectibleBehaviorMegablockPreview.PlacingSelection(
        world,
        block,
        selection
      )
      : selection;
    return aims(player, at) is { } aim
      ? new ShapeAim(
        aim.Placed,
        aim.Cell,
        aim.Refusal != null,
        null,
        [],
        aim.Mesh
      )
      : null;
  }
}
