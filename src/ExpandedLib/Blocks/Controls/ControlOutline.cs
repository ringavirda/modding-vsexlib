#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using ExpandedLib.Structures;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace ExpandedLib.Blocks;

/// <summary>Draws the selection outline of a control as a whole: every box that shares the hit box's id
/// across the principal's cell and its fillers, or the one box that was hit when it is a body box or a part's.
/// Available on 1.22 only.</summary>
public static class ControlOutline
{
  /// <summary>
  /// The boxes to outline for a hit on <paramref name="hitPos"/>: those with <paramref name="hitId"/> in the
  /// principal's cell and its linked fillers, or every id-less one when it is null, each offset from the hit cell.
  /// A control's boxes that meet face to face across cells, equal on the other two axes, come back as one.
  /// </summary>
  /// <param name="accessor">The accessor the selection boxes are read through.</param>
  /// <param name="hitPos">The cell the player's selection landed on: the principal or one of its fillers.</param>
  /// <param name="hitId">The selection's box id, null for a body hit.</param>
  /// <returns>Null when the principal's block has no <c>controls</c> table or is gone; the caller then draws
  /// the hit cell's own selection boxes. Otherwise the boxes, those of a control joined where they meet face
  /// to face across cells and those of the body left as they are.</returns>
  public static Cuboidf[]? Boxes(
    IBlockAccessor accessor,
    BlockPos hitPos,
    string? hitId
  )
  {
    BlockPos principalPos = accessor.GetBlockEntity(hitPos)
      is BlockEntityStructureFiller { Principal: { } linked }
      ? linked
      : hitPos;
    Block principal = accessor.GetBlock(principalPos);
    if (BlockControls.Of(principal).Count == 0)
      return null;

    var boxes = new List<Cuboidf>();
    AddCell(boxes, accessor, principalPos, hitPos, hitId);
    if (principal is IFillerHost host)
      foreach (
        FillerCell cell in StructureFillers.FootprintCells(
          host,
          principalPos,
          host.StructureAngle
        )
      )
        if (
          !cell.Pos.Equals(principalPos)
          && accessor.GetBlockEntity(cell.Pos)
            is BlockEntityStructureFiller { Principal: { } of }
          && of.Equals(principalPos)
        )
          AddCell(boxes, accessor, cell.Pos, hitPos, hitId);
    if (hitId != null)
      Merge(boxes);
    return [.. boxes];
  }

  /// <summary>
  /// The boxes to outline for a hit on box <paramref name="hitIndex"/> of <paramref name="hitPos"/>: those
  /// of <see cref="Boxes(IBlockAccessor, BlockPos, string?)"/> when <paramref name="hitId"/> names a control
  /// that is not a part, else that one box alone.
  /// </summary>
  /// <param name="accessor">The accessor the selection boxes are read through.</param>
  /// <param name="hitPos">The cell the player's selection landed on: the principal or one of its fillers.</param>
  /// <param name="hitId">The selection's box id, null for a body hit.</param>
  /// <param name="hitIndex">The selection's box index in the hit cell's selection boxes.</param>
  /// <returns>Null when the principal's block has no <c>controls</c> table or is gone, or the hit names
  /// no box of the hit cell; the caller then draws the hit cell's own selection boxes.</returns>
  public static Cuboidf[]? Boxes(
    IBlockAccessor accessor,
    BlockPos hitPos,
    string? hitId,
    int hitIndex
  )
  {
    BlockPos principalPos = accessor.GetBlockEntity(hitPos)
      is BlockEntityStructureFiller { Principal: { } linked }
      ? linked
      : hitPos;
    Block principal = accessor.GetBlock(principalPos);
    if (BlockControls.Of(principal).Count == 0)
      return null;
    if (
      hitId != null
      && BlockControls.Find(principal, hitId)?.Kind != BlockControls.PartKind
    )
      return Boxes(accessor, hitPos, hitId);
    Cuboidf[]? own = accessor
      .GetBlock(hitPos)
      .GetSelectionBoxes(accessor, hitPos);
    return own != null && hitIndex >= 0 && hitIndex < own.Length
      ? [own[hitIndex].Clone()]
      : null;
  }

