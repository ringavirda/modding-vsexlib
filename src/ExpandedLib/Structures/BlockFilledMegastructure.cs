using System.Collections.Generic;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Registries;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
#if GAME_GE_1_22
using Vintagestory.GameContent;
#endif

namespace ExpandedLib.Structures;

/// <summary>
/// Shared base for a mega-block that occupies one grid cell but renders across a multi-cell footprint
/// reserved with invisible <see cref="BlockStructureFiller"/> cells.
/// </summary>
[BlockRegister("ExFilledMegastructure", PrefixModId = false)]
public class BlockFilledMegastructure
  : Block,
#if GAME_GE_1_22
    ICustomSelectionBoxRender,
#endif
    IFillerHost,
    IMegablockFootprint {
  /// <summary>The block's <c>fillerOffsets</c> attribute, or null if none.</summary>
  public virtual JsonObject? FillerOffsets => Attributes?["fillerOffsets"];

  /// <summary>Rotation applied to the north-orientation footprint offsets to reach the placed orientation.</summary>
  public virtual int StructureAngle =>
    ExOrientation.AngleFromSide(Variant?["side"] ?? Variant?["orientation"]);

  public override void OnLoaded(ICoreAPI api) {
    base.OnLoaded(api);
    JsonMultiblockLayout.Resolve(this, api.Logger);
    if (api is ICoreClientAPI capi)
      CollectibleBehaviorMegablockPreview.Attach(this, capi);
  }

  public override Cuboidf[] GetCollisionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) =>
    ControlBoxes.Collision(this, blockAccessor, pos)
    ?? base.GetCollisionBoxes(blockAccessor, pos);

  public override Cuboidf[] GetParticleCollisionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) =>
    ControlBoxes.ParticleCollision(this, blockAccessor, pos)
    ?? base.GetParticleCollisionBoxes(blockAccessor, pos);

#if GAME_GE_1_22
  public override Cuboidf[] GetSelectionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) =>
    ControlBoxes.Selection(this, blockAccessor, pos)
    ?? base.GetSelectionBoxes(blockAccessor, pos);
#endif

#if GAME_GE_1_22
  /// <summary>Answers <see cref="ICustomSelectionBoxRender"/> only when the block has a <c>controls</c>
  /// table, so a block without one is outlined as vanilla outlines it. Available on 1.22 only.</summary>
  public override T GetInterface<T>(IWorldAccessor world, BlockPos pos) =>
    typeof(T) == typeof(ICustomSelectionBoxRender)
    && BlockControls.Of(this).Count == 0
      ? null!
      : base.GetInterface<T>(world, pos);

  /// <summary>Outlines the hit control whole through <see cref="ControlOutline"/>.</summary>
  public void RenderSelectionBoxes(
    BlockSelection blockSel,
    RenderBoxDelegate renderBoxHandler
  ) => ControlOutline.Render(this, api, blockSel, renderBoxHandler);
