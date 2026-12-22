using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Blocks;
using ExpandedLib.Helpers;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>
/// A structure-local filler cell from the <c>fillerOffsets</c> JSON array, in north orientation: offset,
/// attach flag, optional passive port, and <c>Boxes</c>, the cell's box data (null without box keys).
/// </summary>
public readonly record struct FillerOffset(
  Vec3i Offset,
  bool AllowAttach,
  Cuboidf[]? CollisionBoxes,
  FillerBehavior[]? Behaviors = null,
  string? PortFace = null,
  string? PortNetworkType = null,
  CellBoxes? Boxes = null
) {
  /// <summary>Face letters from "neswud", in the north frame, naming the faces other blocks may attach to,
  /// or null to let <see cref="AllowAttach"/> decide all six. Empty means no face attaches; a set value
  /// wins over <see cref="AllowAttach"/>.</summary>
  public string? AttachFaces { get; init; }

  /// <summary>The cell without box data, as built before <see cref="Boxes"/> existed.</summary>
  public FillerOffset(
    Vec3i offset,
    bool allowAttach,
    Cuboidf[]? collisionBoxes,
    FillerBehavior[]? behaviors,
    string? portFace,
    string? portNetworkType
  )
    : this(
      offset,
      allowAttach,
      collisionBoxes,
      behaviors,
      portFace,
      portNetworkType,
      null
    ) { }

  /// <summary>Deconstructs the six members that existed before <see cref="Boxes"/>.</summary>
  public void Deconstruct(
    out Vec3i offset,
    out bool allowAttach,
    out Cuboidf[]? collisionBoxes,
    out FillerBehavior[]? behaviors,
    out string? portFace,
    out string? portNetworkType
  ) {
    offset = Offset;
    allowAttach = AllowAttach;
    collisionBoxes = CollisionBoxes;
    behaviors = Behaviors;
    portFace = PortFace;
    portNetworkType = PortNetworkType;
  }
}

/// <summary>
/// A resolved world-space filler cell: attach flag, and collision boxes, behaviour connector faces
/// and <see cref="PortFace"/> already rotated into the placed orientation.
/// </summary>
public readonly record struct FillerCell(
  BlockPos Pos,
  bool AllowAttach,
  Cuboidf[]? CollisionBoxes,
  FillerBehavior[]? Behaviors = null,
  string? PortFace = null,
  string? PortNetworkType = null
) {
  /// <summary>Face letters from "neswud", in the world frame, naming the faces other blocks may attach to,
  /// or null to let <see cref="AllowAttach"/> decide all six. Empty means no face attaches.</summary>
  public string? AttachFaces { get; init; }
}

/// <summary>
/// Helpers for the invisible mega-block footprint system. A mega-block occupies one grid cell but
/// renders across many; the surrounding cells are filled with <see cref="BlockStructureFiller"/>
/// placeholders that provide collision and reroute interaction/break/info to the principal.
/// </summary>
public static class StructureFillers {
  /// <summary>Asset code of the invisible filler block. Taken from the generated block table, not a literal.</summary>
  public static AssetLocation FillerCode { get; set; } =
    new(ExlibBlocks.Structurefiller.Code);

  // Keyed by the node's token, so an entry goes with the attributes it was read from.
  private static readonly ConditionalWeakTable<
    JToken,
    IReadOnlyList<FillerOffset>
  > Parsed = new();

  // Guards the "not registered" Error to log once per world.
  private static bool _missingFillerLogged;

  /// <summary>Re-arms the missing-filler Error; run when a world starts loading.</summary>
  internal static void ResetForWorld() => _missingFillerLogged = false;

  private static Block? ResolveFiller(IWorldAccessor world) {
    Block? filler = world.GetBlock(FillerCode);
    if (filler == null && !_missingFillerLogged) {
      _missingFillerLogged = true;
      world.Logger.Error(
        "[exlib] StructureFillers: filler block '{0}' is not registered; footprint fillers cannot be "
          + "placed or removed.",
        FillerCode
      );
    }
    return filler;
  }

