using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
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

  #endregion

  #region Client
  private ICoreClientAPI? _clientApi;
  private IClientNetworkChannel? _clientChannel;
  private ClientRecording? _clientRecording;
  private string? _folder;

  /// <summary>Where recordings are written; <c>PlayRecordings</c> in the game's data folder unless set.</summary>
  internal string Folder {
    get => _folder ??= Path.Combine(GamePaths.DataPath, "PlayRecordings");
    set => _folder = value;
  }

  /// <summary>Makes the screenshot source of a recording; replaced in tests.</summary>
  internal System.Func<ICoreClientAPI, IShotSource> ShotSource { get; set; } =
    capi => new ScreenShotSource(capi);

  /// <summary>Raised with the path of each file written.</summary>
  internal event Action<string>? FileWritten;

  /// <summary>Whether the client half is running.</summary>
  internal bool ClientRecordingActive => _clientRecording != null;

  /// <summary>Whether the running client half is fed by a server half.</summary>
  internal bool ClientRecordingHasServer =>
    _clientRecording?.WithServer == true;

  public override void StartClientSide(ICoreClientAPI api) {
    _clientApi = api;
    _clientChannel = api
      .Network.RegisterChannel(ChannelName)
      .RegisterMessageType<RecorderControlPacket>()
      .RegisterMessageType<RecorderEntryPacket>()
      .SetMessageHandler<RecorderControlPacket>(OnControl)
      .SetMessageHandler<RecorderEntryPacket>(OnEntry);
    api.Event.LeaveWorld += OnLeaveWorld;
  }

  /// <summary>Starts the client half.</summary>
  /// <param name="choice"><c>all</c> or <c>touched</c>.</param>
  /// <param name="withServer">Whether a server half feeds this recording; false records the client alone,
  /// with no server header or schematic.</param>
  /// <param name="recordingId">The id of the server half; ignored without a server half.</param>
  /// <param name="serverHeader">The header the server half sent at start; ignored without a server half.</param>
  /// <exception cref="InvalidOperationException">A client recording is already running.</exception>
  internal void Start(
    string choice,
    bool withServer,
    string recordingId = "",
    JObject? serverHeader = null
  ) {
    if (_clientRecording != null)
      throw new InvalidOperationException("the client is already recording");
    _clientRecording = new ClientRecording(
      _clientApi!,
      ShotSource(_clientApi!),
      choice,
      withServer ? recordingId : null,
      withServer ? serverHeader ?? [] : null
    );
  }

  /// <summary>Takes a screenshot and a copy of the selected block; with no server half also writes the
  /// mark entry.</summary>
  /// <returns>The mark's number, from 1.</returns>
  /// <exception cref="InvalidOperationException">The client is not recording.</exception>
  internal int Mark(string note) =>
    (
      _clientRecording
      ?? throw new InvalidOperationException("the client is not recording")
    ).Mark(note);

  /// <summary>Ends the client half and writes the file.</summary>
  /// <returns>The path of the zip.</returns>
  /// <exception cref="InvalidOperationException">The client is not recording.</exception>
  internal string Stop() => Finish("stop", null);

  private string Finish(string ended, string? serverSummaryJson) {
    ClientRecording recording =
      _clientRecording
      ?? throw new InvalidOperationException("the client is not recording");
    _clientRecording = null;
    string path = recording.Finish(Folder, ended, serverSummaryJson);
    FileWritten?.Invoke(path);
    return path;
  }

  private void OnControl(RecorderControlPacket packet) {
    switch (packet.Op) {
      case RecorderOp.Start:
        if (_clientRecording == null)
          Start(
            packet.Choice,
            true,
            packet.RecordingId,
            JObject.Parse(packet.HeaderJson)
          );
        break;
      case RecorderOp.Mark:
        _clientRecording?.Mark(packet.Note);
        break;
      case RecorderOp.Stop:
        if (_clientRecording?.RecordingId == packet.RecordingId)
          Finish("stop", packet.HeaderJson);
        break;
    }
  }

  private void OnEntry(RecorderEntryPacket packet) =>
    _clientRecording?.Add(packet);

  private void OnLeaveWorld() {
    if (_clientRecording == null)
      return;
    try {
      Finish("left", null);
    } catch (Exception e) {
      _clientApi!.Logger.Error("Play recording not written: {0}", e.Message);
    }
  }

  #endregion

  public override void Dispose() {
    if (_hooked)
      Unhook();
    _recordings.Clear();
    if (_clientApi != null)
      _clientApi.Event.LeaveWorld -= OnLeaveWorld;
    _clientRecording?.Dispose();
    _clientRecording = null;
  }
}
