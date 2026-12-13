using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ExpandedLib.Helpers;

/// <summary>Carries <see cref="ExNotice"/> lines from the server to a client and draws the client's.</summary>
internal sealed class ExNoticeModSystem : ModSystem {
  private const string ChannelName = "exlibNotice";

  private IServerNetworkChannel? _serverChannel;

  /// <summary>The line this client is showing.</summary>
  internal ExNoticeLine Line { get; } = new();

  public override void StartServerSide(ICoreServerAPI api) {
    _serverChannel = api
      .Network.RegisterChannel(ChannelName)
      .RegisterMessageType<ExNoticePacket>();
  }

  public override void StartClientSide(ICoreClientAPI api) {
    api.Network.RegisterChannel(ChannelName)
      .RegisterMessageType<ExNoticePacket>()
      .SetMessageHandler<ExNoticePacket>(p =>
        ExNotice.Show(api, p.Code, p.Text)
      );
    api.Event.InGameError += (sender, _, _) => {
      if (sender != this)
        Line.Clear();
    };
    api.Event.LevelFinalize += () => _ = new ExNoticeHud(api, Line);
  }

  internal void SendTo(IServerPlayer player, string code, string text) =>
    _serverChannel?.SendPacket(
      new ExNoticePacket { Code = code, Text = text },
      player
    );
}
