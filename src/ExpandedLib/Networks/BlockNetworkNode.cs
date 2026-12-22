using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ExpandedLib.Networks;

/// <summary>
/// Base class for <c>Block</c> types that auto-orient from the surrounding blocks of the same network
/// to form a connected run; the block itself is the graph node on its <see cref="NetworkType"/>.
/// </summary>
public abstract class BlockNetworkNode
  : Block,
    IWrenchOrientable,
#if GAME_GE_1_22
    ICustomSelectionBoxRender,
#endif
    INetworkConnector {
  /// <summary>Populated from the block's variant map; specifies the shape family (e.g. "straight", "bend").</summary>
  public string? Type { get; protected set; }

  /// <summary>Populated from the block's variant map; single-character codes name which faces have connectors (e.g. "ns" = north + south).</summary>
  public string? Orientation { get; protected set; }

  /// <summary>The mod system that governs all block networks and nodes. Server side only.</summary>
  public BlockNetworkModSystem? NetworkSystem { get; protected set; }

  /// <summary>Test seam: sets <see cref="Type"/> directly, the shape-family answer normally read off
  /// the block's variant map during load.</summary>
  internal void SetNetworkTypeForTest(string type) => Type = type;

  /// <summary>Test seam: sets <see cref="Orientation"/> directly, the connector-face code normally
  /// resolved from the surrounding network during placement.</summary>
  internal void ApplyOrientationForTest(string token) => Orientation = token;

  public override void OnLoaded(ICoreAPI api) {
    base.OnLoaded(api);

    Type = Variant["type"] != null ? string.Intern(Variant["type"]) : null;
    Orientation =
      Variant["orientation"] != null
        ? string.Intern(Variant["orientation"])
        : null;
    AdoptLoadedOrientations(api);
    PrecomputeRotatedBoxes();

    if (api.Side == EnumAppSide.Server)
      NetworkSystem = api.ModLoader.GetModSystem<BlockNetworkModSystem>();

    if (api is ICoreClientAPI capi && this is IMegablockFootprint)
      CollectibleBehaviorMegablockPreview.Attach(this, capi);
  }

  /// <summary>Adds this block's <see cref="Type"/> to <see cref="AllowedOrientations"/> when this
  /// class's own definitions leave it out, as for a type another provider defines: its states are
  /// those of the loaded blocks of this class and domain that differ from this one only in
  /// <c>orientation</c>, in load order.</summary>
  private void AdoptLoadedOrientations(ICoreAPI api) {
    if (
      Type == null
      || Orientation == null
      || AllowedOrientations.ContainsKey(Type)
    )
      return;
    string[] states =
    [
      .. api
        .World.Blocks.Where(b =>
          b?.Code?.Domain == Code.Domain
          && b.GetType() == GetType()
          && b.Variant.Count == Variant.Count
          && Variant.All(v =>
            v.Key == "orientation"
              ? b.Variant[v.Key] != null
              : b.Variant[v.Key] == v.Value
          )
        )
        .Select(b => b.Variant["orientation"]),
    ];
    if (states.Length > 0)
      AllowedOrientations[Type] = states;
  }

  #region Placement and orientation
  /// <summary>Passes the computed orientation choices from <see cref="TryPlaceBlock"/> to <see cref="OnBlockPlaced"/> within the same placement call, keyed by world and position.</summary>
  private static readonly ConcurrentDictionary<
    (IWorldAccessor World, BlockPos Pos),
    string[]
  > _tempOrientationsStore = new();

  /// <summary>Drops every pending placement choice; run when a world starts loading.</summary>
  internal static void ResetForWorld() => _tempOrientationsStore.Clear();

  /// <summary>Sets the orientation choices the next placement at <paramref name="pos"/> stores on its block entity, as <see cref="TryPlaceBlock"/> does before it places.</summary>
  internal static void StoreChoices(
    IWorldAccessor world,
    BlockPos pos,
    string[] choices
  ) => _tempOrientationsStore[(world, pos.Copy())] = choices;

  /// <summary>As <see cref="Block.CanPlaceBlock"/>, and a filler cell whose principal takes this block through <see cref="IFillerReplaceTarget"/> counts as replaceable.</summary>
  public override bool CanPlaceBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ref string failureCode
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    if (
      accessor.GetBlock(blockSel.Position).IsReplacableBy(this)
      || !BlockStructureFiller.ReplaceableBy(accessor, blockSel.Position, this)
    )
      return base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode);

    if (
      CollisionBoxes is { Length: > 0 }
      && world.GetIntersectingEntities(
        blockSel.Position,
        GetCollisionBoxes(accessor, blockSel.Position),
        e => e.IsInteractable
      )
        is { Length: > 0 }
    ) {
      failureCode = "entityintersecting";
      return false;
    }
    if (
      byPlayer != null
      && !world.Claims.TryAccess(
        byPlayer,
        blockSel.Position,
        EnumBlockAccessFlags.BuildOrBreak
      )
    ) {
      failureCode = "claimed";
      return false;
    }
    bool result = true;
    foreach (BlockBehavior behavior in BlockBehaviors) {
      EnumHandling handled = EnumHandling.PassThrough;
      bool allowed = behavior.CanPlaceBlock(
        world,
        byPlayer,
        blockSel,
        ref handled,
        ref failureCode
      );
      if (handled == EnumHandling.PassThrough)
        continue;
      result &= allowed;
      if (handled == EnumHandling.PreventSubsequent)
        break;
    }
    return result;
  }

  /// <summary>
  /// Determines the best orientation for this block at the target position by
  /// examining neighbouring network blocks, then delegates to <c>DoPlaceBlock</c>.
  /// </summary>
  public override bool TryPlaceBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    ItemStack itemstack,
    BlockSelection blockSel,
    ref string failureCode
  ) {
    if (HandAssemblyGate.Refuses(world, byPlayer, itemstack, ref failureCode))
      return false;
    if (
      HandAssemblyGate.PlacesFirst(
        world,
        byPlayer,
        itemstack,
        blockSel,
        ref failureCode,
        out bool placedFirst
      )
    )
      return placedFirst;
    if (
      !BlockStructureFiller.ReplaceableBy(
        world.BlockAccessor,
        blockSel.Position,
        this
      )
    ) {
      failureCode = "notreplaceable";
      return false;
    }
    if (Type == null)
      return false;

    string[] safeChoices = ComputeValidOrientations(
      world.BlockAccessor,
      blockSel.Position,
      Type,
      null
    );
    if (safeChoices.Length == 0) {
      // A plain code, shown via Lang.Get("placefailure-" + code); needs a matching lang entry.
      failureCode = "exlib-noorientation";
      return false;
    }

    // Prefer orientations that face the surface the player clicked.
    char targetFaceChar = blockSel.Face.Opposite.Code[0];
    string[] preferredChoices = safeChoices
      .Where(o => o.Contains(targetFaceChar))
      .ToArray();

    // A top/bottom click gives no horizontal hint; falls back to the player's look direction.
    if (preferredChoices.Length == 0) {
      char lookChar = SuggestedHVOrientation(byPlayer, blockSel)[
        0
      ].Opposite.Code[0];
      preferredChoices = safeChoices.Where(o => o.Contains(lookChar)).ToArray();
    }

    string[] finalChoices =
      preferredChoices.Length > 0 ? preferredChoices : safeChoices;

    _tempOrientationsStore[(world, blockSel.Position)] = finalChoices;

    AssetLocation newCode = this.WithVariant("orientation", finalChoices[0]);
    Block? block = world.GetBlock(newCode);

    if (
      block != null
      && !AcceptsPlacement(
        world,
        byPlayer,
        block,
        blockSel.Position,
        ref failureCode
      )
    ) {
      _tempOrientationsStore.TryRemove((world, blockSel.Position), out _);
      return false;
    }

    if (
      block != null
      && !block.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)
    ) {
      _tempOrientationsStore.TryRemove((world, blockSel.Position), out _);
      return false;
    }

    if (block != null) {
      bool placedVariant = block.DoPlaceBlock(
        world,
        byPlayer,
        blockSel,
        itemstack
      );
      // A refused variant placement never reaches OnBlockPlaced; the store entry is dropped here.
      if (!placedVariant)
        _tempOrientationsStore.TryRemove((world, blockSel.Position), out _);
      return placedVariant;
    }

    bool placed = base.TryPlaceBlock(
      world,
      byPlayer,
      itemstack,
      blockSel,
      ref failureCode
    );
    // The base placement path also skips OnBlockPlaced.
    if (!placed)
      _tempOrientationsStore.TryRemove((world, blockSel.Position), out _);
    return placed;
  }

  /// <summary>Asks the live networks of this block's <see cref="NetworkType"/> bordering <paramref name="pos"/> whether they take <paramref name="variant"/> there, and sends the refusal to <paramref name="byPlayer"/>. Server side only; true on a client.</summary>
  private bool AcceptsPlacement(
    IWorldAccessor world,
    IPlayer? byPlayer,
    Block variant,
    BlockPos pos,
    ref string failureCode
  ) {
    if (world.Side != EnumAppSide.Server)
      return true;
    var system = world.Api?.ModLoader.GetModSystem<BlockNetworkModSystem>();
    if (
      system == null
      || system.CanPlaceMember(
        world.BlockAccessor,
        pos,
        variant,
        NetworkType,
        ref failureCode
      )
    )
      return true;
    BlockBehaviorExNetworkPlacement.SendRefusal(byPlayer, failureCode);
    return false;
  }

  public override bool DoPlaceBlock(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ItemStack byItemStack
  ) {
    bool placed = base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack);
    if (placed && this is IFillerHost && HandAssemblySpec.Of(this) == null)
      HandAssemblyMachineKeys.KeyAgainst(world, byPlayer, blockSel.Position);
    return placed;
  }

  /// <summary>Stores the computed orientation choices on the block entity for wrench cycling, or falls back to a full recalculation.</summary>
  public override void OnBlockPlaced(
    IWorldAccessor world,
    BlockPos blockPos,
    ItemStack? byItemStack = null
  ) {
    base.OnBlockPlaced(world, blockPos, byItemStack);

    if (
      _tempOrientationsStore.TryRemove(
        (world, blockPos),
        out string[]? finalChoices
      )
    ) {
      if (
        world.BlockAccessor.GetBlockEntity(blockPos)
        is BlockEntityNetworkNode beNet
      ) {
        beNet.Orientation = Orientation;
        beNet.PossibleOrientations = finalChoices;
        beNet.MarkDirty(true);
      }
    } else if (
        Orientation != null
        && HandAssemblySpec.Of(this) != null
        && BEBehaviorAssembled.At(world.BlockAccessor, blockPos) is { } record
        && world.BlockAccessor.GetBlockEntity(blockPos)
          is BlockEntityNetworkNode beSet
      ) {
      beSet.Orientation = Orientation;
      beSet.PossibleOrientations = [Orientation];
      record.Fixed = true;
      beSet.MarkDirty(true);
    } else {
      RecalculateAndSyncOrientations(world, blockPos);
    }

    // Node registration happens in DoPlaceBlock, when the block entity's network membership initialises:
    // not repeated here, to avoid a redundant O(N) BroadcastUpdate for large networks.
  }

  /// <summary>Computes the valid orientations for a block of <paramref name="type"/> at <paramref name="pos"/>, given compatible network neighbours (required) and non-network neighbours (forbidden).</summary>
  protected virtual string[] ComputeValidOrientations(
    IBlockAccessor blockAccessor,
    BlockPos pos,
    string type,
    string? currentOrientation
  ) {
    if (!AllowedOrientations.TryGetValue(type, out string[]? validOrientations))
      return [];

    var (requiredChars, forbiddenChars) = ScanNeighbours(
      blockAccessor,
      pos,
      currentOrientation
    );

    // A linear (single-axis) shape connects via any one required face; a bendable shape requires all of them.
    bool connectsAny = validOrientations.All(IsSingleAxisOrientation);

    bool Matches(string orient) =>
      !forbiddenChars.Any(c => orient.Contains(c))
      && (
        connectsAny
          ? requiredChars.Count == 0
            || requiredChars.Any(c => orient.Contains(c))
          : requiredChars.All(c => orient.Contains(c))
      );

    var choices = validOrientations.Where(Matches).ToArray();

    // Fallback: relax the requirement for non-network faces if no orientation matched.
    if (
      choices.Length == 0
      && requiredChars.Count > 0
      && currentOrientation != null
    ) {
      requiredChars.RemoveAll(c => {
        // Orientation tokens are single letters; BlockFacing.FromCode only recognizes full words.
        BlockFacing? facing = BlockNetworkModSystem.SideToFace(c.ToString());
        if (facing == null)
          return false;
        BlockPos nPos = pos.AddCopy(facing);
        return !BlockNetworkModSystem.IsCompatibleNetworkBlockAt(
          blockAccessor,
          nPos,
          blockAccessor.GetBlock(nPos),
          ((INetworkMember)this).NetworkTypeAt(blockAccessor, pos)
        );
      });

      choices = validOrientations.Where(Matches).ToArray();
    }

    return choices;
  }

  /// <summary>Sorts the six neighbours of <paramref name="pos"/> into the faces an orientation must carry (a compatible network neighbour with a connector back, an attachable neighbour of the current orientation) and the faces it must not (a compatible network neighbour with none).</summary>
  private (List<char> Required, List<char> Forbidden) ScanNeighbours(
    IBlockAccessor blockAccessor,
    BlockPos pos,
    string? currentOrientation
  ) {
    List<char> requiredChars = [];
    List<char> forbiddenChars = [];

    foreach (var face in BlockFacing.ALLFACES) {
      BlockPos neighborPos = pos.AddCopy(face);
      Block neighborBlock = blockAccessor.GetBlock(neighborPos);

      if (
        BlockNetworkModSystem.IsCompatibleNetworkBlockAt(
          blockAccessor,
          neighborPos,
          neighborBlock,
          ((INetworkMember)this).NetworkTypeAt(blockAccessor, pos)
        ) && neighborBlock is INetworkConnector neighborNet
      ) {
        if (
          neighborNet is BlockNetworkNode neighborNode
            ? neighborNode.ShapeConnectorAt(
              blockAccessor,
              neighborPos,
              face.Opposite
            )
            : neighborNet.HasConnectorAt(
              blockAccessor,
              neighborPos,
              face.Opposite
            )
        )
          requiredChars.Add(face.Code[0]);
        else
          forbiddenChars.Add(face.Code[0]);
      } else if (
          currentOrientation != null
          && neighborBlock.CanAttachBlockAt(
            blockAccessor,
            this,
            neighborPos,
            face.Opposite
          )
        ) {
        if (currentOrientation.Contains(face.Code[0]))
          requiredChars.Add(face.Code[0]);
      }
    }

    return (requiredChars, forbiddenChars);
  }

  /// <summary>The faces of the cell at <paramref name="pos"/> where a compatible network neighbour offers no connector back, so an arm there would meet a forbidden crossing.</summary>
  /// <param name="world">The accessor to read the six neighbours from.</param>
  /// <param name="pos">The cell this block would fill.</param>
  internal BlockFacing[] ForbiddenFaces(IBlockAccessor world, BlockPos pos) =>
    [
      .. ScanNeighbours(world, pos, null)
        .Forbidden.Select(c => BlockNetworkModSystem.SideToFace(c.ToString()))
        .OfType<BlockFacing>(),
    ];

  /// <summary>True when every connector face in <paramref name="orientation"/> lies on the same axis (e.g. "ns", "we", "ud").</summary>
  private static bool IsSingleAxisOrientation(string orientation) =>
    orientation
      .Select(c => BlockFacing.FromFirstLetter(c)?.Axis)
      .Distinct()
      .Count() == 1;

  /// <summary>Recalculates this block's valid orientations when a neighbour changes, unless hand assembly fixed it, and breaks it when unsupported: no connected network neighbours and no solid surface to attach to. A laid part does neither.</summary>
  public override void OnNeighbourBlockChange(
    IWorldAccessor world,
    BlockPos pos,
    BlockPos neighbour
  ) {
    if (Orientation == null || HandAssemblySpec.IsLaid(this))
      return;

    RecalculateAndSyncOrientations(world, pos);

    bool hasSolidSurface = false;
    foreach (var f in BlockFacing.ALLFACES) {
      BlockPos nPos = pos.AddCopy(f);
      if (
        world
          .BlockAccessor.GetBlock(nPos)
          .CanAttachBlockAt(world.BlockAccessor, this, nPos, f.Opposite)
      ) {
        hasSolidSurface = true;
        break;
      }
    }

    if (
      !world
        .Api.ModLoader.GetModSystem<BlockNetworkModSystem>()
        .GetConnectedNeighbors(
          world.BlockAccessor,
          pos,
          ((INetworkMember)this).NetworkTypeAt(world.BlockAccessor, pos)
        )
        .Any() && !hasSolidSurface
    )
      world.BlockAccessor.BreakBlock(pos, null);
  }

  /// <summary>Removes this block's position from the network graph, then calls the base break logic. A fixed piece's own fasteners are lost with it, and the caps fitted to it drop; the fasteners its neighbours hold toward it are lost through <see cref="OnBlockRemoved(IWorldAccessor, BlockPos)"/>. Only a take-off with the wrench returns them. On the server a break of a fixed piece writes its debug line.</summary>
  public override void OnBlockBroken(
    IWorldAccessor world,
    BlockPos pos,
    IPlayer byPlayer,
    float dropQuantityMultiplier = 1
  ) {
    if (BEBehaviorAssembled.At(world.BlockAccessor, pos) is { } record) {
      if (world.Side == EnumAppSide.Server && record.Fixed)
        HandAssemblyServer.LogBreak(world, byPlayer, this, pos, record);
      if (byPlayer?.WorldData.CurrentGameMode != EnumGameMode.Creative)
        foreach (ItemStack cap in record.Caps)
          world.SpawnItemEntity(cap.Clone(), pos.ToVec3d().Add(0.5, 0.5, 0.5));
    }

    world
      .Api.ModLoader.GetModSystem<BlockNetworkModSystem>()
      .RemoveNode(world.BlockAccessor, pos);

    base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
  }

  /// <summary>Clears the fastener records, and the free marks, the neighbours hold toward this block's position, and loses their fasteners; runs for a break, a burst and a take-off alike. A creative take-off of a fixed piece keeps them: it moves the piece's own records onto its neighbours first and removes the block with this clearing off.</summary>
  public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos) {
    HandAssemblyServer.ClearRecordsToward(world.BlockAccessor, pos);
    base.OnBlockRemoved(world, pos);
  }
  #endregion

  #region IWrenchOrientable
  /// <summary>Cycles the block's orientation through <see cref="GetWrenchOrientations"/> and re-registers the node in the network graph. On a laid part it does nothing. On a fixed piece it cycles nothing: a server click without sneak that is not a weep re-make takes off the cap of the end nearest the hit point, and tells the player a refusal.</summary>
  public virtual void Rotate(
    EntityAgent byEntity,
    BlockSelection blockSel,
    int dir
  ) {
    if (Type == null || Orientation == null || HandAssemblySpec.IsLaid(this))
      return;

    IWorldAccessor world = byEntity.World;
    BlockPos pos = blockSel.Position;
    BlockEntity? be = world.BlockAccessor.GetBlockEntity(pos);

    if (BEBehaviorAssembled.At(world.BlockAccessor, pos)?.Fixed == true) {
      if (
        world.Side == EnumAppSide.Server
        && !byEntity.Controls.Sneak
        && !WrenchFixed(world, pos, blockSel)
        && byEntity is EntityPlayer { Player: IServerPlayer player }
        && HandAssemblyServer.Cap(
          world,
          player,
          pos,
          blockSel.HitPosition ?? new Vec3d(0.5, 0.5, 0.5)
        )
          is { } refusal
      )
        HandAssemblyServer.Tell(world, player, refusal.Code, refusal.Args);
      return;
    }

    if (!CanWrenchRotate(world, pos))
      return;

    string[] choices = GetWrenchOrientations(world, pos);
    if (choices.Length == 0)
      return;

    int currentIndex = Array.IndexOf(choices, Orientation);
    if (currentIndex == -1)
      return;

    int nextIndex = (currentIndex + dir) % choices.Length;
    if (nextIndex < 0)
      nextIndex += choices.Length;

    BlockBehaviorExOrientable? orientable =
      GetBehavior<BlockBehaviorExOrientable>();

    // Every node def is expected to declare this behaviour; a missing one fails loudly here.
    if (orientable == null) {
      world.Logger.Error(
        "[exlib] {0} is a network node carrying no ExOrientable behaviour, so the wrench cannot "
          + "re-orient it. Declare it with ExBlockDef.NetworkOriented().",
        Code
      );
      return;
    }

    var netManager = world.Api.ModLoader.GetModSystem<BlockNetworkModSystem>();

    // Remove and add with broadcast keeps the graph and the block's connector faces in step during the swap.
    netManager.RemoveNode(world.BlockAccessor, pos);

    string failureCode = "";
    Block? turned = world.GetBlock(
      this.WithVariant("orientation", choices[nextIndex])
    );
    if (
      turned != null
      && !AcceptsPlacement(
        world,
        (byEntity as EntityPlayer)?.Player,
        turned,
        pos,
        ref failureCode
      )
    ) {
      netManager.AddNode(world.BlockAccessor, pos, NetworkType);
      return;
    }

    if (orientable.ApplyOrientation(world, pos, choices[nextIndex])) {
      be?.MarkDirty(true);

      foreach (var face in BlockFacing.ALLFACES)
        RecalculateAndSyncOrientations(world, pos.AddCopy(face));
    }

    netManager.AddNode(
      world.BlockAccessor,
      pos,
      ((INetworkMember)this).NetworkTypeAt(world.BlockAccessor, pos)
    );
  }

  /// <summary>Serves a plain wrench click on a fixed piece; the wrench wears either way.</summary>
  /// <param name="world">The server world.</param>
  /// <param name="pos">The piece's position.</param>
  /// <param name="selection">The aim of the click.</param>
  /// <returns>True when the click did something, so the player needs no message; false by default.</returns>
  protected internal virtual bool WrenchFixed(
    IWorldAccessor world,
    BlockPos pos,
    BlockSelection selection
  ) => false;

  /// <summary>Whether the piece at <paramref name="pos"/> is cracked beyond re-making, so taking it off returns its fasteners and not the piece; false by default.</summary>
  /// <param name="world">The server world.</param>
  /// <param name="pos">The piece's position.</param>
  /// <returns>True when taking the piece off returns only its fasteners.</returns>
  protected internal virtual bool IsCrackedAt(
    IWorldAccessor world,
    BlockPos pos
  ) => false;

  /// <summary>Returns the orientation cycle a wrench rotates through at <paramref name="pos"/>: recomputed from topology for full cubes, or read from the block entity for thin-profile pipes.</summary>
  protected string[] GetWrenchOrientations(IWorldAccessor world, BlockPos pos) {
    if (Type == null)
      return [];

    if (IsFullCube)
      return ComputeValidOrientations(world.BlockAccessor, pos, Type, null);

    return
      world.BlockAccessor.GetBlockEntity(pos) is BlockEntityNetworkNode beNet
      && beNet.PossibleOrientations is { Length: > 0 }
      ? beNet.PossibleOrientations
      : ComputeValidOrientations(world.BlockAccessor, pos, Type, null);
  }

  /// <summary>True when the block fills its whole cell (full-cube collision box); such blocks accept any orientation.</summary>
  protected virtual bool IsFullCube =>
    CollisionBoxes is { Length: 1 } boxes && IsFullCubeBox(boxes[0]);

  private static bool IsFullCubeBox(Cuboidf b) =>
    b.X1 <= 0 && b.Y1 <= 0 && b.Z1 <= 0 && b.X2 >= 1 && b.Y2 >= 1 && b.Z2 >= 1;

  /// <summary>Whether a wrench can rotate this block at <paramref name="pos"/>; false when only one orientation is valid, and always false for an <see cref="IFillerHost"/>, whose fillers a turn would leave behind.</summary>
  protected virtual bool CanWrenchRotate(IWorldAccessor world, BlockPos pos) =>
    this is not IFillerHost && GetWrenchOrientations(world, pos).Length > 1;
  #endregion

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

  #region Interaction help
  /// <summary>Appends the wrench rotate hint to the placed-block help when the block can be rotated here. A fixed hand-assembled piece lists its take-off, and the cap take-off once, on the right button, when a wrench is in the player's main hand and the end nearest the aim carries a cap, in place of the rotate hint.</summary>
  public override WorldInteraction[] GetPlacedBlockInteractionHelp(
    IWorldAccessor world,
    BlockSelection selection,
    IPlayer forPlayer
  ) {
    WorldInteraction[] baseHelp =
      base.GetPlacedBlockInteractionHelp(world, selection, forPlayer) ?? [];

    if (HandAssemblySpec.IsLaid(this))
      return baseHelp;

    IBlockAccessor accessor = world.BlockAccessor;
    if (
      BEBehaviorAssembled.At(accessor, selection.Position)
        is { Fixed: true } record
      && HandAssemblySpec.Of(this) is { } spec
    ) {
      List<WorldInteraction> fixedHelp =
      [
        .. baseHelp,
        new WorldInteraction
        {
          ActionLangCode = ExlibLang.BlockhelpHandassemblyTakeoff,
          MouseButton = EnumMouseButton.Right,
          HotKeyCode = "shift",
          Itemstacks = HandAssemblySpec.ToolStacks(world, spec.TakeOffTool),
        },
      ];
      if (
        forPlayer.InventoryManager.ActiveHotbarSlot.Itemstack?.Collectible?.Code?.Path.Contains(
          "wrench"
        ) == true
        && !WrenchFixed(world, selection.Position, selection)
        && HandAssemblyServer.CappedEnd(
          accessor,
          this,
          selection.Position,
          record,
          selection.HitPosition ?? new Vec3d(0.5, 0.5, 0.5)
        ) != null
      )
        fixedHelp.Add(
          new WorldInteraction {
            ActionLangCode = ExlibLang.BlockhelpHandassemblyCapoff,
            MouseButton = EnumMouseButton.Right,
            Itemstacks = ExItems.WrenchStacks(world),
          }
        );
      if (
        HandAssemblyServer.HoldsTool(
          forPlayer.InventoryManager.ActiveHotbarSlot,
          spec.Fastener
        )
      )
        fixedHelp.Add(
          new WorldInteraction {
            ActionLangCode = ExlibLang.BlockhelpHandassemblyKey,
            MouseButton = EnumMouseButton.Right,
            HotKeyCode = "shift",
            Itemstacks = HandAssemblySpec.ToolStacks(world, spec.Tool),
          }
        );
      return [.. fixedHelp];
    }

    if (!CanWrenchRotate(world, selection.Position))
      return baseHelp;

    return baseHelp
      .Append(
        new WorldInteraction {
          ActionLangCode = "exlib:blockhelp-rotate",
          MouseButton = EnumMouseButton.Right,
          Itemstacks = ExItems.WrenchStacks(world),
        }
      )
      .ToArray();
  }
  #endregion

  #region Collision and selection boxes
  protected readonly Dictionary<string, Cuboidf[]> collisionBoxesCache = [];
  protected readonly Dictionary<string, Cuboidf[]> selectionBoxesCache = [];

  /// <summary>Pre-computes rotated collision and selection box arrays for every (type, orientation) pair.</summary>
  protected virtual void PrecomputeRotatedBoxes() {
    if (ControlBoxes.PrincipalRow(this) is { } row) {
      PrecomputeCells(row);
      return;
    }
    if (CollisionBoxes == null || CollisionBoxes.Length == 0)
      return;
    Vec3d pivot = new(0.5, 0.5, 0.5);

    foreach (var kvp in AllowedOrientations) {
      foreach (string orient in kvp.Value) {
        GetTurnedRotations(
          orient,
          Variant["turn"],
          out float rotX,
          out float rotY,
          out float rotZ
        );
        string cacheKey = $"{kvp.Key}-{orient}";

        Cuboidf[] rotatedCollision = new Cuboidf[CollisionBoxes.Length];
        for (int i = 0; i < CollisionBoxes.Length; i++)
          rotatedCollision[i] = CollisionBoxes[i]
            .RotatedCopy(rotX, rotY, rotZ, pivot);
        collisionBoxesCache[cacheKey] = rotatedCollision;

        Cuboidf[] baseSelection = SelectionBoxes ?? CollisionBoxes;
        Cuboidf[] rotatedSelection = new Cuboidf[baseSelection.Length];
        for (int i = 0; i < baseSelection.Length; i++)
          rotatedSelection[i] = baseSelection[i]
            .RotatedCopy(rotX, rotY, rotZ, pivot);
        selectionBoxesCache[cacheKey] = rotatedSelection;
      }
    }
  }

  private readonly Dictionary<string, ControlBoxes.PlacedCell> cellCache = [];

  // A host node turns its cell by StructureAngle as its fillers turn; any other node by its
  // orientation's 3D rotation, with ids re-attached by CellBoxes.Turned.
  private void PrecomputeCells(CellBoxes row) {
    Vec3d pivot = new(0.5, 0.5, 0.5);
    foreach (var kvp in AllowedOrientations) {
      foreach (string orient in kvp.Value) {
        CellBoxes turned;
        if (this is IFillerHost host)
          turned = row.Turned(((host.StructureAngle % 360) + 360) % 360);
        else {
          GetTurnedRotations(
            orient,
            Variant["turn"],
            out float rotX,
            out float rotY,
            out float rotZ
          );
          turned = row.Turned(box => box.RotatedCopy(rotX, rotY, rotZ, pivot));
        }
        cellCache[$"{kvp.Key}-{orient}"] = new ControlBoxes.PlacedCell(
          turned,
          BlockControls.HasParts(this)
        );
      }
    }
  }

  public override Cuboidf[] GetCollisionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) {
    if (Type == null || Orientation == null)
      return base.GetCollisionBoxes(blockAccessor, pos);
    string key = $"{Type}-{Orientation}";
    if (cellCache.Count > 0 && cellCache.TryGetValue(key, out var cell))
      return (
          this is IFillerHost host
            ? ControlBoxes.EntityCollision(
              blockAccessor,
              pos,
              new Vec3i(0, 0, 0),
              ((host.StructureAngle % 360) + 360) % 360
            )
            : null
        ) ?? cell.At(blockAccessor, pos).Collision;
    return collisionBoxesCache.TryGetValue(key, out Cuboidf[]? boxes)
      ? boxes
      : base.GetCollisionBoxes(blockAccessor, pos);
  }

  public override Cuboidf[] GetParticleCollisionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) => ParticleCollisionBoxes ?? GetCollisionBoxes(blockAccessor, pos);

  public override Cuboidf[] GetSelectionBoxes(
    IBlockAccessor blockAccessor,
    BlockPos pos
  ) {
    if (Type == null || Orientation == null)
      return base.GetSelectionBoxes(blockAccessor, pos);
    string key = $"{Type}-{Orientation}";
#if GAME_GE_1_22
    if (cellCache.Count > 0 && cellCache.TryGetValue(key, out var cell))
      return cell.At(blockAccessor, pos).Selection;
#endif
    return selectionBoxesCache.TryGetValue(key, out Cuboidf[]? boxes)
      ? boxes
      : base.GetSelectionBoxes(blockAccessor, pos);
  }

  /// <summary>Answers no <see cref="IWrenchOrientable"/> for a laid part, so a wrench takes no wear on it, and, on 1.22, <see cref="ICustomSelectionBoxRender"/> only when the block has a <c>controls</c>
  /// table, so a block without one is outlined as vanilla outlines it.</summary>
  public override T GetInterface<T>(IWorldAccessor world, BlockPos pos) {
    if (typeof(T) == typeof(IWrenchOrientable) && HandAssemblySpec.IsLaid(this))
      return null!;
#if GAME_GE_1_22
    if (
      typeof(T) == typeof(ICustomSelectionBoxRender)
      && BlockControls.Of(this).Count == 0
    )
      return null!;
#endif
    return base.GetInterface<T>(world, pos);
  }

