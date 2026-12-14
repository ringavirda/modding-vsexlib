using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Blocks;
using ExpandedLib.Definitions;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Structures;

/// <summary>
/// One behaviour hosted by a footprint filler cell: a behaviour code plus an optional connector face and
/// a <see cref="Properties"/> config blob. Serialized as <c>{ code[, face][, properties] }</c> in a cell's
/// <c>behaviors</c> array.
/// </summary>
public readonly record struct FillerBehaviorSpec(
  string Code,
  string? Face = null,
  object? Properties = null
) {
  /// <summary>The same spec named by type, resolving <typeparamref name="T"/>'s registered key at compile time.</summary>
  public static FillerBehaviorSpec Of<T>(
    string? face = null,
    object? properties = null
  )
    where T : Vintagestory.API.Common.BlockEntityBehavior =>
    new(
      // The type's own assembly supplies the domain via [assembly: ExDomain].
      ExpandedLib.Registries.EntityRegistry.KeyFor(string.Empty, typeof(T)),
      face,
      properties
    );
}

/// <summary>
/// One north-orientation footprint cell for a mega-block: offset, attach flag, behaviours, optional port
/// and boxes in cell units 0..1. <see cref="CollisionBoxes"/> null is the full cube, empty none;
/// <see cref="SelectionBoxes"/> null is one box over collision and shut leaves, empty is unselectable.
/// </summary>
public readonly record struct FillerCellSpec(
  int X,
  int Y,
  int Z,
  bool AllowAttach = false,
  IReadOnlyList<FillerBehaviorSpec>? Behaviors = null,
  IReadOnlyList<Cuboidf>? CollisionBoxes = null,
  string? PortFace = null,
  string? PortNetworkType = null,
  IReadOnlyList<Cuboidf>? SelectionBoxes = null,
  IReadOnlyList<ControlBox>? Controls = null,
  IReadOnlyList<DoorLeaf>? Doors = null
) {
  /// <summary>Face letters from "neswud", in the north frame, naming the faces other blocks may attach to,
  /// or null to let <see cref="AllowAttach"/> decide all six. Empty means no face attaches; a set value
  /// wins over <see cref="AllowAttach"/> and <see cref="StructureFootprint.Validate"/> rejects the pair.</summary>
  public string? AttachFaces { get; init; }

  /// <summary>The stages each <see cref="CollisionBoxes"/> box stands at, index for index; null is every
  /// stage.</summary>
  public IReadOnlyList<StageSpan>? CollisionStages { get; init; }

  /// <summary>The stages each <see cref="SelectionBoxes"/> box stands at, index for index; null is every
  /// stage.</summary>
  public IReadOnlyList<StageSpan>? SelectionStages { get; init; }

  /// <summary>The pieces the cell carries over free cells, see <see cref="CellBoxes.Reaches"/>; null is
  /// none.</summary>
  public IReadOnlyList<CellReach>? Reaches { get; init; }

  /// <summary>The cell without selection boxes, controls or doors, as built before they existed.</summary>
  public FillerCellSpec(
    int x,
    int y,
    int z,
    bool allowAttach,
    IReadOnlyList<FillerBehaviorSpec>? behaviors,
    IReadOnlyList<Cuboidf>? collisionBoxes,
    string? portFace,
    string? portNetworkType
  )
    : this(
      x,
      y,
      z,
      allowAttach,
      behaviors,
      collisionBoxes,
      portFace,
      portNetworkType,
      null,
      null,
      null
    ) { }

  /// <summary>Deconstructs the eight members that existed before selection boxes, controls and doors.</summary>
  public void Deconstruct(
    out int x,
    out int y,
    out int z,
    out bool allowAttach,
    out IReadOnlyList<FillerBehaviorSpec>? behaviors,
    out IReadOnlyList<Cuboidf>? collisionBoxes,
    out string? portFace,
    out string? portNetworkType
  ) {
    x = X;
    y = Y;
    z = Z;
    allowAttach = AllowAttach;
    behaviors = Behaviors;
    collisionBoxes = CollisionBoxes;
    portFace = PortFace;
    portNetworkType = PortNetworkType;
  }
}

