using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Structures;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Industry.Casting;

/// <summary>Finds the blocks on a sand station entity that cannot work, an unregistered station or no molten cell, and the fillings a station's block cannot draw or pour.</summary>
internal static class SandStationCheck {
  /// <summary>Judges every block whose entity class is <see cref="BlockEntitySandStation"/> or a subclass.</summary>
  /// <param name="blocks">The loaded blocks; those without a code are skipped.</param>
  /// <param name="classes">The class registry the entity and behaviour names resolve in.</param>
  /// <returns>One line per failing block, <c>&lt;code&gt;: &lt;reason&gt;</c>.</returns>
  public static IEnumerable<string> Run(
    IEnumerable<Block> blocks,
    IClassRegistryAPI classes
  ) {
    foreach (Block block in blocks) {
      if (
        block is not { Code: not null, EntityClass: { } key }
        || classes.GetBlockEntity(key) is not { } type
        || !typeof(BlockEntitySandStation).IsAssignableFrom(type)
      )
        continue;

      string? station = block.Attributes?["sandStation"]?[
        "station"
      ]?.AsString();
      if (station == null)
        yield return $"{block.Code}: it names no station in attributes.sandStation.station";
      else if (!CastingStationRegistry.Shared.TryGet(station, out _))
        yield return $"{block.Code}: station '{station}' is not registered";

      if (!HostsCell(block, classes))
        yield return $"{block.Code}: it declares no BEBehaviorMoltenCell";

      foreach (string line in LaunderFaceLines(block))
        yield return line;
    }
  }

  /// <summary>Judges the filling of every pattern entry, and its right twin, against the blocks that stand as its station: a block with <c>feedSides</c> needs the twin, the faces drawn need textures the block has, and the metal stands inside the block's cells as placed.</summary>
  /// <param name="blocks">The loaded blocks; those without a code are skipped.</param>
  /// <param name="classes">The class registry the entity names resolve in.</param>
  /// <param name="collectibles">The loaded collectibles; those that are no pattern are skipped, and so is a filling that is missing or cannot be read.</param>
  /// <returns>One line per fault, <c>&lt;file&gt;: &lt;reason&gt;</c>, naming the first block it shows at.</returns>
  public static IEnumerable<string> Fillings(
    IEnumerable<Block> blocks,
    IClassRegistryAPI classes,
    IEnumerable<CollectibleObject?> collectibles
  ) {
    var standing = blocks
      .Where(b =>
        b is { Code: not null, EntityClass: { } key }
        && classes.GetBlockEntity(key) is { } type
        && typeof(BlockEntitySandStation).IsAssignableFrom(type)
      )
      .ToLookup(
        b => b.Attributes?["sandStation"]?["station"]?.AsString() ?? "",
        StringComparer.OrdinalIgnoreCase
      );
    var entries = collectibles
      .Where(CastingPatterns.IsPattern)
      .SelectMany(c =>
        c!.Attributes[MoldSpec.AttributeKey]["stations"].AsArray() ?? []
      )
      .Select(s => (Size: s["size"].AsString(""), Shape: s["shape"].AsString("")))
      .Where(s => !string.IsNullOrWhiteSpace(s.Shape))
      .Distinct();
    foreach ((string size, string shape) in entries) {
      if (FillingShapes.For(shape, out _) is not { } filling)
        continue;
      FillingShape? twin = FillingShapes.For(
        FillingShapes.RightOf(shape),
        out string? unread
      );
      if (
        twin == null
        && unread == null
        && standing[size].FirstOrDefault(FeedsBothSides) is { } sided
      )
        yield return $"{filling.File}: {sided.Code} is fed from either side and '{FillingShapes.RightOf(shape)}' is missing";
      foreach (
        FillingShape drawn in new[] { filling, twin }.OfType<FillingShape>()
      ) {
        foreach ((string texture, string element) in drawn.Textures)
          if (
            standing[size].FirstOrDefault(b => !HasTexture(b, texture)) is
            { } bare
          )
            yield return $"{drawn.File}: element '{element}' takes the texture '{texture}', which {bare.Code} has not; it has {string.Join(", ", (bare.Textures?.Keys ?? []).Order().Select(k => $"'{k}'"))}";
        foreach ((string part, Cuboidf box) in MetalOf(drawn))
          if (
            standing[size].FirstOrDefault(b => !StandsInside(b, box)) is
            { } outside
          )
            yield return FormattableString.Invariant(
              $"{drawn.File}: {part} from {box.X1}, {box.Y1}, {box.Z1} to {box.X2}, {box.Y2}, {box.Z2} stands outside the cells of {outside.Code}"
            );
      }
    }
  }