#endif

  #region Press

  /// <summary>Holds a press spent through <see cref="ControlPress"/>; any other step is the behaviours'.</summary>
  public override bool OnBlockInteractStep(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel
  ) =>
    ControlPress.Holds(byPlayer, blockSel.Position)
    || base.OnBlockInteractStep(secondsUsed, world, byPlayer, blockSel);

  /// <summary>Ends the player's press, then runs the behaviours' stop.</summary>
  public override void OnBlockInteractStop(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel
  ) {
    ControlPress.End(byPlayer);
    base.OnBlockInteractStop(secondsUsed, world, byPlayer, blockSel);
  }

  /// <summary>Refuses (false) the cancel of a spent press whose aim moved to another of this block's cells; any
  /// other cancel ends the press and is the behaviours'.</summary>
  public override bool OnBlockInteractCancel(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    EnumItemUseCancelReason cancelReason
  ) =>
    !ControlPress.Relatch(
      world,
      byPlayer,
      blockSel.Position,
      blockSel.Position,
      cancelReason
    )
    && base.OnBlockInteractCancel(
      secondsUsed,
      world,
      byPlayer,
      blockSel,
      cancelReason
    );

  #endregion

  /// <summary>The variant a placement of this block by <paramref name="byPlayer"/> puts down. The preview reads
  /// the footprint from it, so a block whose <c>TryPlaceBlock</c> turns itself overrides this and places what
  /// it returns.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="byPlayer">The player placing.</param>
  /// <param name="blockSel">The placement selection: already offset across the face when the aimed block is
  /// not replaceable, with <c>DidOffset</c> set as vanilla sets it.</param>
  /// <returns>The block the default turns to: the variant the player's look picks when the block declares
  /// <c>ExOrientable</c> in player mode, else this block. Null when that variant is missing.</returns>
  public virtual Block? PlacedBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel
  ) =>
    GetBehavior<BlockBehaviorExOrientable>() is { IsNetworkOriented: false } o
      ? o.OrientedBlock(world, byPlayer, blockSel)
      : this;

  /// <summary>How many cells above the placing cell the principal of this block stands; see
  /// <see cref="IMegablockFootprint.PlacingLift"/>.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="placing">The placing cell, already offset across the aimed face.</param>
  /// <returns>0 by default.</returns>
  public virtual int PlacingLift(IWorldAccessor world, BlockPos placing) => 0;

  /// <summary>Whether the held block's placement preview draws the block <see cref="PlacedBlock"/> returns,
  /// as it will stand, translucent at the placing cell, instead of tinting the footprint; red when a footprint
  /// cell refuses it. Each face of a footprint cell that opens a connector out of the footprint once placed, a
  /// network connector of the block, a filler port, a hosted network membership or a hosted mechanical-power
  /// behaviour, gets a ring at that cell: green where the cell across joins it, amber where it does not. True by
  /// default; a block
  /// overrides it to false only to tint its footprint instead.</summary>
  public virtual bool PreviewsPlacedShape => true;

  /// <summary>Whether the click of this block held on <paramref name="selection"/> acts on the aimed block
  /// instead of placing, so the preview shows nothing there. False by default.</summary>
  /// <param name="world">The world the aim is in; read only.</param>
  /// <param name="player">The player aiming.</param>
  /// <param name="selection">The block looked at.</param>
  /// <returns>True when the block's own interaction claims the aim.</returns>
  public virtual bool ClaimsAim(
    IWorldAccessor world,
    IPlayer player,
    BlockSelection selection
  ) => false;

  /// <summary>The block's world footprint cells for a principal at <paramref name="pos"/>.</summary>
  protected List<FillerCell> FootprintCells(BlockPos pos) =>
    StructureFillers.FootprintCells((IFillerHost)this, pos, StructureAngle);

  /// <summary>The footprint cells a principal at <paramref name="pos"/> takes in
  /// <paramref name="world"/>: the whole footprint unless overridden. <see cref="HasRoom"/> checks
  /// them, <see cref="OnBlockPlaced"/> fills them, and <see cref="OnBlockRemoved"/> clears those of them
  /// still linked to this principal.</summary>
  protected virtual List<FillerCell> ReservedCells(
    IWorldAccessor world,
    BlockPos pos
  ) => FootprintCells(pos);

  /// <summary><see cref="ReservedCells"/> for the aiming preview and the harness that places this block by the
  /// world.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="pos">The principal cell, in world coordinates.</param>
  /// <returns>The cells <see cref="ReservedCells"/> gives.</returns>
  public List<FillerCell> ReservedCellsAt(IWorldAccessor world, BlockPos pos) =>
    ReservedCells(world, pos);

  /// <summary>Whether a principal at <paramref name="pos"/> finds room for its fillers: by default,
  /// every <see cref="ReservedCells"/> cell is air or replaceable by the filler.</summary>
  /// <returns>False makes <see cref="CanPlaceBlock"/> refuse with <c>notenoughspace</c>.</returns>
  protected virtual bool HasRoom(IWorldAccessor world, BlockPos pos) =>
    StructureFillers.CanPlace(world, ReservedCells(world, pos));

  /// <summary><see cref="HasRoom"/> for the aiming preview.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="pos">The principal cell, in world coordinates.</param>
  /// <returns>What <see cref="HasRoom"/> returns.</returns>
  public bool HasRoomAt(IWorldAccessor world, BlockPos pos) =>
    HasRoom(world, pos);

  /// <summary>Places the block with its principal <see cref="PlacingLift"/> cells above the placing cell, the
  /// cell the preview shows.</summary>
  public override bool TryPlaceBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    ItemStack itemstack,
    BlockSelection blockSel,
    ref string failureCode
  ) =>
    base.TryPlaceBlock(
      world,
      byPlayer,
      itemstack,
      CollectibleBehaviorMegablockPreview.Lifted(world, this, blockSel),
      ref failureCode
    );

  public override bool CanPlaceBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ref string failureCode
  ) {
    if (!base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode))
      return false;

    // The whole footprint must be clear for the fillers to spawn.
    if (!HasRoom(world, blockSel.Position)) {
      failureCode = "notenoughspace";
      return false;
    }
    if (
      StructureFillers.EntityInTheWay(
        world,
        this,
        blockSel.Position,
        ReservedCells(world, blockSel.Position)
      ) != null
    ) {
      failureCode = "entityintersecting";
      return false;
    }
    return true;
  }

  public override bool DoPlaceBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ItemStack byItemStack
  ) {
    bool placed = base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack);
    if (placed && HandAssemblySpec.Of(this) == null)
      HandAssemblyMachineKeys.KeyAgainst(world, byPlayer, blockSel.Position);
    return placed;
  }

  public override void OnBlockPlaced(
    IWorldAccessor world,
    BlockPos blockPos,
    ItemStack? byItemStack = null
  ) {
    base.OnBlockPlaced(world, blockPos, byItemStack);
    StructureFillers.PlaceFillers(
      world,
      blockPos,
      ReservedCells(world, blockPos)
    );
    CellSplitBlocks.Restand(world.BlockAccessor, blockPos);
    OnFootprintPlaced(world, blockPos);
  }

  /// <summary>Hook run right after the footprint fillers are placed. Default: nothing.</summary>
  protected virtual void OnFootprintPlaced(
    IWorldAccessor world,
    BlockPos blockPos
  ) { }

  public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) {
    // Called on every removal path, unlike OnBlockBroken, which only a player break triggers.
    StructureFillers.RemoveFillers(world, pos, ReservedCells(world, pos));
    FreeCellReach.Forget(pos);
    base.OnBlockRemoved(world, pos);
  }
}
