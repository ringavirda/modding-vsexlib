using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.Assembling;

/// <summary>Carries hand assembly's fixes, take-offs, cap fits, keyings and fits onto placed blocks: the client sends an <c>AssemblyFix</c>, an <c>AssemblyTakeOff</c>, an <c>AssemblyCap</c>, an <c>AssemblyKey</c> or an <c>AssemblyFit</c> on the <c>exlib:assembly</c> channel and the server places or takes off the part, fits the cap, keys the joint, fits the item onto a placed block, or answers an <c>AssemblyResult</c>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class HandAssemblyModSystem : ModSystem {
  internal const string ChannelName = "exlib:assembly";

  private ICoreServerAPI? _sapi;
  private IServerNetworkChannel? _serverChannel;
  private readonly List<Func<string?>> _lines = [];

  /// <summary>Adds a source of the HUD line shown where hand assembly has none of its own.</summary>
  internal void AddLine(Func<string?> line) => _lines.Add(line);

  /// <summary>Removes a source <see cref="AddLine"/> added; does nothing for one never added.</summary>
  internal void RemoveLine(Func<string?> line) => _lines.Remove(line);

  /// <summary>The line of the first source, in the order added, that has one; null when none does.</summary>
  internal string? OtherLine() =>
    _lines.Select(line => line()).FirstOrDefault(text => text != null);

  /// <inheritdoc/>
  public override void StartClientSide(ICoreClientAPI api) {
    IClientNetworkChannel channel = api
      .Network.RegisterChannel(ChannelName)
      .RegisterMessageType<AssemblyFix>()
      .RegisterMessageType<AssemblyTakeOff>()
      .RegisterMessageType<AssemblyCap>()
      .RegisterMessageType<AssemblyKey>()
      .RegisterMessageType<AssemblyFit>()
      .RegisterMessageType<AssemblyResult>();
    var client = new HandAssemblyClient(api, channel, OtherLine);
    channel.SetMessageHandler<AssemblyResult>(client.ShowResult);
  }

  /// <inheritdoc/>
  public override void StartServerSide(ICoreServerAPI api) {
    _sapi = api;
    _serverChannel = api
      .Network.RegisterChannel(ChannelName)
      .RegisterMessageType<AssemblyFix>()
      .RegisterMessageType<AssemblyTakeOff>()
      .RegisterMessageType<AssemblyCap>()
      .RegisterMessageType<AssemblyKey>()
      .RegisterMessageType<AssemblyFit>()
      .RegisterMessageType<AssemblyResult>()
      .SetMessageHandler<AssemblyFix>(OnFix)
      .SetMessageHandler<AssemblyTakeOff>(OnTakeOff)
      .SetMessageHandler<AssemblyCap>(OnCap)
      .SetMessageHandler<AssemblyKey>(OnKey)
      .SetMessageHandler<AssemblyFit>(OnFit);
  }

  private void OnTakeOff(IServerPlayer player, AssemblyTakeOff take) {
    AssemblyResult? refusal = HandAssemblyServer.TakeOff(
      _sapi!.World,
      player,
      take
    );
    if (refusal != null)
      _serverChannel!.SendPacket(refusal, player);
  }

  private void OnCap(IServerPlayer player, AssemblyCap fit) {
    AssemblyResult? refusal = HandAssemblyServer.FitCap(
      _sapi!.World,
      player,
      fit
    );
    if (refusal != null)
      _serverChannel!.SendPacket(refusal, player);
  }

  private void OnKey(IServerPlayer player, AssemblyKey key) {
    AssemblyResult? refusal = HandAssemblyServer.Key(
      _sapi!.World,
      player,
      new BlockPos(key.X, key.Y, key.Z, player.Entity.Pos.Dimension),
      BlockFacing.ALLFACES[
        GameMath.Clamp(key.Face, 0, BlockFacing.ALLFACES.Length - 1)
      ]
    );
    if (refusal != null)
      _serverChannel!.SendPacket(refusal, player);
  }

  private void OnFit(IServerPlayer player, AssemblyFit fit) {
    AssemblyResult? refusal = HandAssemblyServer.Fit(_sapi!.World, player, fit);
    if (refusal != null)
      _serverChannel!.SendPacket(refusal, player);
  }

  private void OnFix(IServerPlayer player, AssemblyFix fix) {
    AssemblyResult? refusal = HandAssemblyServer.Fix(_sapi!.World, player, fix);
    if (refusal != null)
      _serverChannel!.SendPacket(refusal, player);
  }
}
