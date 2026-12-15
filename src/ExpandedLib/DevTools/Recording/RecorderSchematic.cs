#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.DevTools;

/// <summary>The area around a recording's origin as it stood at start, held unpacked while the recording
/// runs.</summary>
internal sealed class RecorderSchematic
{
  private readonly IServerWorldAccessor world;
  private readonly BlockSchematic schematic = new();
  private readonly BlockPos min;
  private readonly BlockPos maxExclusive;

  /// <summary>Reads the box from <paramref name="world"/>: x and z from -16 to +16 and y from -16 to +16
  /// around <paramref name="origin"/>.</summary>
  public RecorderSchematic(IServerWorldAccessor world, RecorderPos origin)
  {
    this.world = world;
    min = new BlockPos(origin.X - 16, origin.Y - 16, origin.Z - 16);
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
  public void Touch(RecorderPos pos)
  {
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

  /// <summary>Packs the schematic; what is held stays whole.</summary>
  /// <param name="touchedOnly">True to pack only the cells in <paramref name="touched"/>, with no
  /// entity.</param>
  /// <param name="touched">The absolute positions the recorded actions named.</param>
  /// <returns>The schematic as JSON.</returns>
  /// <exception cref="InvalidOperationException">The game refused to pack: a cell lies 1024 or more blocks from
  /// the box.</exception>
  public JObject Pack(bool touchedOnly, ISet<RecorderPos> touched)
  {
    BlockSchematic packed = touchedOnly ? Only(touched) : Whole();
    if (!packed.Pack(world, min))
      throw new InvalidOperationException("the game refused to pack the area");
    return JObject.Parse(packed.ToJson());
  }

  // BlockSchematic.Pack empties the unpacked collections it reads.
  private BlockSchematic Whole()
  {
    BlockSchematic whole = Empty();
    whole.BlocksUnpacked = new(schematic.BlocksUnpacked);
    whole.FluidsLayerUnpacked = new(schematic.FluidsLayerUnpacked);
    whole.BlockEntitiesUnpacked = new(schematic.BlockEntitiesUnpacked);
    whole.DecorsUnpacked = new(schematic.DecorsUnpacked);
    whole.EntitiesUnpacked = [.. schematic.EntitiesUnpacked];
    return whole;
  }

  private BlockSchematic Only(ISet<RecorderPos> touched)
  {
    BlockSchematic only = Empty();
    foreach (RecorderPos at in touched)
    {
      var key = new BlockPos(at.X, at.Y, at.Z);
      Copy(schematic.BlocksUnpacked, only.BlocksUnpacked, key);
      Copy(schematic.FluidsLayerUnpacked, only.FluidsLayerUnpacked, key);
      Copy(schematic.BlockEntitiesUnpacked, only.BlockEntitiesUnpacked, key);
      Copy(schematic.DecorsUnpacked, only.DecorsUnpacked, key);
    }
    return only;
  }

  private BlockSchematic Empty() =>
    new()
    {
      OriginalPos = schematic.OriginalPos,
      BlockCodes = new(schematic.BlockCodes),
      ItemCodes = new(schematic.ItemCodes),
    };

  private static void Copy<T>(
    Dictionary<BlockPos, T> from,
    Dictionary<BlockPos, T> to,
    BlockPos key
  )
  {
    if (from.TryGetValue(key, out T? value))
      to[key] = value;
  }
}
#endif
