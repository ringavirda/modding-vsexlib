#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace ExpandedLib.Recording;

/// <summary>The recording player's health, food, temperature, game mode, position and look, and what changed in
/// them between two reads.</summary>
internal sealed class RecorderPlayer
{
  private const double HealthStep = 0.5;
  private const double SatietyStep = 10;
  private const double NutritionStep = 10;
  private const double BodyTempStep = 0.5;
  private const double MoveBlocks = 1;
  private const double TurnDegrees = 15;
  private const long MoveIntervalMs = 1000;

  private static readonly (
    string Field,
    string Tree,
    string Key,
    double Step
  )[] Scalars =
  [
    ("health", "health", "currenthealth", HealthStep),
    ("maxHealth", "health", "maxhealth", HealthStep),
    ("satiety", "hunger", "currentsaturation", SatietyStep),
    ("fruit", "hunger", "fruitLevel", NutritionStep),
    ("vegetable", "hunger", "vegetableLevel", NutritionStep),
    ("protein", "hunger", "proteinLevel", NutritionStep),
    ("grain", "hunger", "grainLevel", NutritionStep),
    ("dairy", "hunger", "dairyLevel", NutritionStep),
    ("bodyTemp", "bodyTemp", "bodytemp", BodyTempStep),
  ];

  private readonly Dictionary<string, double> reported = [];
  private string? gameMode;
  private double[]? moved;
  private double[]? looked;
  private long movedAtMs;

  /// <summary>Takes the state of <paramref name="player"/> as the one the next <see cref="Read"/> compares
  /// with.</summary>
  /// <param name="nowMs">The recording time, in milliseconds.</param>
  public RecorderPlayer(IServerPlayer player, long nowMs)
  {
    JObject state = State(player);
    foreach ((string field, _, _, _) in Scalars)
      if (state[field] is { } value)
        reported[field] = (double)value;
    gameMode = (string?)state["gameMode"];
    Remember(Position(player), Look(player), nowMs);
  }

  /// <summary>The state of <paramref name="player"/> now.</summary>
  /// <returns><c>health</c>, <c>maxHealth</c>, <c>satiety</c>, <c>fruit</c>, <c>vegetable</c>, <c>protein</c>,
  /// <c>grain</c>, <c>dairy</c> and <c>bodyTemp</c>, each absent when the entity has no such attribute;
  /// <c>gameMode</c>; <c>pos</c>, the world position as x, y, z in blocks; and <c>look</c>, the yaw and pitch in
  /// degrees.</returns>
  public static JObject State(IServerPlayer player)
  {
    EntityPlayer entity = player.Entity;
    var state = new JObject();
    foreach ((string field, string tree, string key, _) in Scalars)
      if (
        entity.WatchedAttributes.GetTreeAttribute(tree)?.TryGetFloat(key) is
        { } value
      )
        state[field] = Math.Round(value, 2);
    state["gameMode"] = player.WorldData.CurrentGameMode.ToString();
    state["pos"] = new JArray(Position(player).Select(Round));
    state["look"] = new JArray(Look(player).Select(Round));
    return state;
  }

  /// <summary>Compares the player with the last read.</summary>
  /// <param name="nowMs">The recording time, in milliseconds.</param>
  /// <returns>Null when nothing changed past its threshold; else only the fields that did, each at its current
  /// value: <c>health</c> and <c>maxHealth</c> by 0.5, <c>satiety</c> and the five nutrition values by 10,
  /// <c>bodyTemp</c> by 0.5, <c>gameMode</c> by any change, and <c>pos</c> with <c>look</c> together when the player
  /// moved over 1 block or turned over 15 degrees since the last entry that held them, and at least a second has
  /// passed since it. A field is compared with the value last written, so a slow change adds up.</returns>
  public JObject? Read(IServerPlayer player, long nowMs)
  {
    JObject now = State(player);
    var change = new JObject();
    foreach ((string field, _, _, double step) in Scalars)
    {
      if (now[field] is not { } token)
        continue;
      double value = (double)token;
      if (
        reported.TryGetValue(field, out double last)
        && Math.Abs(value - last) < step
      )
        continue;
      change[field] = value;
      reported[field] = value;
    }
    var mode = (string?)now["gameMode"];
    if (mode != gameMode)
    {
      change["gameMode"] = mode;
      gameMode = mode;
    }
    double[] pos = Position(player);
    double[] look = Look(player);
    if (nowMs - movedAtMs >= MoveIntervalMs && Moved(pos, look))
    {
      change["pos"] = now["pos"];
      change["look"] = now["look"];
      Remember(pos, look, nowMs);
    }
    return change.Count == 0 ? null : change;
  }

  private bool Moved(double[] pos, double[] look)
  {
    double dx = pos[0] - moved![0];
    double dy = pos[1] - moved[1];
    double dz = pos[2] - moved[2];
    if (dx * dx + dy * dy + dz * dz > MoveBlocks * MoveBlocks)
      return true;
    double yaw = Math.Abs(look[0] - looked![0]) % 360;
    return Math.Min(yaw, 360 - yaw) > TurnDegrees
      || Math.Abs(look[1] - looked[1]) > TurnDegrees;
  }

  private void Remember(double[] pos, double[] look, long nowMs)
  {
    moved = pos;
    looked = look;
    movedAtMs = nowMs;
  }

  private static double Round(double value) => Math.Round(value, 2);

  private static double[] Position(IServerPlayer player)
  {
    EntityPos pos = player.Entity.Pos;
    return [pos.X, pos.Y, pos.Z];
  }

  private static double[] Look(IServerPlayer player)
  {
    EntityPos pos = player.Entity.Pos;
    return [pos.Yaw * 180 / Math.PI, pos.Pitch * 180 / Math.PI];
  }
}
#endif