  /// <summary>Parses a resolved <c>fillerOffsets</c> node into north-orientation filler cells.</summary>
  public static List<FillerOffset> ReadOffsets(JsonObject? offsetsNode) {
    var result = new List<FillerOffset>();
    if (offsetsNode == null || !offsetsNode.Exists)
      return result;

    foreach (var entry in offsetsNode.AsArray() ?? []) {
      result.Add(
        new FillerOffset(
          new Vec3i(entry["x"].AsInt(), entry["y"].AsInt(), entry["z"].AsInt()),
          entry["allowAttach"].AsBool(false),
          ReadBoxes(entry),
          ReadBehaviors(entry),
          entry["portFace"].AsString(),
          entry["portNetwork"].AsString(),
          CellBoxes.Read(entry)
        ) {
          AttachFaces = entry["attachFaces"].Exists
            ? entry["attachFaces"].AsString("")
            : null,
        }
      );
    }
    return result;
  }

  /// <summary>The cells of <paramref name="offsetsNode"/> as <see cref="ReadOffsets"/> gives them, parsed at
  /// the first call for its token; a later change inside that token is not seen.</summary>
  /// <param name="offsetsNode">A <c>fillerOffsets</c> node, or null.</param>
  /// <returns>A read-only list shared by every caller, whose offsets, boxes and behaviours are not to be
  /// written; empty for a null or missing node.</returns>
  internal static IReadOnlyList<FillerOffset> Offsets(JsonObject? offsetsNode) {
    if (offsetsNode?.Token is not { } token)
      return [];
    if (Parsed.TryGetValue(token, out IReadOnlyList<FillerOffset>? held))
      return held;
    return Parsed.GetValue(token, _ => ReadOffsets(offsetsNode).AsReadOnly());
  }

  /// <summary>Reads a cell's optional <c>behaviors</c> array. Returns null when the cell declares none.</summary>
  private static FillerBehavior[]? ReadBehaviors(JsonObject entry) {
    if (!entry["behaviors"].Exists)
      return null;
    var nodes = entry["behaviors"].AsArray();
    if (nodes == null || nodes.Length == 0)
      return null;

    var list = new List<FillerBehavior>(nodes.Length);
    foreach (var node in nodes) {
      string? code = node["code"].AsString();
      if (string.IsNullOrEmpty(code))
        continue;
      list.Add(
        new FillerBehavior(
          code,
          ParseFace(node["face"].AsString()),
          node["properties"].Exists ? node["properties"] : null
        )
      );
    }
    return list.Count > 0 ? [.. list] : null;
  }

  /// <summary>Resolves a face name ("north"/"n"...) to a <see cref="BlockFacing"/>, or null when absent.</summary>
  private static BlockFacing? ParseFace(string? face) =>
    string.IsNullOrEmpty(face)
      ? null
      : BlockFacing.FromCode(face) ?? BlockFacing.FromFirstLetter(face[0]);

  /// <summary>
  /// Reads a cell's optional partial-fill cuboids, north orientation: <c>collisionBoxes</c> (array)
  /// takes precedence (an empty array reads as an empty array: no collision), else a single
  /// <c>collisionBox</c>, else null (the full cube).
  /// </summary>
  internal static Cuboidf[]? ReadBoxes(JsonObject entry) =>
    ReadBoxes(entry, out _);

  /// <summary>As <see cref="ReadBoxes(JsonObject)"/>, also giving the <c>stage</c> and <c>until</c> span of
  /// each box, index for index; null when every box stands at every stage.</summary>
  internal static Cuboidf[]? ReadBoxes(JsonObject entry, out StageSpan[]? spans) {
    spans = null;
    if (entry["collisionBoxes"].Exists) {
      var nodes = entry["collisionBoxes"].AsArray();
      if (nodes == null)
        return null;
      if (nodes.Length == 0)
        return [];
      var boxes = new List<Cuboidf>(nodes.Length);
      var read = new List<StageSpan>(nodes.Length);
      foreach (var node in nodes)
        if (node.AsObject<Cuboidf>() is { } box) {
          boxes.Add(box);
          read.Add(CellBoxes.SpanOf(node));
        }
      spans = CellBoxes.Staged([.. read]);
      return boxes.Count > 0 ? [.. boxes] : null;
    }
    if (entry["collisionBox"].Exists) {
      if (entry["collisionBox"].AsObject<Cuboidf>() is not { } single)
        return null;
      spans = CellBoxes.Staged([CellBoxes.SpanOf(entry["collisionBox"])]);
      return [single];
    }
    return null;
  }