  private static void Merge(List<Cuboidf> boxes)
  {
    bool merged = true;
    while (merged)
    {
      merged = false;
      for (int i = 0; i < boxes.Count && !merged; i++)
      for (int j = i + 1; j < boxes.Count && !merged; j++)
        if (Joined(boxes[i], boxes[j]) is { } one)
        {
          boxes[i] = one;
          boxes.RemoveAt(j);
          merged = true;
        }
    }
  }

  private static Cuboidf? Joined(Cuboidf a, Cuboidf b)
  {
    const float Tolerance = 1e-4f;
    bool[] same =
    [
      Near(a.X1, b.X1) && Near(a.X2, b.X2),
      Near(a.Y1, b.Y1) && Near(a.Y2, b.Y2),
      Near(a.Z1, b.Z1) && Near(a.Z2, b.Z2),
    ];
    bool[] touch =
    [
      Near(a.X2, b.X1) || Near(b.X2, a.X1),
      Near(a.Y2, b.Y1) || Near(b.Y2, a.Y1),
      Near(a.Z2, b.Z1) || Near(b.Z2, a.Z1),
    ];
    for (int axis = 0; axis < 3; axis++)
      if (touch[axis] && same[(axis + 1) % 3] && same[(axis + 2) % 3])
        return new Cuboidf(
          Math.Min(a.X1, b.X1),
          Math.Min(a.Y1, b.Y1),
          Math.Min(a.Z1, b.Z1),
          Math.Max(a.X2, b.X2),
          Math.Max(a.Y2, b.Y2),
          Math.Max(a.Z2, b.Z2)
        );
    return null;

    static bool Near(float x, float y) => Math.Abs(x - y) <= Tolerance;
  }

  private static void AddCell(
    List<Cuboidf> into,
    IBlockAccessor accessor,
    BlockPos cell,
    BlockPos hitPos,
    string? hitId
  )
  {
    Cuboidf[]? boxes = accessor
      .GetBlock(cell)
      .GetSelectionBoxes(accessor, cell);
    foreach (Cuboidf box in boxes ?? [])
    {
      string? id = (box as CuboidfWithId)?.Id;
      if (id == hitId)
        into.Add(
          box.Clone()
            .Translate(cell.X - hitPos.X, cell.Y - hitPos.Y, cell.Z - hitPos.Z)
        );
    }
  }

  /// <summary>The cell the game draws <paramref name="sel"/> at: its position, moved onto the opposite face
  /// when the selection carries the offset a placement leaves behind.</summary>
  internal static BlockPos SelectedPos(BlockSelection sel) =>
    sel.DidOffset ? sel.Position.AddCopy(sel.Face.Opposite) : sel.Position;

  /// <summary>
  /// Draws the outline of <paramref name="sel"/> through <paramref name="render"/> in vanilla's width and in
  /// <paramref name="block"/>'s selection colour: <see cref="Boxes(IBlockAccessor, BlockPos, string?, int)"/>
  /// when it answers, else the hit cell's own boxes. Draws nothing off the client.
  /// </summary>
  /// <param name="block">The block at the selection, whose <c>RenderSelectionBoxes</c> is calling.</param>
  /// <param name="api">The calling side's api.</param>
  /// <param name="sel">The player's selection; boxes are drawn relative to its position.</param>
  /// <param name="render">The game's box renderer.</param>
  public static void Render(
    Block block,
    ICoreAPI api,
    BlockSelection sel,
    RenderBoxDelegate render
  )
  {
    if (api.Side != EnumAppSide.Client || api is not ICoreClientAPI client)
      return;
    IBlockAccessor accessor = api.World.BlockAccessor;
    BlockPos pos = SelectedPos(sel);
    float width = 1.6f * ClientSettings.Wireframethickness;
    Vec4f color = block.GetSelectionColor(client, pos);

    Cuboidf[]? boxes = Boxes(
      accessor,
      pos,
      sel.SelectionBoxId,
      sel.SelectionBoxIndex
    );
    if (boxes != null)
    {
      foreach (Cuboidf box in boxes)
        render(box, width, color);
      return;
    }

    Cuboidf[] own = block.GetSelectionBoxes(accessor, pos);
    bool partial = block.DoPartialSelection(api.World, pos);
    for (int i = 0; i < own.Length; i++)
    {
      if (partial)
        i = sel.SelectionBoxIndex;
      if (own.Length <= i)
        break;
      if (own[i].GetType().Name != "DecorSelectionBox")
        render(own[i], width, color);
      if (partial)
        break;
    }
  }
}
#endif
