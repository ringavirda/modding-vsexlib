#if GAME_GE_1_22
using System;
using System.Linq;
using System.Reflection;
using ExpandedLib.Networks;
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

  /// <summary>Every exlib network with a node at <paramref name="pos"/>, then the mechanical network of the
  /// block entity there. Server side: the exlib graph is empty on the client.</summary>
  /// <returns>One object per network, <c>{type, id, state}</c> for an exlib network; empty when the cell is on
  /// none. A state that cannot be written holds <c>"stateError"</c> in place of <c>state</c>.</returns>
  public static JArray At(ICoreAPI api, BlockPos pos)
  {
    var result = new JArray();
    BlockNetworkModSystem? system =
      api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    if (system != null)
      foreach (
        BlockNetwork network in system.AllNetworks.Where(n =>
          n.Nodes.Contains(pos)
        )
      )
        result.Add(Describe(network));
    if (
      Mechanical(api.World.BlockAccessor.GetBlockEntity(pos)) is { } mechanical
    )
      result.Add(mechanical);
    return result;
  }

  private static JObject Describe(BlockNetwork network)
  {
    var entry = new JObject
    {
      ["type"] = network.NetworkType,
      ["id"] = network.Id.ToString("N"),
    };
    try
    {
      entry["state"] =
        network.State != null
          ? JToken.FromObject(network.State)
          : Scalars(network);
    }
    catch (Exception e)
    {
      entry["stateError"] = e.Message;
    }
    return entry;
  }

  private static JObject Scalars(BlockNetwork network)
  {
    var state = new JObject();
    foreach (
      PropertyInfo property in network
        .GetType()
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
    )
    {
      Type type = property.PropertyType;
      if (
        property.GetIndexParameters().Length > 0
        || !property.CanRead
        || !(type.IsPrimitive || type.IsEnum || type == typeof(string))
      )
        continue;
      object? value = property.GetValue(network);
      state[property.Name] =
        value == null ? JValue.CreateNull()
        : type.IsEnum ? value.ToString()
        : JToken.FromObject(value);
    }
    return state;
  }
}
#endif