  /// <summary>Resolves the world footprint cells for a principal block at <paramref name="principalPos"/>.</summary>
  public static List<FillerCell> FootprintCells(
    IFillerHost principal,
    BlockPos principalPos,
    int angle
  ) {
    var cells = new List<FillerCell>();
    foreach (var off in Offsets(principal.FillerOffsets)) {
      Vec3i r = ExOrientation.RotateOffset(off.Offset, angle);
      // Boxes are declared in north orientation; RotateBoxes pivots on (0.5,0.5,0.5).
      Cuboidf[]? boxes =
        off.CollisionBoxes == null
          ? null
          : ExOrientation.RotateBoxes(
            Array.ConvertAll(off.CollisionBoxes, b => b.Clone()),
            angle
          );
      cells.Add(
        new FillerCell(
          principalPos.AddCopy(r.X, r.Y, r.Z),
          off.AllowAttach,
          boxes,
          RotateBehaviorFaces(off.Behaviors, angle),
          off.PortFace == null
            ? null
            : ExOrientation.RotateSideWord(off.PortFace, angle),
          off.PortNetworkType
        ) {
          AttachFaces =
            off.AttachFaces == null
              ? null
              : ExOrientation.RotateFaceLetters(off.AttachFaces, angle),
        }
      );
    }
    return cells;
  }

  /// <summary>The cells a megablock part covers, for drawing a missing part whole.</summary>
  /// <param name="part">The part's block; its filler offsets are read.</param>
  /// <param name="principalPos">World position of the part's principal cell.</param>
  /// <param name="angle">Turn in degrees (0, 90, 180 or 270) of the placed part.</param>
  /// <returns>The principal cell first, flagged, then every <see cref="FootprintCells"/> cell, all world
  /// positions; new lists and positions.</returns>
  internal static List<(BlockPos At, bool Principal)> PartCells(
    IFillerHost part,
    BlockPos principalPos,
    int angle
  ) {
    var cells = new List<(BlockPos At, bool Principal)>
    {
      (principalPos.Copy(), true),
    };
    foreach (FillerCell cell in FootprintCells(part, principalPos, angle))
      cells.Add((cell.Pos, false));
    return cells;
  }

  /// <summary>The cells of a megablock part tinted <paramref name="color"/>, as the build outline lists them.</summary>
  /// <param name="part">The part's block; its filler offsets are read.</param>
  /// <param name="principalPos">World position of the part's principal cell.</param>
  /// <param name="angle">Turn in degrees (0, 90, 180 or 270) of the placed part.</param>
  /// <param name="color">ARGB tint of every cell.</param>
  /// <returns>One entry per <see cref="PartCells"/> cell, the principal flagged; new positions.</returns>
  internal static List<(BlockPos At, int Color, bool Principal)> PartOutline(
    IFillerHost part,
    BlockPos principalPos,
    int angle,
    int color
  ) =>
    [
      .. PartCells(part, principalPos, angle)
        .Select(c => (c.At, color, c.Principal)),
    ];

  /// <summary>
  /// Rotates each declared behaviour's north-orientation connector face into the placed orientation.
  /// Returns the same array reference when there is nothing to rotate.
  /// </summary>
  private static FillerBehavior[]? RotateBehaviorFaces(
    FillerBehavior[]? behaviors,
    int angle
  ) {
    if (behaviors == null || behaviors.Length == 0)
      return behaviors;
    var rotated = new FillerBehavior[behaviors.Length];
    for (int i = 0; i < behaviors.Length; i++) {
      FillerBehavior b = behaviors[i];
      rotated[i] = b with {
        ConnectorFace =
          b.ConnectorFace == null
            ? null
            : ExOrientation.RotateFacing(b.ConnectorFace, angle),
        Properties =
          b.Properties == null ? null : new JsonObject(b.Properties.Token),
      };
    }
    return rotated;
  }

  /// <summary>True when every cell is free (air or replaceable) so fillers can be placed.</summary>
  public static bool CanPlace(
    IWorldAccessor world,
    IEnumerable<FillerCell> cells
  ) => ResolveFiller(world) != null && RefusingCells(world, cells).Count == 0;

