#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Config;
using ExpandedLib.DevTools;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Recording;

/// <summary>exlib's part of one recording half: the <c>config</c> entries of the values that change, the
/// <c>projection</c> entries of what the client draws, and the exlib networks of the server.</summary>
internal sealed class ExlibRecordingSession : IRecordingSession
{
  private readonly ICoreAPI api;
  private readonly IRecordingSink sink;
  private readonly Dictionary<IPlacingProjection, JObject> drawn = [];

  public ExlibRecordingSession(ICoreAPI api, IRecordingSink sink)
  {
    this.api = api;
    this.sink = sink;
    ExConfigChanges.Changed += OnConfig;
  }

  /// <summary>The side of the half this session records.</summary>
  public EnumAppSide Side => api.Side;

  public void Dispose()
  {
    ExConfigChanges.Changed -= OnConfig;
    drawn.Clear();
  }

  // May run on any thread.
  private void OnConfig(ExConfigChange change)
  {
    if (change.Side != api.Side)
      return;
    long started = Stopwatch.GetTimestamp();
    sink.Write(
      "config",
      new JObject
      {
        ["section"] = change.Section,
        ["key"] = change.Key,
        ["old"] = change.Old,
        ["new"] = change.New,
      },
      started
    );
  }

  public void Tick()
  {
    if (api is not ICoreClientAPI capi)
      return;
    IReadOnlyList<IPlacingProjection> projections = PlacingProjections.Of(capi);
    for (int i = 0; i < projections.Count; i++)
      ReadProjection(projections[i]);
  }

  // A source that changes which projection it shows gets the old one's gone entry first.
  private void ReadProjection(IPlacingProjection source)
  {
    long started = Stopwatch.GetTimestamp();
    JObject? now = source.Drawn();
    drawn.TryGetValue(source, out JObject? last);
    if (JToken.DeepEquals(now, last))
      return;
    if (
      last != null
      && !JToken.DeepEquals(now?["projection"], last["projection"])
    )
      sink.Write(
        "projection",
        new JObject
        {
          ["projection"] = last["projection"]!.DeepClone(),
          ["code"] = last["code"]!.DeepClone(),
          ["gone"] = true,
        },
        started
      );
    if (now == null)
    {
      drawn.Remove(source);
      return;
    }
    drawn[source] = now;
    sink.Write("projection", (JObject)now.DeepClone(), started);
  }

  public BlockPos? LandedAt(Block? held, BlockPos placing) =>
    IMegablockFootprint.Landed(api.World, held, placing);

  public BlockPos? AnimatedAt(BlockPos looked)
  {
    if (api is not ICoreClientAPI capi)
      return null;
    BlockPos principal = HandFitAim.PrincipalOf(
      capi.World.BlockAccessor,
      looked
    );
    return principal.Equals(looked) ? null : principal;
  }

  public void PoseAt(BlockPos pos, JObject into)
  {
    if (api is not ICoreClientAPI capi)
      return;
    IBlockAccessor blocks = capi.World.BlockAccessor;
    BlockEntity? entity = blocks.GetBlockEntity(pos);
    if (entity?.GetBehavior<BEBehaviorClipActions>() is { } actions)
    {
      var rows = new JArray();
      foreach (var (group, clip, pose, target, rate) in actions.Poses())
        rows.Add(
          new JObject
          {
            ["group"] = group,
            ["clip"] = clip,
            ["pose"] = pose,
            ["target"] = target,
            ["rate"] = rate,
          }
        );
      if (rows.Count > 0)
        into["clipActions"] = rows;
    }
    IReadOnlyList<BlockControl> controls = BlockControls.Of(
      blocks.GetBlock(pos)
    );
    if (controls.Count > 0)
    {
      var states = new JObject();
      foreach (BlockControl control in controls)
        states[control.Id] = ControlBoxes
          .StateOf(entity, control.Id)
          .ToString();
      into["controls"] = states;
    }
  }

  public void NetworksAt(BlockPos pos, JArray rows)
  {
    if (api.Side != EnumAppSide.Server)
      return;
    BlockNetworkModSystem? system =
      api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    if (system != null)
      foreach (
        BlockNetwork network in system.AllNetworks.Where(n =>
          n.Nodes.Contains(pos)
        )
      )
        rows.Add(Describe(network));
  }

  public void RunsIn(
    System.Func<BlockPos, bool> inBox,
    ICollection<RecordedRunReading> into
  )
  {
    BlockNetworkModSystem? system =
      api.ModLoader.GetModSystem<BlockNetworkModSystem>();
    if (system != null)
      foreach (BlockNetwork network in system.AllNetworks)
        if (network is IRecordedRun run && network.Nodes.Any(inBox))
          into.Add(
            new RecordedRunReading(
              network.Id.ToString("N"),
              network.NetworkType,
              run.SpeedRadS,
              run.TorqueNm
            )
          );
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