/// <summary>
/// The half-cell volumes a partially-filled footprint cell can take, named by the face the solid half sits
/// against: <c>Down</c> is a floor slab, <c>North</c> a slab against the north face.
/// </summary>
internal static class FillerSlab {
  /// <summary>The half of the cell against <paramref name="face"/>, as a single north-orientation cuboid.
  /// <see cref="StructureFillers.FootprintCells"/> rotates it into the placed orientation.</summary>
  public static Cuboidf Half(BlockFacing face) =>
    face.Index switch {
      BlockFacing.indexNORTH => new Cuboidf(0f, 0f, 0f, 1f, 1f, 0.5f),
      BlockFacing.indexSOUTH => new Cuboidf(0f, 0f, 0.5f, 1f, 1f, 1f),
      BlockFacing.indexEAST => new Cuboidf(0.5f, 0f, 0f, 1f, 1f, 1f),
      BlockFacing.indexWEST => new Cuboidf(0f, 0f, 0f, 0.5f, 1f, 1f),
      BlockFacing.indexUP => new Cuboidf(0f, 0.5f, 0f, 1f, 1f, 1f),
      _ => new Cuboidf(0f, 0f, 0f, 1f, 0.5f, 1f),
    };
}

/// <summary>
/// Computes mega-block footprints (the <c>fillerOffsets</c> tables) from a compact description. Generated
/// cells are validated by <see cref="Validate"/> at build time.
/// </summary>
public static class StructureFootprint {
  /// <summary>
  /// A rectangular floor footprint: <paramref name="depth"/> rows along +Z and <c>2*halfWidth + 1</c>
  /// columns along X, emitted centre-out per row. The principal origin is skipped; every flanking column
  /// opts into attachment.
  /// </summary>
  public static IReadOnlyList<FillerCellSpec> Rectangle(
    int halfWidth,
    int depth
  ) {
    if (halfWidth < 0)
      throw new ArgumentOutOfRangeException(nameof(halfWidth));
    if (depth < 1)
      throw new ArgumentOutOfRangeException(nameof(depth));

    var cells = new List<FillerCellSpec>();
    for (int z = 0; z < depth; z++)
      foreach (int x in ColumnsCentreOut(halfWidth)) {
        if (x == 0 && z == 0)
          continue; // the principal sits at the origin
        cells.Add(new FillerCellSpec(x, 0, z, AllowAttach: x != 0));
      }

    Validate(cells);
    return cells;
  }

  /// <summary>Builds a footprint from ASCII grids drawn as <c>Layer</c> (per Y), <c>Slice</c> (per X)
  /// or <c>Face</c> (per Z), each glyph registered on the builder as <c>Solid</c>, <c>Attach</c>,
  /// <c>Host</c>, <c>Slab</c> or <c>Port</c>. The principal origin is skipped if drawn.</summary>
  public static IReadOnlyList<FillerCellSpec> Layout(
    Action<FillerLayoutBuilder> configure
  ) {
    var builder = new FillerLayoutBuilder();
    configure(builder);
    return builder.Build();
  }

  /// <summary>
  /// The cells with the box members of <paramref name="table"/> set by offset: collision, selection,
  /// controls, doors and reaches are replaced by the table's, so a null collision is the full cube. Cells the table
  /// does not name are unchanged.
  /// </summary>
  /// <param name="cells">The result of <see cref="Layout"/>.</param>
  /// <param name="table">Boxes keyed by the north-frame offset (X, Y, Z) of a cell.</param>
  /// <exception cref="ArgumentException">An offset of <paramref name="table"/> that no cell has.</exception>
  public static IReadOnlyList<FillerCellSpec> WithBoxes(
    this IReadOnlyList<FillerCellSpec> cells,
    IReadOnlyDictionary<(int X, int Y, int Z), CellBoxes> table
  ) {
    var known = cells.Select(c => (c.X, c.Y, c.Z)).ToHashSet();
    foreach ((int X, int Y, int Z) at in table.Keys)
      if (!known.Contains(at))
        throw new ArgumentException(
          $"Boxes name the offset ({at.X},{at.Y},{at.Z}), which no footprint cell has."
        );

    var result = new List<FillerCellSpec>(cells.Count);
    foreach (FillerCellSpec cell in cells)
      result.Add(
        table.TryGetValue((cell.X, cell.Y, cell.Z), out CellBoxes? boxes)
          ? cell with {
            CollisionBoxes = boxes.Collision,
            SelectionBoxes = boxes.Selection,
            Controls = boxes.Controls,
            Doors = boxes.Doors,
            CollisionStages = boxes.CollisionStages,
            SelectionStages = boxes.SelectionStages,
            Reaches = boxes.Reaches,
          }
          : cell
      );
    return result;
  }

