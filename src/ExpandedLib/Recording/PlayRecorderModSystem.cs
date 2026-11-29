using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ExpandedLib.Recording;

/// <summary>Records what players do and what the world answers, on the server and the client.</summary>
internal sealed class PlayRecorderModSystem : ModSystem {
  internal const string ChannelName = "exlibRecorder";
  private const int ListenerIntervalMs = 100;

  #region Server
  private ICoreServerAPI? _serverApi;
  private IServerNetworkChannel? _serverChannel;
  private readonly Dictionary<string, ServerRecording> _recordings = [];
  private long _listenerId;
  private bool _hooked;

  public override void StartServerSide(ICoreServerAPI api) {
    _serverApi = api;
    _serverChannel = api
      .Network.RegisterChannel(ChannelName)
      .RegisterMessageType<RecorderControlPacket>()
      .RegisterMessageType<RecorderEntryPacket>();
  }

  /// <summary>Whether <paramref name="player"/> has a server half running.</summary>
  internal bool IsRecording(IServerPlayer player) =>
    _recordings.ContainsKey(player.PlayerUID);

  /// <summary>Begins the server half for <paramref name="player"/> and sends the client its Start.</summary>
  /// <param name="choice"><c>all</c> or <c>touched</c>.</param>
  /// <returns>The recording's id.</returns>
  /// <exception cref="InvalidOperationException">The player already has a recording running.</exception>
  internal string Start(IServerPlayer player, string choice) {
    if (IsRecording(player))
      throw new InvalidOperationException(
        $"player '{player.PlayerUID}' is already recording"
      );
    var recording = new ServerRecording(
      _serverApi!,
      _serverChannel!,
      player,
      choice
    );
    _recordings[player.PlayerUID] = recording;
    Hook();
    recording.Start();
    return recording.Id;
  }

  /// <summary>Writes a mark in <paramref name="player"/>'s recording.</summary>
  /// <returns>The mark's number, from 1.</returns>
  /// <exception cref="InvalidOperationException">The player has no recording running.</exception>
  internal int Mark(IServerPlayer player, string note) =>
    Running(player).Mark(note);

  /// <summary>Sends the rest of <paramref name="player"/>'s recording and ends the server half.</summary>
  /// <exception cref="InvalidOperationException">The player has no recording running.</exception>
  internal void Stop(IServerPlayer player) {
    ServerRecording recording = Running(player);
    recording.Stop();
    Drop(player);
  }

  private ServerRecording Running(IServerPlayer player) =>
    _recordings.TryGetValue(player.PlayerUID, out ServerRecording? recording)
      ? recording
      : throw new InvalidOperationException(
        $"player '{player.PlayerUID}' is not recording"
      );

  private void Drop(IServerPlayer player) {
    _recordings.Remove(player.PlayerUID);
    if (_recordings.Count == 0)
      Unhook();
  }

  private void Hook() {
    if (_hooked)
      return;
    _hooked = true;
    IServerEventAPI events = _serverApi!.Event;
    events.DidPlaceBlock += OnPlaced;
    events.BreakBlock += OnBreaking;
    events.DidBreakBlock += OnBroken;
    events.DidUseBlock += OnUsed;
    events.HandInteract += OnHandInteract;
    events.AfterActiveSlotChanged += OnSlotChanged;
    events.PlayerDisconnect += OnDisconnect;
    _serverApi.Logger.EntryAdded += OnLogged;
    _listenerId = _serverApi.World.RegisterGameTickListener(
      OnRecorderTick,
      ListenerIntervalMs
    );
  }

  private void Unhook() {
    if (!_hooked)
      return;
    _hooked = false;
    IServerEventAPI events = _serverApi!.Event;
    events.DidPlaceBlock -= OnPlaced;
    events.BreakBlock -= OnBreaking;
    events.DidBreakBlock -= OnBroken;
    events.DidUseBlock -= OnUsed;
    events.HandInteract -= OnHandInteract;
    events.AfterActiveSlotChanged -= OnSlotChanged;
    events.PlayerDisconnect -= OnDisconnect;
    _serverApi.Logger.EntryAdded -= OnLogged;
    _serverApi.World.UnregisterGameTickListener(_listenerId);
    _listenerId = 0;
  }

  private ServerRecording? Of(IServerPlayer player) =>
    _recordings.GetValueOrDefault(player.PlayerUID);

  private void OnPlaced(
    IServerPlayer byPlayer,
    int oldBlockId,
    BlockSelection blockSel,
    ItemStack withItemStack
  ) => Of(byPlayer)?.Place(blockSel);

  private void OnBreaking(
    IServerPlayer byPlayer,
    BlockSelection blockSel,
    ref float dropQuantityMultiplier,
    ref EnumHandling handling
  ) => Of(byPlayer)?.BreakStart(blockSel);

  private void OnBroken(
    IServerPlayer byPlayer,
    int oldBlockId,
    BlockSelection blockSel
  ) => Of(byPlayer)?.BreakDone(oldBlockId, blockSel);

  private void OnUsed(IServerPlayer byPlayer, BlockSelection blockSel) =>
    Of(byPlayer)?.BlockUseStart(blockSel);

  private void OnHandInteract(
    IServerPlayer player,
    EnumHandInteractNw enumHandInteract,
    float secondsPassed,
    ref EnumHandling handling
  ) {
    ServerRecording? recording = Of(player);
    if (recording == null)
      return;
    switch (enumHandInteract) {
      case EnumHandInteractNw.StartHeldItemUse:
        recording.HeldUseStart();
        break;
      case EnumHandInteractNw.StopHeldItemUse:
      case EnumHandInteractNw.CancelHeldItemUse:
        recording.Close();
        break;
    }
  }

  private void OnSlotChanged(
    IServerPlayer player,
    ActiveSlotChangeEventArgs args
  ) => Of(player)?.Select(args.ToSlot);

  private void OnDisconnect(IServerPlayer player) {
    if (_recordings.ContainsKey(player.PlayerUID))
      Drop(player);
  }

  private void OnLogged(
    EnumLogType logType,
    string message,
    params object[] args
  ) {
    foreach (ServerRecording recording in _recordings.Values.ToList())
      recording.Log(logType, message, args);
  }

  private void OnRecorderTick(float dt) {
    foreach (ServerRecording recording in _recordings.Values.ToList()) {
      recording.AddTick(dt);
      if (recording.UseReleased)
        recording.Close();
    }
  }

  public override void Dispose() {
    if (_hooked)
      Unhook();
    _recordings.Clear();
  }
  #endregion
}
