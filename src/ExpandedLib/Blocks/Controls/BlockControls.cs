using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>One row of a block's <c>attributes.controls</c> table.</summary>
/// <param name="Id">The control id, non-empty, unique in the block.</param>
/// <param name="Kind">What the control is (door, instrument, valve, and so on), as the plan names it;
/// <c>part</c> is a fixed piece outlined on its own and hit as the body.</param>
/// <param name="AlsoIds">Ids a click on this control's box may also act as, in the order they are tried.</param>
/// <param name="Stage">The construction stage that builds the control's part; 0 when it stands from the
/// start. The control is hidden while the stage is above the completed one.</param>
/// <param name="Track">The box of a control that moves with the machine's pose, null for a control whose boxes are
/// fixed rows of its cells. A tracked control keeps no box in those rows; <see cref="ControlBoxes"/> composes it
/// from the principal's <see cref="IControlPose"/>. In a block's attributes the row's <c>track</c> key holds
/// <c>{"rest": box, "clips": {"clip": [{"frame": f, "box": box}]}}</c>, a box being <c>x1..z2</c> in voxels
/// of the north frame from the principal cell's min corner; no key reads as null.</param>
public sealed record BlockControl(
  string Id,
  string Kind,
  string[] AlsoIds,
  int Stage = 0,
  ControlTrack? Track = null
);

/// <summary>Reads a block's control table: the controls of its layout, or <c>attributes.controls</c> of a
/// block with none.</summary>
public static class BlockControls {
  private static readonly ConditionalWeakTable<
    Block,
    IReadOnlyList<BlockControl>
  > Tables = new();

  /// <summary>The controls of <paramref name="block"/> (<see cref="BlockLayouts.Controls"/>), read once per block;
  /// the list is shared and is not changed by callers. Empty when the block has no table.</summary>
  public static IReadOnlyList<BlockControl> Of(Block block) =>
    Tables.GetValue(block, BlockLayouts.Controls);

  internal const string PartKind = "part";

  internal static bool HasParts(Block block) =>
    Of(block).Any(c => c.Kind == PartKind);

  /// <summary>The row named <paramref name="id"/> in <paramref name="block"/>'s table, or null.</summary>
  public static BlockControl? Find(Block block, string id) =>
    Of(block).FirstOrDefault(c => c.Id == id);

  /// <summary>The rows of a <c>controls</c> node; empty for none.</summary>
  internal static IReadOnlyList<BlockControl> Parse(JsonObject? node) {
    if (node == null || !node.Exists)
      return [];
    var rows = new List<BlockControl>();
    foreach (JsonObject row in node.AsArray() ?? [])
      rows.Add(
        new BlockControl(
          row["id"].AsString() ?? "",
          row["kind"].AsString() ?? "",
          row["alsoIds"].AsArray<string>()?.OfType<string>().ToArray() ?? [],
          row["stage"].AsInt(0),
          ReadTrack(row["track"])
        )
      );
    return rows;
  }

  private static ControlTrack? ReadTrack(JsonObject node) {
    if (!node.Exists || node["rest"].AsObject<Cuboidf>() is not { } rest)
      return null;
    var clips = new Dictionary<string, ControlTrackKey[]>();
    JsonObject clipNode = node["clips"];
    if (clipNode.Exists && clipNode.Token is JObject clipRows)
      foreach (JProperty clip in clipRows.Properties())
        clips[clip.Name] = clipNode[clip.Name]
          .AsArray()
          .Select(k =>
            k["box"].AsObject<Cuboidf>() is { } box
              ? new ControlTrackKey(k["frame"].AsFloat(), box)
              : (ControlTrackKey?)null
          )
          .OfType<ControlTrackKey>()
          .ToArray();
    return new ControlTrack(rest, clips);
  }
}