  /// <summary>
  /// The cells with <see cref="FillerCellSpec.AttachFaces"/> set from <paramref name="attaches"/> and
  /// <see cref="FillerCellSpec.AllowAttach"/> cleared; no true face gives "", not null. The predicate runs
  /// per cell and face in <see cref="BlockFacing.ALLFACES"/> order; the letters are stored in "neswud" order.
  /// </summary>
  /// <param name="cells">The result of <see cref="Layout"/>.</param>
  /// <param name="attaches">Whether a block may attach to the cell on the face, both in the north frame.</param>
  /// <exception cref="ArgumentNullException"><paramref name="cells"/> or <paramref name="attaches"/> is null.</exception>
  public static IReadOnlyList<FillerCellSpec> WithAttachFaces(
    this IReadOnlyList<FillerCellSpec> cells,
    Func<FillerCellSpec, BlockFacing, bool> attaches
  ) {
    ArgumentNullException.ThrowIfNull(cells);
    ArgumentNullException.ThrowIfNull(attaches);
    var result = new List<FillerCellSpec>(cells.Count);
    foreach (FillerCellSpec cell in cells) {
      var yes = new HashSet<char>();
      foreach (BlockFacing face in BlockFacing.ALLFACES)
        if (attaches(cell, face))
          yes.Add(face.Code[0]);
      result.Add(
        cell with {
          AllowAttach = false,
          AttachFaces = string.Concat(AttachLetters.Where(yes.Contains)),
        }
      );
    }
    return result;
  }

  private const string AttachLetters = "neswud";

  /// <summary>Column offsets from the centre out: <c>0, +1, -1, +2, -2, ...</c> up to <paramref name="halfWidth"/>.</summary>
  private static IEnumerable<int> ColumnsCentreOut(int halfWidth) {
    yield return 0;
    for (int k = 1; k <= halfWidth; k++) {
      yield return k;
      yield return -k;
    }
  }

  /// <summary>
  /// Validates a footprint: no cell at the principal origin, no two cells at one position, no control or
  /// door with an empty id, and <see cref="FillerCellSpec.AttachFaces"/> distinct letters of "neswud" never
  /// set with <see cref="FillerCellSpec.AllowAttach"/>. Throws <see cref="ArgumentException"/> on a violation.
  /// </summary>
  public static void Validate(IReadOnlyList<FillerCellSpec> cells) {
    var seen = new HashSet<(int, int, int)>();
    foreach (FillerCellSpec cell in cells) {
      if (cell.X == 0 && cell.Y == 0 && cell.Z == 0)
        throw new ArgumentException(
          "Filler footprint contains the principal origin (0,0,0); the principal already occupies it."
        );
      if (cell.Controls?.Any(c => string.IsNullOrEmpty(c.Id)) == true)
        throw new ArgumentException(
          $"Filler cell ({cell.X},{cell.Y},{cell.Z}) has a control with an empty id."
        );
      if (cell.Doors?.Any(d => string.IsNullOrEmpty(d.Control)) == true)
        throw new ArgumentException(
          $"Filler cell ({cell.X},{cell.Y},{cell.Z}) has a door with an empty control id."
        );
      if (cell.AttachFaces != null) {
        if (cell.AttachFaces.Any(c => !AttachLetters.Contains(c)))
          throw new ArgumentException(
            $"Filler cell ({cell.X},{cell.Y},{cell.Z}) has attach faces '{cell.AttachFaces}' outside \"neswud\"."
          );
        if (cell.AttachFaces.Distinct().Count() != cell.AttachFaces.Length)
          throw new ArgumentException(
            $"Filler cell ({cell.X},{cell.Y},{cell.Z}) repeats a letter in its attach faces '{cell.AttachFaces}'."
          );
        if (cell.AllowAttach)
          throw new ArgumentException(
            $"Filler cell ({cell.X},{cell.Y},{cell.Z}) sets both AllowAttach and AttachFaces; AttachFaces carries the all-faces case as well."
          );
      }
      if (!seen.Add((cell.X, cell.Y, cell.Z)))
        throw new ArgumentException(
          $"Filler footprint has a duplicate cell at ({cell.X},{cell.Y},{cell.Z})."
        );
    }
  }
}
