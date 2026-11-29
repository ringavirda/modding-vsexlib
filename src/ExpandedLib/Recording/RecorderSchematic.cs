using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Recording;

/// <summary>The area around a recording's origin as it stood at start, held unpacked until the recording
/// stops.</summary>
internal sealed class RecorderSchematic {
  private readonly IServerWorldAccessor world;
  private readonly BlockSchematic schematic = new();
  private readonly BlockPos min;
  private readonly BlockPos maxExclusive;

  /// <summary>Reads the box from <paramref name="world"/>: x and z from -16 to +16 and y from -8 to +16
  /// around <paramref name="origin"/>.</summary>
  public RecorderSchematic(IServerWorldAccessor world, RecorderPos origin) {
    this.world = world;
    min = new BlockPos(origin.X - 16, origin.Y - 8, origin.Z - 16);
    maxExclusive = new BlockPos(origin.X + 17, origin.Y + 17, origin.Z + 17);
    schematic.AddArea(world, min, maxExclusive);
  }

  /// <summary>Whether <paramref name="pos"/> lies in the box.</summary>
  public bool Contains(RecorderPos pos) =>
    pos.X >= min.X
    && pos.X < maxExclusive.X
    && pos.Y >= min.Y
    && pos.Y < maxExclusive.Y
    && pos.Z >= min.Z
    && pos.Z < maxExclusive.Z;

  /// <summary>Reads the cell at <paramref name="pos"/> into the schematic when it lies outside the box; the
  /// cell is read as it stands now.</summary>
  public void Touch(RecorderPos pos) {
    if (Contains(pos))
      return;
    BlockPos original = schematic.OriginalPos;
    schematic.AddArea(
      world,
      new BlockPos(pos.X, pos.Y, pos.Z),
      new BlockPos(pos.X + 1, pos.Y + 1, pos.Z + 1)
    );
    schematic.OriginalPos = original;
  }

  /// <summary>Packs the schematic.</summary>
  /// <param name="touchedOnly">True to drop first every cell not in <paramref name="touched"/> and every
  /// entity.</param>
  /// <param name="touched">The absolute positions the recorded actions named.</param>
  /// <returns>The schematic as JSON.</returns>
  /// <exception cref="InvalidOperationException">The game refused to pack: a cell lies 1024 or more blocks from
  /// the box.</exception>
  public JObject Pack(bool touchedOnly, ISet<RecorderPos> touched) {
    if (touchedOnly) {
      Keep(schematic.BlocksUnpacked, touched);
      Keep(schematic.FluidsLayerUnpacked, touched);
      Keep(schematic.BlockEntitiesUnpacked, touched);
      Keep(schematic.DecorsUnpacked, touched);
      schematic.EntitiesUnpacked.Clear();
    }
    if (!schematic.Pack(world, min))
      throw new InvalidOperationException("the game refused to pack the area");
    return JObject.Parse(schematic.ToJson());
  }

  private static void Keep<T>(
    Dictionary<BlockPos, T> cells,
    ISet<RecorderPos> touched
  ) {
    foreach (BlockPos pos in cells.Keys.ToList())
      if (!touched.Contains(new RecorderPos(pos.X, pos.Y, pos.Z)))
        cells.Remove(pos);
  }
}