  private static bool FeedsBothSides(Block block) =>
    block.Attributes?["sandStation"]?["feedSides"]?.AsBool() == true;

  // A block's "all" stands for every code it does not name.
  private static bool HasTexture(Block block, string code) =>
    block.Textures is { } textures
    && (textures.ContainsKey(code) || textures.ContainsKey("all"));

  private static IEnumerable<(string Part, Cuboidf Box)> MetalOf(
    FillingShape filling
  ) =>
    filling
      .Pieces.SelectMany((boxes, n) =>
        boxes.Select(b => ($"'{FillingShape.MetalGroup}/Piece{n + 1}'", b))
      )
      .Concat(
        filling.Feeds.SelectMany(f =>
          f.Boxes.Select(b =>
            ($"a {f.Kind} box of '{FillingShape.MetalGroup}'", b)
          )
        )
      );

  // The filling turns with the block's shape and the cells with its fillers, so both are compared as placed.
  private static bool StandsInside(Block block, Cuboidf box) {
    const float slack = 0.001f;
    var origin = new BlockPos(0, 0, 0, 0);
    var cells = (
      block is IFillerHost host
        ? StructureFillers
          .FootprintCells(host, origin, host.StructureAngle)
          .Select(c => (c.Pos.X, c.Pos.Y, c.Pos.Z))
        : []
    )
      .Append((0, 0, 0))
      .ToHashSet();
    Cuboidf placed = new Cuboidf(
      box.X1 / 16f,
      box.Y1 / 16f,
      box.Z1 / 16f,
      box.X2 / 16f,
      box.Y2 / 16f,
      box.Z2 / 16f
    ).RotatedCopy(
      0f,
      block.Shape?.rotateY ?? 0f,
      0f,
      new Vec3d(0.5, 0.5, 0.5)
    );
    for (int x = Low(placed.X1); x <= High(placed.X2); x++)
      for (int y = Low(placed.Y1); y <= High(placed.Y2); y++)
        for (int z = Low(placed.Z1); z <= High(placed.Z2); z++)
          if (!cells.Contains((x, y, z)))
            return false;
    return true;

    static int Low(float at) => (int)Math.Floor(at + slack);
    static int High(float at) => (int)Math.Ceiling(at - slack) - 1;
  }

  private static IEnumerable<string> LaunderFaceLines(Block block) {
    var footprint = (
      block is IFillerHost host
        ? StructureFillers.ReadOffsets(host.FillerOffsets).Select(o => o.Offset)
        : []
    )
      .Select(o => (o.X, o.Y, o.Z))
      .Append((0, 0, 0))
      .ToHashSet();
    var declared = new HashSet<(int, int, int, int)> { (0, 0, 0, 0) };
    foreach (
      JsonObject entry in block.Attributes?["sandStation"]?[
        "launderFaces"
      ]?.AsArray() ?? []
    ) {
      var cell = (entry["x"].AsInt(), entry["y"].AsInt(), entry["z"].AsInt());
      int turns = entry["turns"].AsInt() & 3;
      if (!footprint.Contains(cell))
        yield return $"{block.Code}: launder face at {cell} is not a cell of its footprint";
      // In the footprint's own frame the principal's face looks north.
      BlockFacing facing = Enumerable
        .Range(0, turns)
        .Aggregate(BlockFacing.NORTH, (f, _) => f.GetCW());
      if (
        footprint.Contains(
          (
            cell.Item1 + facing.Normali.X,
            cell.Item2 + facing.Normali.Y,
            cell.Item3 + facing.Normali.Z
          )
        )
      )
        yield return $"{block.Code}: launder face at {cell} faces into its own footprint";
      if (!declared.Add((cell.Item1, cell.Item2, cell.Item3, turns)))
        yield return $"{block.Code}: launder face at {cell} turned {turns} is declared twice";
    }
  }

  private static bool HostsCell(Block block, IClassRegistryAPI classes) =>
    (block.BlockEntityBehaviors ?? []).Any(b => IsCell(classes, b.Name))
    || (
      block is IFillerHost host
      && StructureFillers
        .ReadOffsets(host.FillerOffsets)
        .Any(o => (o.Behaviors ?? []).Any(b => IsCell(classes, b.Code)))
    );

  private static bool IsCell(IClassRegistryAPI classes, string name) =>
    classes.GetBlockEntityBehaviorClass(name) is { } type
    && typeof(BEBehaviorMoltenCell).IsAssignableFrom(type);
}
