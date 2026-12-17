#if GAME_GE_1_22
using System.ComponentModel;
using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.DevTools;

/// <summary>One provider's part in one recording half. Every member runs on the main thread. A member that throws
/// is logged once, the session is disposed and no member of it is called again for that half.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRecordingSession : IDisposable
{
  /// <summary>Called on each pass of the half's 100 ms listener while the recording is open, before the half
  /// writes its queued entries. Default: nothing.</summary>
  void Tick() { }

  /// <summary>Server half only, once per recorded action: appends a row per network of the provider's that has
  /// a node at <paramref name="pos"/> to the action result's <c>networks</c>. The vanilla mechanical row follows
  /// the providers' rows. Default: nothing.</summary>
  /// <param name="pos">The block position the action touched.</param>
  /// <param name="rows">The rows of the action's <c>networks</c>; the session only appends.</param>
  void NetworksAt(BlockPos pos, JArray rows) { }

  /// <summary>Server half, on the network pass (every tenth listener pass): adds the current reading of every
  /// network of the provider's with a node for which <paramref name="inBox"/> is true. The half writes a
  /// <c>networks</c> entry for the readings that moved. Default: nothing.</summary>
  /// <param name="inBox">True for a position inside the recorded box.</param>
  /// <param name="into">Cleared by the half before each call; the session only adds.</param>
  void RunsIn(
    System.Func<BlockPos, bool> inBox,
    ICollection<RecordedRunReading> into
  ) { }

  /// <summary>Server half only, at each placement: the cell a block stands in once placed, for a block that does
  /// not stand in the placing cell. Main thread.</summary>
  /// <param name="held">The block placed; null when the stack held none.</param>
  /// <param name="placing">The placing cell, already offset across the aimed face.</param>
  /// <returns>The cell to record; null to leave the placing one, the default. The first session to answer
  /// wins.</returns>
  BlockPos? LandedAt(Block? held, BlockPos placing) => null;

  /// <summary>Client half only, at each motion sample: the position whose block entity animates for a looked-at
  /// position, such as a structure's principal for one of its cells. Main thread.</summary>
  /// <param name="looked">The looked-at block position.</param>
  /// <returns>The position to sample; null to leave the looked-at one. The first session to answer wins.</returns>
  BlockPos? AnimatedAt(BlockPos looked) => null;

  /// <summary>Client half only, at each motion sample: adds the provider's pose of the block at
  /// <paramref name="pos"/> to <paramref name="into"/>, a property per part. Main thread. Default: nothing.</summary>
  /// <param name="pos">The sampled block position, as <see cref="AnimatedAt"/> gave it.</param>
  /// <param name="into">The sample's <c>pose</c>; the session only adds properties.</param>
  void PoseAt(BlockPos pos, JObject into) { }
}
#endif
