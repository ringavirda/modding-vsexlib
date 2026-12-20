using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;
#if GAME_GE_1_22
using ExpandedLib.Recording;
#endif

namespace ExpandedLib.Structures;

/// <summary>
/// Client-side aiming preview of an <see cref="IMegablockFootprint"/> block item: tints the footprint the
/// placement would reserve (the cell the aimed host parks the block in, when it takes it) green where clear and red where the room check refuses, in the colours of
/// <see cref="ExCoursePreview"/>. The block attaches it to itself on the client.
/// </summary>
[CollectibleBehaviorRegister("ExMegablockPreview", PrefixModId = false)]
public class CollectibleBehaviorMegablockPreview(CollectibleObject collObj)
  : CollectibleBehavior(collObj) {
  private ExCoursePreview? _preview;
  private string? _aimKey;

  /// <summary>The cells a placement of <paramref name="held"/> aimed at <paramref name="selection"/> would
  /// reserve, split by what the room check decides.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="held">The block item held; a block that is not an <see cref="IMegablockFootprint"/> gives
  /// two empty lists. It is turned to the variant its <see cref="IMegablockFootprint.PlacedBlock"/>
  /// returns, as its placement turns.</param>
  /// <param name="player">The player aiming; the placed variant is chosen for it.</param>
  /// <param name="selection">The block looked at and the face aimed at; the placement is on the aimed cell
  /// when the block there is replaceable by <paramref name="held"/>, else on the cell across the face. When
  /// the aimed block takes <paramref name="held"/> itself (<see cref="IFillerInteractionTarget.TakesHeldBlock"/>,
  /// unsneaked) the footprint is the one cell of its <see cref="IFillerInteractionTarget.ParkedPose"/>.</param>
  /// <returns><c>Clear</c>: the principal cell and the reserved cells that take the footprint, or the parked
  /// cell of a taking host. <c>Refuse</c>: those that do not, every one of them when the block's room check
  /// refuses with no single cell to blame, or the parked cell when the host's pose carries a refusal. Both
  /// lists are empty when a taking host names no pose or <paramref name="held"/> claims the aim
  /// (<see cref="IMegablockFootprint.ClaimsAim"/>). World positions; both lists are new.</returns>
  public static (
    IReadOnlyList<BlockPos> Clear,
    IReadOnlyList<BlockPos> Refuse
  ) Footprint(
    IWorldAccessor world,
    Block held,
    IPlayer player,
    BlockSelection selection
  ) {
    var (clear, refuse, _) = Evaluate(world, held, player, selection);
    return (clear, refuse);
  }

  private static (
    IReadOnlyList<BlockPos> Clear,
    IReadOnlyList<BlockPos> Refuse,
    string? Reason
  ) Evaluate(
    IWorldAccessor world,
    Block held,
    IPlayer player,
    BlockSelection selection
  ) {
    List<BlockPos> clear = [];
    List<BlockPos> refuse = [];
    if (held is not IMegablockFootprint start)
      return (clear, refuse, null);
    if (Claimed(world, held, player, selection))
      return (clear, refuse, null);
    if (Taken(world, player, selection)) {
      if (
        BlockStructureFiller.ParkedPoseAt(world, player, selection) is { } pose
      ) {
        (pose.Refusal == null ? clear : refuse).Add(pose.Cell.Copy());
        return (clear, refuse, pose.Refusal);
      }
      return (clear, refuse, null);
    }

    BlockSelection placing = PlacingSelection(world, held, selection);
    Block? placed = start.PlacedBlock(world, player, placing);
    if (placed is not IMegablockFootprint mega)
      return (clear, refuse, null);

    List<FillerCell> cells = mega.ReservedCellsAt(world, placing.Position);
    List<BlockPos> refusing = StructureFillers.RefusingCells(world, cells);
    Block principal = world.BlockAccessor.GetBlock(placing.Position);
    bool principalClear = principal.Id == 0 || principal.IsReplacableBy(placed);

    if (principalClear)
      clear.Add(placing.Position.Copy());
    else
      refuse.Add(placing.Position.Copy());
    foreach (FillerCell cell in cells) {
      if (cell.Pos.Equals(placing.Position))
        continue;
      (refusing.Contains(cell.Pos) ? refuse : clear).Add(cell.Pos.Copy());
    }

    if (StandingOf(world, held, selection)) {
      refuse.AddRange(clear);
      clear.Clear();
      return (clear, refuse, ExlibLang.MegablockRefusedTaken);
    }
    if (refuse.Count == 0 && !mega.HasRoomAt(world, placing.Position)) {
      refuse.AddRange(clear);
      clear.Clear();
    }
    if (refuse.Count == 0)
      return (clear, refuse, null);
    bool taken = refuse.Exists(pos =>
      world.BlockAccessor.GetBlock(pos) is BlockStructureFiller
    );
    return (
      clear,
      refuse,
      taken ? ExlibLang.MegablockRefusedTaken : ExlibLang.MegablockRefusedRoom
    );
  }

  /// <summary>What the footprint of <paramref name="held"/> aimed at <paramref name="selection"/> depends on
  /// besides the aimed cell: the aimed face and the variant its <see cref="IMegablockFootprint.PlacedBlock"/>
  /// returns.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="held">The block item held.</param>
  /// <param name="player">The player aiming; the placed variant is chosen for it.</param>
  /// <param name="selection">The block looked at; null when none.</param>
  /// <returns>A key that differs whenever the footprint can; empty when nothing is selected.</returns>
  internal static string AimKey(
    IWorldAccessor world,
    Block held,
    IPlayer player,
    BlockSelection? selection
  ) {
    if (selection == null)
      return "";
    if (Claimed(world, held, player, selection))
      return "claimed";
    if (Taken(world, player, selection)) {
      var pose = BlockStructureFiller.ParkedPoseAt(world, player, selection);
      return "parked|"
        + pose?.Placed.Code
        + "|"
        + pose?.Cell
        + "|"
        + pose?.Refusal;
    }
    Block? placed = held is IMegablockFootprint mega
      ? mega.PlacedBlock(
        world,
        player,
        PlacingSelection(world, held, selection)
      )
      : null;
    return selection.Face?.Code + "|" + placed?.Code;
  }

  /// <summary>What the shape preview of <paramref name="held"/> aimed at <paramref name="selection"/> draws.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="held">The block item held.</param>
  /// <param name="player">The player aiming; the placed variant is chosen for it.</param>
  /// <param name="selection">The block looked at; null when none.</param>
  /// <returns>The variant placed, the cell it stands in, whether a footprint cell refuses it with the lang key of
  /// the reason (a filler of another structure on a cell, else no room) and its ports; when the aimed host
  /// takes <paramref name="held"/>, the pose its <see cref="IFillerInteractionTarget.ParkedPose"/> gives, refused
  /// with the reason it carries, and no ports. Null when nothing is selected, <paramref name="held"/> is not an
  /// <see cref="IMegablockFootprint"/>, it places no block, it claims the aim
  /// (<see cref="IMegablockFootprint.ClaimsAim"/>), or a taking host names no pose.</returns>
  internal static ShapeAim? Aim(
    IWorldAccessor world,
    Block held,
    IPlayer player,
    BlockSelection? selection
  ) {
    if (selection == null || held is not IMegablockFootprint start)
      return null;
    if (Claimed(world, held, player, selection))
      return null;
    if (Taken(world, player, selection))
      return
        BlockStructureFiller.ParkedPoseAt(world, player, selection) is { } pose
        ? new ShapeAim(
          pose.Placed,
          pose.Cell,
          pose.Refusal != null,
          pose.Refusal,
          []
        )
        : null;
    BlockSelection placing = PlacingSelection(world, held, selection);
    if (start.PlacedBlock(world, player, placing) is not { } placed)
      return null;
    var (_, refuse, reason) = Evaluate(world, held, player, selection);
    return new ShapeAim(
      placed,
      placing.Position,
      reason != null,
      reason,
      Ports(world, placed, placing.Position)
    );
  }

  /// <summary>The connectors <paramref name="placed"/> standing at <paramref name="principal"/> opens out of its
  /// footprint, read as the placed machine joins by them: the principal's own <see cref="INetworkMember"/> answer,
  /// and on each footprint cell its passive port, the network memberships it hosts and the mechanical-power
  /// behaviours it hosts, all turned as placed. Each comes with whether the cell across joins it; a sealed face
  /// shows open. A face toward another cell of the footprint is no port.</summary>
  /// <param name="world">The world read for the cells across and the hosted behaviour classes; the footprint
  /// cells may be empty.</param>
  /// <param name="placed">The block that will stand at <paramref name="principal"/>.</param>
  /// <param name="principal">The principal cell.</param>
  /// <returns>The principal's ports, then each footprint cell's in the order
  /// <see cref="IMegablockFootprint.ReservedCellsAt"/> gives the cells, faces in <see cref="BlockFacing.ALLFACES"/>
  /// order; a new list, empty when nothing opens.</returns>
  internal static IReadOnlyList<PreviewPort> Ports(
    IWorldAccessor world,
    Block placed,
    BlockPos principal
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    List<FillerCell> fillers = placed is IMegablockFootprint mega
      ? mega.ReservedCellsAt(world, principal)
      : [];
    HashSet<BlockPos> footprint = [principal, .. fillers.Select(c => c.Pos)];
    List<PreviewPort> ports = [];
    if (placed is INetworkMember member)
      foreach (BlockFacing face in BlockFacing.ALLFACES) {
        BlockPos across = principal.AddCopy(face);
        if (
          footprint.Contains(across)
          || !member.HasConnectorAt(accessor, principal, face)
        )
          continue;
        ports.Add(
          new PreviewPort(
            principal.Copy(),
            face,
            BlockNetworkModSystem.JoinsAcross(
              accessor,
              principal,
              member,
              placed,
              accessor.GetBlock(across),
              across,
              face
            )
          )
        );
      }
    Block filler = world.GetBlock(StructureFillers.FillerCode) ?? placed;
    foreach (FillerCell cell in fillers) {
      if (cell.Pos.Equals(principal))
        continue;
      var (members, power) = Hosted(world, principal, cell);
      foreach (BlockFacing face in BlockFacing.ALLFACES) {
        BlockPos across = cell.Pos.AddCopy(face);
        if (
          !footprint.Contains(across)
          && FillerPortJoins(world, cell, members, power, filler, face)
            is { } joined
        )
          ports.Add(new PreviewPort(cell.Pos.Copy(), face, joined));
      }
    }
    return ports;
  }

  /// <summary>Whether the cell across <paramref name="face"/> of the footprint cell <paramref name="cell"/> joins
  /// the connector the cell opens there, or null when it opens none: a connector of <paramref name="members"/>,
  /// or an axle coupling of a mechanical-power behaviour of <paramref name="power"/>.</summary>
  private static bool? FillerPortJoins(
    IWorldAccessor world,
    FillerCell cell,
    List<INetworkMember> members,
    List<FillerBehavior> power,
    Block filler,
    BlockFacing face
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    BlockPos across = cell.Pos.AddCopy(face);
    Block neighbour = accessor.GetBlock(across);
    bool open = false;
    bool joined = false;
    foreach (INetworkMember member in members) {
      if (!member.HasConnectorAt(accessor, cell.Pos, face))
        continue;
      open = true;
      joined |= BlockNetworkModSystem.JoinsAcross(
        accessor,
        cell.Pos,
        member,
        filler,
        neighbour,
        across,
        face
      );
    }
    foreach (FillerBehavior hosted in power) {
      if (!BlockStructureFiller.CouplesMechPowerOn(hosted, face))
        continue;
      open = true;
      joined |=
        neighbour is IMechanicalPowerBlock axle
        && axle.HasMechPowerConnectorAt(world, across, face.Opposite
#if GAME_GE_1_22
          , null!
#endif
        );
    }
    return open ? joined : null;
  }

  /// <summary>What the footprint cell <paramref name="cell"/> couples by once placed. <c>Members</c>: its passive
  /// port, and each network membership it hosts, configured from the cell as the placed filler configures it.
  /// <c>Power</c>: the declarations of the mechanical-power behaviours it hosts.</summary>
  private static (
    List<INetworkMember> Members,
    List<FillerBehavior> Power
  ) Hosted(IWorldAccessor world, BlockPos principal, FillerCell cell) {
    List<INetworkMember> members = [];
    List<FillerBehavior> power = [];
    if (cell.PortFace != null)
      members.Add(
        new HostedPort(
          cell.PortNetworkType ?? "",
          [
            .. BlockFacing.ALLFACES.Where(face =>
              BlockStructureFiller.PortsOn(cell.PortFace, face)
            ),
          ]
        )
      );
    var detached = new BlockEntityStructureFiller {
      Pos = cell.Pos.Copy(),
      Principal = principal.Copy(),
    };
    foreach (FillerBehavior hosted in cell.Behaviors ?? []) {
      BlockEntityBehavior? behavior =
        world.Api.ClassRegistry.CreateBlockEntityBehavior(
          detached,
          hosted.Code
        );
      if (behavior is BEBehaviorMPBase)
        power.Add(hosted);
      if (behavior is not BEBehaviorNetworkMember member)
        continue;
      member.ConfigureFromFiller(
        principal,
        hosted.ConnectorFace,
        hosted.Properties
      );
      if (member.Connectors.Length == 0)
        member.DeclareConnectors(hosted.Properties?["connectors"].AsString());
      members.Add(
        new HostedPort(
          member.NetworkType.Length > 0
            ? member.NetworkType
            : hosted.Properties?["networkType"].AsString() ?? "",
          [
            .. BlockFacing.ALLFACES.Where(face =>
              member.HasConnectorAt(world.BlockAccessor, cell.Pos, face)
            ),
          ]
        )
      );
    }
    return (members, power);
  }

  /// <summary>A connector a footprint cell will carry, standing in for the filler and its membership before
  /// either is placed.</summary>
  private sealed class HostedPort(string networkType, BlockFacing[] faces)
    : INetworkMember {
    public string NetworkType => networkType;

    public bool HasConnectorAt(
      IBlockAccessor world,
      BlockPos pos,
      BlockFacing face
    ) => System.Array.IndexOf(faces, face) >= 0;
  }

  /// <summary>Whether the held block's own click claims the aim, so no placement is previewed. A sneaking
  /// player places the block first, so no held block claims.</summary>
  private static bool Claimed(
    IWorldAccessor world,
    Block held,
    IPlayer player,
    BlockSelection selection
  ) =>
    player.Entity?.Controls.ShiftKey != true
    && held is IMegablockFootprint start
    && start.ClaimsAim(world, player, selection);

  /// <summary>Whether the block aimed at takes the held block itself, so the placement preview follows its
  /// parked pose instead of a free placement. A sneaking player places the block first, so no host takes it.</summary>
  private static bool Taken(
    IWorldAccessor world,
    IPlayer player,
    BlockSelection selection
  ) =>
    player.Entity?.Controls.ShiftKey != true
    && BlockStructureFiller.TakesHeld(world, player, selection.Position);

  /// <summary>Whether the aimed cell is the principal or a filler of a standing structure of the held block's
  /// type, whatever its turn. Such an aim is refused whichever own cell or face is aimed.</summary>
  private static bool StandingOf(
    IWorldAccessor world,
    Block held,
    BlockSelection selection
  ) {
    IBlockAccessor accessor = world.BlockAccessor;
    Block aimed = accessor.GetBlock(selection.Position);
    if (
      aimed is BlockStructureFiller
      && accessor.GetBlockEntity(selection.Position)
        is BlockEntityStructureFiller { Principal: { } principalPos }
    )
      aimed = accessor.GetBlock(principalPos);
    return aimed is IMegablockFootprint
      && aimed.Code.Domain == held.Code.Domain
      && TypeOf(aimed) == TypeOf(held);
  }

  /// <summary>The block's code path without its trailing variant segment, which is the orientation: two blocks
  /// of one type differ only in the turn.</summary>
  private static string TypeOf(Block block) {
    string path = block.Code.Path;
    int dash = path.LastIndexOf('-');
    return dash >= 0 && block.Variant.Values.Contains(path[(dash + 1)..])
      ? path[..dash]
      : path;
  }

  /// <summary>The selection a placement of <paramref name="held"/> is made with: the aimed cell when its block
  /// is replaceable by <paramref name="held"/>, else the cell across the face, with <c>DidOffset</c> set.</summary>
  internal static BlockSelection PlacingSelection(
    IWorldAccessor world,
    Block held,
    BlockSelection selection
  ) {
    BlockSelection placing = selection.Clone();
    if (
      StandingOf(world, held, selection)
      || !world.BlockAccessor.GetBlock(placing.Position).IsReplacableBy(held)
    ) {
      placing.Position = placing.Position.AddCopy(placing.Face);
      placing.DidOffset = true;
    }
    return Lifted(world, held, placing);
  }

  /// <summary>The selection with its position raised by <see cref="IMegablockFootprint.PlacingLift"/> of
  /// <paramref name="held"/>.</summary>
  /// <param name="world">The world the placement is in; read only.</param>
  /// <param name="held">The block placed.</param>
  /// <param name="placing">The placing selection, already offset across the aimed face.</param>
  /// <returns><paramref name="placing"/> itself when the lift is 0 or <paramref name="held"/> is not an
  /// <see cref="IMegablockFootprint"/>, else a copy.</returns>
  internal static BlockSelection Lifted(
    IWorldAccessor world,
    Block held,
    BlockSelection placing
  ) {
    int lift = held is IMegablockFootprint mega
      ? mega.PlacingLift(world, placing.Position)
      : 0;
    if (lift <= 0)
      return placing;
    BlockSelection lifted = placing.Clone();
    lifted.Position = placing.Position.UpCopy(lift);
    return lifted;
  }

  /// <summary>Drives the preview of the held megablock from the held tick; built on the first call. Client side
  /// only.</summary>
  internal void Preview(ICoreClientAPI capi, IPlayer player) {
    _preview ??= new ExCoursePreview(
      capi,
      "exlib:megablock-preview-" + collObj.Code
    );
    BlockSelection? selection = player.CurrentBlockSelection;
    string key = AimKey(capi.World, (Block)collObj, player, selection);
    if (key != _aimKey)
      _preview.Clear();
    _aimKey = key;
    _preview.Drive(
      player,
      collObj,
      selection,
      sel => {
        var (clear, refuse, reason) = Evaluate(
          capi.World,
          (Block)collObj,
          player,
          sel
        );
        _preview.Reason = reason;
        return (clear, refuse);
      }
    );
  }

  /// <summary>Readies the held-block preview of <paramref name="block"/>: none for a block with a hand-assembly
  /// spec, which previews through hand assembly. Otherwise gives the block the behaviour when it has none and
  /// registers its held tick, which drives the footprint tint; a block with
  /// <see cref="IMegablockFootprint.PreviewsPlacedShape"/> gets a <see cref="MegablockShapePreview"/>
  /// renderer that the tick drives instead. Client side only.</summary>
  /// <param name="block">The block to preview; expected to implement <see cref="IMegablockFootprint"/>, else
  /// its held tick previews nothing.</param>
  /// <param name="capi">The client API the tick and the renderer register on.</param>
  /// <remarks>Run once per block from its <c>OnLoaded</c>; <see cref="BlockFilledMegastructure"/> and
  /// <see cref="Networks.BlockNetworkNode"/> do so themselves.</remarks>
  public static void Attach(Block block, ICoreClientAPI capi) {
    if (HandAssemblySpec.Of(block) != null)
      return;
    var behavior =
      block.GetCollectibleBehavior<CollectibleBehaviorMegablockPreview>(false);
    if (behavior == null) {
      behavior = new CollectibleBehaviorMegablockPreview(block);
      behavior.Initialize(new JsonObject(new JObject()));
      block.CollectibleBehaviors = [.. block.CollectibleBehaviors, behavior];
    }
    MegablockShapePreview? shape = null;
    if (block is IMegablockFootprint { PreviewsPlacedShape: true }) {
      shape = new MegablockShapePreview(capi, block);
#if GAME_GE_1_22
      PlacingProjections.Register(capi, shape);
#endif
      capi.Event.RegisterRenderer(
        shape,
        HandAssemblyClient.Stage,
        "exlib:megablock-shape"
      );
    }
    capi.Event.RegisterGameTickListener(
      _ => {
        if (
          capi.World.Player is { } player
          && ReferenceEquals(
            player.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible,
            block
          )
        ) {
          if (shape != null)
            shape.Update(player);
          else
            behavior.Preview(capi, player);
        }
      },
      50
    );
  }
}

/// <summary>What a shape preview draws: the variant placed, the cell it stands in, whether a footprint cell refuses
/// it with the lang key that names why (set whenever refused), and the ports of the variant over its footprint
/// with whether each joins, and the mesh drawn in place of the variant's own (null for that).</summary>
internal readonly record struct ShapeAim(
  Block Placed,
  BlockPos Cell,
  bool Refused,
  string? Reason,
  IReadOnlyList<PreviewPort> Ports,
  MeshData? Mesh = null
);

/// <summary>A ring a shape preview draws: the footprint cell, in world coordinates, the face of it the connector
/// opens on, and whether the cell across joins it.</summary>
internal readonly record struct PreviewPort(
  BlockPos Cell,
  BlockFacing Face,
  bool Joined
);