#if GAME_GE_1_22

  /// <summary>Outlines the hit control whole through <see cref="ControlOutline"/>.</summary>
  public void RenderSelectionBoxes(
    BlockSelection blockSel,
    RenderBoxDelegate renderBoxHandler
  ) => ControlOutline.Render(this, api, blockSel, renderBoxHandler);
#endif

  /// <summary>Returns the Euler rotation in degrees, applied about the block centre in the tessellator's order
  /// (Z, then Y, then X), for <paramref name="orientation"/> turned to <paramref name="turn"/>; the selection,
  /// collision and cell boxes take it. The default ignores <paramref name="turn"/> and returns
  /// <see cref="GetRotations"/>.</summary>
  /// <param name="orientation">The orientation token, e.g. "ns" or "ud".</param>
  /// <param name="turn">The face letter of the block's <c>turn</c> variant; null when the block has no turn group.
  /// May name a face along the token's axis while the caches fill for other orientations: an override returns the
  /// unturned rotation then.</param>
  /// <param name="rotX">Degrees about X.</param>
  /// <param name="rotY">Degrees about Y.</param>
  /// <param name="rotZ">Degrees about Z.</param>
  protected virtual void GetTurnedRotations(
    string orientation,
    string? turn,
    out float rotX,
    out float rotY,
    out float rotZ
  ) => GetRotations(orientation, out rotX, out rotY, out rotZ);

  /// <summary>Returns the Euler rotation angles in degrees for <paramref name="orientation"/>.</summary>
  protected virtual void GetRotations(
    string orientation,
    out float rotX,
    out float rotY,
    out float rotZ
  ) {
    rotX = 0;
    rotY = 0;
    rotZ = 0;

    switch (orientation) {
      // Base states (zero rotation)
      case "n":
      case "ns":
      case "nw":
      case "wne":
      case "nswe":
        break;

      // Y-axis 90 deg
      case "e":
      case "we":
      case "ws":
      case "swn":
        rotY = 90;
        break;

      // Y-axis 180 deg
      case "s":
      case "sn":
      case "se":
      case "esw":
        rotY = 180;
        break;

      // Y-axis 270 deg
      case "w":
      case "ew":
      case "en":
      case "nes":
        rotY = 270;
        break;

      // X-axis 90 deg
      case "u":
      case "ud":
      case "uwe":
        rotX = 90;
        break;

      // X-axis 270 deg
      case "d":
      case "du":
      case "dwe":
        rotX = 270;
        break;

      // Z-axis 90 deg variants
      case "dn":
      case "dnu":
      case "nsud":
        rotZ = 90;
        break;
      case "dw":
      case "dwu":
      case "weud":
        rotZ = 90;
        rotY = 90;
        break;
      case "ds":
      case "dsu":
        rotZ = 90;
        rotY = 180;
        break;
      case "de":
      case "deu":
        rotZ = 90;
        rotY = 270;
        break;

      // Z-axis 270 deg variants
      case "un":
        rotZ = 270;
        break;
      case "uw":
        rotZ = 270;
        rotY = 90;
        break;
      case "us":
        rotZ = 270;
        rotY = 180;
        break;
      case "ue":
        rotZ = 270;
        rotY = 270;
        break;

      // Corners are drawn at unw
      case "uen":
        rotY = 270;
        break;
      case "use":
        rotY = 180;
        break;
      case "uws":
        rotY = 90;
        break;
      case "den":
        rotZ = 180;
        break;
      case "dnw":
        rotZ = 180;
        rotY = 90;
        break;
      case "dws":
        rotZ = 180;
        rotY = 180;
        break;
      case "dse":
        rotZ = 180;
        rotY = 270;
        break;

      // Complex multi-axis
      case "uns":
        rotX = 90;
        rotZ = 90;
        break;
      case "dns":
        rotZ = 90;
        rotX = 270;
        break;
    }
  }
  #endregion

  #region Drops
  public override BlockDropItemStack[] GetDropsForHandbook(
    ItemStack handbookStack,
    IPlayer forPlayer
  ) => [new BlockDropItemStack(handbookStack)];

  /// <summary>Always drops the fallback-orientation item, regardless of the in-world orientation variant.</summary>
  public override ItemStack[] GetDrops(
    IWorldAccessor worldMap,
    BlockPos pos,
    IPlayer? byPlayer,
    float dropQuantityMultiplier = 1f
  ) => [FallbackStack(worldMap)];

  /// <summary>The fallback-orientation stack, whatever this node drops.</summary>
  public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) =>
    FallbackStack(world);

  private string[]? _turnStates;

  /// <summary>One stack of this def's fallback-orientation variant at its first turn when the def declares a
  /// turn group, or of this block when that variant is not registered.</summary>
  protected ItemStack FallbackStack(IWorldAccessor world) {
    string fallback = GetFallbackOrientation(Type);
    if (Variant["turn"] != null) {
      _turnStates ??=
      [
        .. ExDefinitions
          .DefinitionsOf(GetType(), Code.Domain)
          .SelectMany(def => def.VariantGroups)
          .Where(group => group.Name == "turn")
          .SelectMany(group => group.States),
      ];
      foreach (string turn in _turnStates) {
        Block? turned = world.GetBlock(
          this.WithVariants(["orientation", "turn"], [fallback, turn])
        );
        if (turned != null)
          return new ItemStack(turned);
      }
    }
    AssetLocation loc = this.WithVariant("orientation", fallback);
    return new ItemStack(world.GetBlock(loc) ?? this);
  }

  /// <summary>Includes the node's material/rock/brick variant in its display name (e.g. "Iron Piping (Straight)").</summary>
  public override string GetHeldItemName(ItemStack itemStack) =>
    ExBlockNames.Decorate(this, base.GetHeldItemName(itemStack));
  #endregion

  #region Abstracts and virtuals
  /// <summary>Identifies which block network type this block belongs to (e.g. "pipe", "molten", "mpenergy").</summary>
  public abstract string NetworkType { get; }

  private Dictionary<string, string[]>? _allowedOrientations;

  /// <summary>Maps shape-type strings (e.g. "straight", "bend") to their valid orientation strings, derived from this block's code-first defs and cached on first read.</summary>
  public virtual Dictionary<string, string[]> AllowedOrientations =>
    _allowedOrientations ??= ExDefinitions.OrientationMap(
      ExDefinitions.DefinitionsOf(GetType(), Code?.Domain ?? "")
    );

  /// <summary>The orientation used for drops and handbook entries of <paramref name="type"/>: the first state <see cref="AllowedOrientations"/> lists for it, or "ns" when absent.</summary>
  protected virtual string GetFallbackOrientation(string? type) =>
    type != null
    && AllowedOrientations.TryGetValue(type, out string[]? states)
    && states.Length > 0
      ? states[0]
      : "ns";

  /// <summary>When true, this node acts as a fixed endpoint and is excluded from neighbour-discovery traversal.</summary>
  public virtual bool IsNetworkEndPoint => false;

  /// <summary>Returns true when a connection to <paramref name="neighborBlock"/> on <paramref name="face"/> is valid even though the neighbour is not a network block.</summary>
  public virtual bool IsValidNonNetworkConnection(
    Block neighborBlock,
    BlockFacing face
  ) => false;

  /// <summary>Returns true when a connection to <paramref name="neighborBlock"/> on <paramref name="face"/> is valid even though the neighbour is not a network block, for a node that needs the neighbour's position to tell. By default the answer of <see cref="IsValidNonNetworkConnection(Block, BlockFacing)"/>.</summary>
  /// <param name="world">Reads the blocks around the node.</param>
  /// <param name="pos">This node's position; the neighbour is at <c>pos</c> moved one step to <paramref name="face"/>.</param>
  /// <param name="neighborBlock">The block at the neighbour's position.</param>
  /// <param name="face">The face of this node the neighbour is on.</param>
  public virtual bool IsValidNonNetworkConnection(
    IBlockAccessor world,
    BlockPos pos,
    Block neighborBlock,
    BlockFacing face
  ) => IsValidNonNetworkConnection(neighborBlock, face);

  /// <summary>Whether this node will physically join <paramref name="neighbour"/>, beyond the geometric checks (matching connectors, same network type). The walk asks both nodes of a pair, so a refusal from either keeps them apart.</summary>
  public virtual bool AcceptsNeighbour(Block neighbour) => true;

  /// <summary>Whether hand assembly offers this block with an arm open where the crossing is refused or forbidden, in place of refusing the placement.</summary>
  internal virtual bool KeepsRefusedArmsOpen => false;

  /// <summary>Returns true if <see cref="Orientation"/> contains the single-char code for <paramref name="face"/>.</summary>
  public virtual bool HasConnectorAt(BlockFacing face) =>
    Orientation != null && Orientation.Contains(face.Code[0]);

  /// <summary>The connector test the orientation pass of a neighbour reads: the block's shape, not a latch a block entity closes at <paramref name="pos"/> and not a cap fitted there. Defaults to the position-aware answer with a fitted cap ignored.</summary>
  protected internal virtual bool ShapeConnectorAt(
    IBlockAccessor world,
    BlockPos pos,
    BlockFacing face
  ) =>
    HasConnectorAt(world, pos, face)
    || (
      HasConnectorAt(face)
      && BEBehaviorAssembled.At(world, pos)?.CapAt(face) != null
    );

  bool INetworkMember.DrawnConnectorAt(
    IBlockAccessor world,
    BlockPos pos,
    BlockFacing face
  ) =>
    ShapeConnectorAt(world, pos, face)
    && !(
      world.GetBlockEntity(pos) is INetworkNode node
      && node.IsConnectionBroken()
    );

  /// <summary>Position-aware connector test, answering <see cref="INetworkMember.HasConnectorAt"/>. Defaults to the position-less answer, <c>false</c> on a face a cap is fitted to (<see cref="BEBehaviorAssembled.CapAt"/>).</summary>
  public virtual bool HasConnectorAt(
    IBlockAccessor world,
    BlockPos pos,
    BlockFacing face
  ) =>
    HasConnectorAt(face)
    && BEBehaviorAssembled.At(world, pos)?.CapAt(face) == null;

  /// <summary>Returns all block faces that have a network connector, or null if unorientated; null and empty mean different things.</summary>
  public virtual BlockFacing[]? GetConnectorFaces() =>
    Orientation == null
      ? null
      : BlockNetworkModSystem.SidesToFaces(Orientation);

  public override bool CanAttachBlockAt(
    IBlockAccessor world,
    Block block,
    BlockPos pos,
    BlockFacing blockFace,
    Cuboidi attachmentArea
  ) => HasConnectorAt(blockFace);

  /// <summary>Recomputes the valid orientations for the block at <paramref name="pos"/>, updates the block entity, and swaps it out when the current orientation has become invalid. A piece hand assembly fixed keeps its token and is left as it is, and so does an <see cref="IFillerHost"/>, which a neighbour scan would turn without moving its fillers.</summary>
  public virtual void RecalculateAndSyncOrientations(
    IWorldAccessor world,
    BlockPos pos
  ) {
    if (
      world.BlockAccessor.GetBlock(pos) is not BlockNetworkNode netBlock
      || netBlock.Type == null
    )
      return;
    if (
      world.BlockAccessor.GetBlockEntity(pos)
      is not BlockEntityNetworkNode beNet
    )
      return;
    if (BEBehaviorAssembled.At(world.BlockAccessor, pos)?.Fixed == true)
      return;
    if (netBlock is IFillerHost)
      return;

    string[] finalChoices = netBlock.ComputeValidOrientations(
      world.BlockAccessor,
      pos,
      netBlock.Type,
      netBlock.Orientation
    );

    if (finalChoices.Length == 0) {
      world.BlockAccessor.BreakBlock(pos, null);
      return;
    }

    // netBlock.Orientation, not this.Orientation: Rotate runs this against each neighbour of the wrenched block.
    beNet.Orientation = netBlock.Orientation;
    beNet.PossibleOrientations = finalChoices;
    beNet.MarkDirty(true);

    // Applied to netBlock, never to `this`: the same call runs against each neighbour from Rotate.
    if (
      netBlock.Orientation != null
      && !finalChoices.Contains(netBlock.Orientation)
    )
      netBlock
        .GetBehavior<BlockBehaviorExOrientable>()
        ?.ApplyOrientation(world, pos, finalChoices[0]);
  }
  #endregion
}