  /// <summary>The positions among <paramref name="cells"/> that are neither air nor replaceable by the filler
  /// block, in the order of <paramref name="cells"/>; empty when every cell is free. Every position is returned
  /// when the filler block is not registered.</summary>
  /// <param name="world">The world whose blocks and filler registration are read.</param>
  /// <param name="cells">The footprint cells to test.</param>
  public static List<BlockPos> RefusingCells(
    IWorldAccessor world,
    IEnumerable<FillerCell> cells
  ) {
    Block? filler = ResolveFiller(world);
    List<BlockPos> refusing = [];
    foreach (var cell in cells) {
      Block existing = world.BlockAccessor.GetBlock(cell.Pos);
      if (
        filler == null
        || (existing.Id != 0 && !existing.IsReplacableBy(filler))
      )
        refusing.Add(cell.Pos);
    }
    return refusing;
  }

  /// <summary>The first of <paramref name="cells"/> whose collision boxes, as its filler stands once
  /// <paramref name="principal"/> is placed at <paramref name="principalPos"/>, an interactable entity
  /// intersects: the rule vanilla's <c>Block.CanPlaceBlock</c> refuses its own cell by with
  /// <c>entityintersecting</c>. A dropped item does not count.</summary>
  /// <param name="world">The world whose entities are read.</param>
  /// <param name="principal">The block being placed; its <c>fillerOffsets</c> rows give the boxes.</param>
  /// <param name="principalPos">Where the principal goes.</param>
  /// <param name="cells">The footprint cells the placement fills.</param>
  /// <returns>Null when no cell holds such an entity or the filler block is not registered.</returns>
  internal static BlockPos? EntityInTheWay(
    IWorldAccessor world,
    Block principal,
    BlockPos principalPos,
    IEnumerable<FillerCell> cells
  ) {
    Block? filler = ResolveFiller(world);
    if (filler == null)
      return null;
    foreach (FillerCell cell in cells) {
      Cuboidf[]? boxes =
        ControlBoxes.PlacingCollision(principal, principalPos, cell.Pos)
        ?? (
          cell.CollisionBoxes is { Length: > 0 } own
            ? own
            : filler.CollisionBoxes
        );
      if (
        boxes is { Length: > 0 }
        && world
          .GetIntersectingEntities(cell.Pos, boxes, e => e.IsInteractable)
          .Length > 0
      )
        return cell.Pos;
    }
    return null;
  }

  /// <summary>Places filler blocks at every cell and links each to the principal. Server-side only.</summary>
  public static void PlaceFillers(
    IWorldAccessor world,
    BlockPos principalPos,
    IEnumerable<FillerCell> cells
  ) {
    if (world.Side != EnumAppSide.Server)
      return;

    Block? filler = ResolveFiller(world);
    if (filler == null)
      return;

    foreach (var cell in cells) {
      world.BlockAccessor.SetBlock(filler.BlockId, cell.Pos);
      if (
        world.BlockAccessor.GetBlockEntity(cell.Pos)
        is BlockEntityStructureFiller be
      ) {
        be.Principal = principalPos.Copy();
        be.AllowAttach = cell.AllowAttach;
        be.AttachFaces = cell.AttachFaces;
        be.CollisionBoxes = cell.CollisionBoxes;
        be.PortFace = cell.PortFace;
        be.PortNetworkType = cell.PortNetworkType;
        // Recreates hosted behaviours now that the principal link is set.
        be.SetHostedBehaviors(cell.Behaviors);
        be.MarkDirty(true);
      }
    }
    CellSplitBlocks.Restand(world.BlockAccessor, principalPos);
  }

  /// <summary>Clears the structure's filler cells that are linked to <paramref name="principalPos"/>.</summary>
  public static void RemoveFillers(
    IWorldAccessor world,
    BlockPos principalPos,
    IEnumerable<FillerCell> cells
  ) {
    if (world.Side != EnumAppSide.Server)
      return;

    Block? filler = ResolveFiller(world);
    if (filler == null)
      return;

    foreach (var cell in cells) {
      if (world.BlockAccessor.GetBlock(cell.Pos).Id != filler.BlockId)
        continue;
      if (
        world.BlockAccessor.GetBlockEntity(cell.Pos)
          is BlockEntityStructureFiller be
        && be.Principal != null
        && be.Principal.Equals(principalPos)
      )
        world.BlockAccessor.SetBlock(0, cell.Pos);
    }
  }
}
