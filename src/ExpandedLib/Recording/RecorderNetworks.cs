#if GAME_GE_1_22
using System;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Recording;

/// <summary>Reads the network state a block takes part in, for an action's result or a client copy.</summary>
internal static class RecorderNetworks
{
  /// <summary>The vanilla mechanical network of the block entity, on either side.</summary>
  /// <returns><c>{type: "mechanical", id, speed, torque, networkTorque, resistance, turnDir}</c>; null when
  /// <paramref name="be"/> is null, has no mechanical behaviour, or its behaviour has no network.</returns>
  public static JObject? Mechanical(BlockEntity? be)
  {
    BEBehaviorMPBase? behavior = be?.GetBehavior<BEBehaviorMPBase>();
    MechanicalNetwork? network = behavior?.Network;
    if (network == null)
      return null;
    return new JObject
    {
      ["type"] = "mechanical",
      ["id"] = network.networkId,
      ["speed"] = Math.Round(network.Speed, 3),
      ["torque"] = Math.Round(network.TotalAvailableTorque, 3),
      ["networkTorque"] = Math.Round(network.NetworkTorque, 3),
      ["resistance"] = Math.Round(network.NetworkResistance, 3),
      ["turnDir"] = network.TurnDir.ToString(),
    };
  }

  /// <summary>Every network the sessions report with a node at <paramref name="pos"/>, then the mechanical
  /// network of the block entity there. Server side: a session's graph can be empty on the client.</summary>
  /// <param name="api">The half's API; its block accessor reads the block entity.</param>
  /// <param name="pos">The cell.</param>
  /// <param name="sessions">The half's open sessions, asked in the order they opened.</param>
  /// <returns>One object per network; empty when the cell is on none.</returns>
  public static JArray At(
    ICoreAPI api,
    BlockPos pos,
    RecordingSessions sessions
  )
  {
    var result = new JArray();
    sessions.NetworksAt(pos, result);
    if (
      Mechanical(api.World.BlockAccessor.GetBlockEntity(pos)) is { } mechanical
    )
      result.Add(mechanical);
    return result;
  }
}
#endif
