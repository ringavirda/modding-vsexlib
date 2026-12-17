#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.DevTools;

/// <summary>Records what players do and what the world answers, on the server and the client.</summary>
internal sealed class PlayRecorderModSystem : ModSystem
{
  internal const string ChannelName = "exlibRecorder";
  private const int ListenerIntervalMs = 100;

  /// <summary>Whether the server lets players record; read on each <c>/exmod record start</c>. True until the host
  /// sets it.</summary>
  internal static Func<bool> Allowed { get; set; } = static () => true;

  /// <summary>Where recordings read the garbage collector; replaced in tests.</summary>
  internal IGcSource GcSource { get; set; } = new RuntimeGcSource();

  #region Server
  private ICoreServerAPI? _serverApi;
  private IServerNetworkChannel? _serverChannel;
  private readonly Dictionary<string, ServerRecording> _recordings = [];
  private readonly object _recordingsGate = new();
  private long _listenerId;
  private bool _hooked;

  public override void StartServerSide(ICoreServerAPI api)
  {
    DevToolsCommands.Attach(
      api,
      root => RecordSubCommand.Build(api, this, root)
    );
    _serverApi = api;
    _serverChannel = api
      .Network.RegisterChannel(ChannelName)
      .RegisterMessageType<RecorderControlPacket>()
      .RegisterMessageType<RecorderEntryPacket>()
      .SetMessageHandler<RecorderControlPacket>(OnClientControl);
  }

  /// <summary>Whether <paramref name="player"/> has a server half running.</summary>
  internal bool IsRecording(IServerPlayer player) =>
    _recordings.ContainsKey(player.PlayerUID);

  /// <summary>Begins the server half for <paramref name="player"/> and sends the client its Start.</summary>
  /// <param name="choice"><c>all</c> or <c>touched</c>.</param>
  /// <param name="result">The recording's id; on failure, the message of what threw.</param>
  /// <returns>False when starting threw: the error is logged and nothing of the recording is left running.</returns>
  /// <exception cref="InvalidOperationException">The player already has a recording running.</exception>
  internal bool TryStart(IServerPlayer player, string choice, out string result)
  {
    if (IsRecording(player))
      throw new InvalidOperationException(
        $"player '{player.PlayerUID}' is already recording"
      );
    try
    {
      var recording = new ServerRecording(
        _serverApi!,
        _serverChannel!,
        player,
        choice,
        GcSource
      );
      recording.Ended += () => Drop(player);
      lock (_recordingsGate)
        _recordings[player.PlayerUID] = recording;
      Hook();
      recording.Start();
      result = recording.Id;
      return true;
    }
    catch (Exception e)
    {
      Drop(player);
      _serverApi!.Logger.Error(
        "Play recording server half failed: {0}",
        e.Message
      );
      result = e.Message;
      return false;
    }
  }

  /// <summary>Begins the server half like <see cref="TryStart"/>.</summary>
  /// <returns>The recording's id.</returns>
  /// <exception cref="InvalidOperationException">The player already has a recording running, or starting
  /// threw.</exception>
  internal string Start(IServerPlayer player, string choice) =>
    TryStart(player, choice, out string result)
      ? result
      : throw new InvalidOperationException(result);

  /// <summary>Writes a mark in <paramref name="player"/>'s recording.</summary>
  /// <returns>The mark's number, from 1.</returns>
  /// <exception cref="InvalidOperationException">The player has no recording running.</exception>
  internal int Mark(IServerPlayer player, string note) =>
    Running(player).Mark(note);

  /// <summary>Sends the rest of <paramref name="player"/>'s recording and ends the server half.</summary>
  /// <returns>Null; or the message of what threw, which is logged, the server half ending all the same.</returns>
  /// <exception cref="InvalidOperationException">The player has no recording running.</exception>
  internal string? Stop(IServerPlayer player)
  {
    ServerRecording recording = Running(player);
    try
    {
      recording.Stop();
      return null;
    }
    catch (Exception e)
    {
      _serverApi!.Logger.Error(
        "Play recording server half failed: {0}",
        e.Message
      );
      return e.Message;
    }
    finally
    {
      Drop(player);
    }
  }

  /// <summary>Takes a server command <paramref name="player"/> is about to run.</summary>
  /// <returns>What to call with each result the command gives, which writes its <c>command</c> entry; null when the
  /// player is not recording or the command is the recorder's own.</returns>
  internal Action<TextCommandResult>? ServerCommand(
    IServerPlayer player,
    string name,
    string args
  )
  {
    if (Of(player) is not { } recording || RecorderCommands.IsOwn(name, args))
      return null;
    long t = recording.Now;
    string text = RecorderCommands.Text('/', name, args);
    return result =>
    {
      if (Of(player) != recording)
        return;
      recording.Command(
        t,
        new JObject
        {
          ["side"] = "server",
          ["text"] = text,
          ["status"] = result.Status.ToString(),
          ["reply"] = RecorderCommands.ServerReply(
            result,
            name,
            player.LanguageCode
          ),
        }
      );
    };
  }

  /// <summary>Writes a hand-assembly gesture in <paramref name="player"/>'s recording; nothing when the player is not recording.</summary>
  internal void Assembled(
    IServerPlayer player,
    string gesture,
    BlockPos cell,
    string? code,
    string result
  ) => Of(player)?.Assembled(gesture, cell, code, result);

  private ServerRecording Running(IServerPlayer player) =>
    _recordings.TryGetValue(player.PlayerUID, out ServerRecording? recording)
      ? recording
      : throw new InvalidOperationException(
        $"player '{player.PlayerUID}' is not recording"
      );

  private void Drop(IServerPlayer player)
  {
    bool last;
    lock (_recordingsGate)
    {
      if (_recordings.Remove(player.PlayerUID, out ServerRecording? dropped))
        dropped.Detach();
      last = _recordings.Count == 0;
    }
    if (last)
      Unhook();
  }

  private ServerRecording[] Snapshot()
  {
    lock (_recordingsGate)
      return [.. _recordings.Values];
  }

  private void Hook()
  {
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
    events.ChunkDirty += OnChunkDirty;
    events.OnEntitySpawn += OnEntitySpawned;
    events.OnEntityDespawn += OnEntityDespawned;
    events.RegisterEventBusListener(OnBus);
    _serverApi.Logger.EntryAdded += OnLogged;
    _listenerId = _serverApi.World.RegisterGameTickListener(
      OnRecorderTick,
      ListenerIntervalMs
    );
  }

  private void Unhook()
  {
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
    events.ChunkDirty -= OnChunkDirty;
    events.OnEntitySpawn -= OnEntitySpawned;
    events.OnEntityDespawn -= OnEntityDespawned;
    events.UnregisterEventBusListener(OnBus);
    _serverApi.Logger.EntryAdded -= OnLogged;
    _serverApi.World.UnregisterGameTickListener(_listenerId);
    _listenerId = 0;
  }

  private void OnChunkDirty(
    Vec3i chunk,
    IWorldChunk _,
    EnumChunkDirtyReason reason
  )
  {
    lock (_recordingsGate)
      foreach (ServerRecording recording in _recordings.Values)
        recording.ChunkChanged(chunk, reason);
  }

  private void OnEntitySpawned(Entity entity)
  {
    lock (_recordingsGate)
      foreach (ServerRecording recording in _recordings.Values)
        recording.EntitySpawned(entity);
  }

  private void OnEntityDespawned(Entity entity, EntityDespawnData data)
  {
    lock (_recordingsGate)
      foreach (ServerRecording recording in _recordings.Values)
        recording.EntityDespawned(entity, data.Reason);
  }

  private ServerRecording? Of(IServerPlayer player) =>
    _recordings.GetValueOrDefault(player.PlayerUID);

  private void OnPlaced(
    IServerPlayer byPlayer,
    int oldBlockId,
    BlockSelection blockSel,
    ItemStack withItemStack
  ) => Of(byPlayer)?.Place(blockSel, withItemStack?.Block);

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
  )
  {
    ServerRecording? recording = Of(player);
    if (recording == null)
      return;
    switch (enumHandInteract)
    {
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

  private void OnDisconnect(IServerPlayer player)
  {
    if (_recordings.ContainsKey(player.PlayerUID))
      Drop(player);
  }

  private void OnLogged(
    EnumLogType logType,
    string message,
    params object[] args
  )
  {
    try
    {
      foreach (ServerRecording recording in Snapshot())
        recording.Log(logType, message, args);
    }
    catch (Exception) { }
  }

  private void OnClientControl(
    IServerPlayer player,
    RecorderControlPacket packet
  )
  {
    if (
      packet.Op != RecorderOp.Refuse
      || Of(player) is not { } recording
      || recording.Id != packet.RecordingId
    )
      return;
    Drop(player);
    player.SendMessage(
      GlobalConstants.GeneralChatGroup,
      Lang.GetL(player.LanguageCode, RecorderLang.CommandRecordOtherClient),
      EnumChatType.Notification
    );
  }

  /// <summary>Hands the recording of the player who wears or breaks the tool in <paramref name="slot"/> the note;
  /// ignored when that player is not recording.</summary>
  internal void Tooled(Entity byEntity, ItemSlot slot, bool broken) =>
    Recording(byEntity.EntityId)?.Tooled(slot, broken);

  private ServerRecording? Recording(long entityId) =>
    Snapshot().FirstOrDefault(r => r.Player.Entity.EntityId == entityId);

  private void OnBus(
    string eventName,
    ref EnumHandling handling,
    IAttribute data
  )
  {
    if (
      eventName is not ("onitemcollected" or "onitemcrafted")
      || data is not ITreeAttribute tree
      || tree.GetItemstack("itemstack") is not { } stack
      || Recording(tree.GetLong("byentityid")) is not { } recording
    )
      return;
    if (stack.Collectible == null)
      stack.ResolveBlockOrItem(_serverApi!.World);
    if (eventName == "onitemcollected")
      recording.Collected(stack);
    else
      recording.Crafted(stack);
  }

  private void OnRecorderTick(float dt)
  {
    foreach (ServerRecording recording in Snapshot())
    {
      recording.AddTick(dt);
      recording.ReadChanges();
      recording.ReadWorld(dt);
      recording.ReadPlayer();
      recording.ReadInventory();
      recording.Tick();
      recording.Drain();
      if (recording.EndQueuedCrash())
        continue;
      if (recording.UseReleased)
        recording.Close();
      recording.SendStaleSchematic();
    }
  }

  #endregion

  #region Client
  private ICoreClientAPI? _clientApi;
  private IClientNetworkChannel? _clientChannel;
  private ClientRecording? _clientRecording;

  // A client half that wrote its zip in a crash, its hooks still in place; the crashing thread may not take them off.
  private ClientRecording? _crashedRecording;
  private string? _folder;

  /// <summary>Where recordings are written; <c>PlayRecordings</c> in the game's data folder unless set.</summary>
  internal string Folder
  {
    get => _folder ??= Path.Combine(GamePaths.DataPath, "PlayRecordings");
    set => _folder = value;
  }

  /// <summary>Makes the screenshot source of a recording; replaced in tests.</summary>
  internal System.Func<ICoreClientAPI, IShotSource> ShotSource { get; set; } =
    capi => new ScreenShotSource(capi);

  /// <summary>Raised with the path of each file written, on the thread that wrote it: a task after a stop,
  /// the main thread after leaving the world, the crashing thread after a crash.</summary>
  internal event Action<string>? FileWritten;

  /// <summary>Whether the client half is running.</summary>
  internal bool ClientRecordingActive => _clientRecording != null;

  /// <summary>The running client half; null when none.</summary>
  internal ClientRecording? ClientHalf => _clientRecording;

  /// <summary>Whether the running client half is fed by a server half.</summary>
  internal bool ClientRecordingHasServer =>
    _clientRecording?.WithServer == true;

  public override void StartClientSide(ICoreClientAPI api)
  {
    DevToolsCommands.Attach(
      api,
      root => RecordClientSubCommand.Build(api, this, root)
    );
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
  )
  {
    if (_clientRecording != null)
      throw new InvalidOperationException("the client is already recording");
    DisposeCrashed();
    _clientRecording = new ClientRecording(
      _clientApi!,
      ShotSource(_clientApi!),
      Folder,
      choice,
      withServer ? recordingId : null,
      withServer ? serverHeader ?? [] : null,
      GcSource
    );
    ClientRecording started = _clientRecording;
    started.Failed += Fail;
    started.CrashWritten += path =>
    {
      _crashedRecording = started;
      if (_clientRecording == started)
        _clientRecording = null;
      FileWritten?.Invoke(path);
    };
  }

  private void DisposeCrashed()
  {
    _crashedRecording?.Dispose();
    _crashedRecording = null;
  }

  /// <summary>Takes a client command the player is about to run.</summary>
  /// <returns>What to call with each result the command gives, which writes its <c>command</c> entry; null when the
  /// client is not recording or the command is the recorder's own.</returns>
  internal Action<TextCommandResult>? ClientCommand(string name, string args)
  {
    if (
      _clientRecording is not { } recording
      || RecorderCommands.IsOwn(name, args)
    )
      return null;
    long t = recording.Now;
    string text = RecorderCommands.Text('.', name, args);
    return result =>
    {
      if (_clientRecording != recording)
        return;
      recording.Command(
        t,
        new JObject
        {
          ["side"] = "client",
          ["text"] = text,
          ["status"] = result.Status.ToString(),
          ["reply"] = RecorderCommands.ClientReply(result),
        }
      );
    };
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

  /// <summary>Ends the client half. The zip is written on a task; <see cref="FileWritten"/> is raised on that
  /// task when it is done, and a failed write is logged and raises nothing.</summary>
  /// <exception cref="InvalidOperationException">The client is not recording.</exception>
  internal void Stop() => Finish("stop", null, false);

  private void Finish(string ended, string? serverSummaryJson, bool wait)
  {
    ClientRecording recording =
      _clientRecording
      ?? throw new InvalidOperationException("the client is not recording");
    Func<string> write;
    try
    {
      write = recording.Finish(ended, serverSummaryJson);
    }
    finally
    {
      _clientRecording = null;
      recording.Dispose();
    }
    ICoreClientAPI capi = _clientApi!;
    void Run()
    {
      string path;
      try
      {
        path = write();
      }
      catch (Exception e)
      {
        capi.Logger.Error("Play recording not written: {0}", e.Message);
        return;
      }
      FileWritten?.Invoke(path);
    }
    if (wait)
      Run();
    else
      Background(Run);
  }

  /// <summary>Runs the zip write; a task by default, replaced in tests.</summary>
  internal Action<Action> Background { get; set; } =
    work => System.Threading.Tasks.Task.Run(work);

  private void Fail(Exception e)
  {
    ClientRecording? recording = _clientRecording;
    _clientRecording = null;
    recording?.Dispose();
    _clientApi!.Logger.Error("Play recording failed: {0}", e.Message);
  }

  private void OnControl(RecorderControlPacket packet)
  {
    try
    {
      switch (packet.Op)
      {
        case RecorderOp.Start:
          if (_clientRecording == null)
            Start(
              packet.Choice,
              true,
              packet.RecordingId,
              JObject.Parse(packet.HeaderJson)
            );
          else
            _clientChannel!.SendPacket(
              new RecorderControlPacket
              {
                Op = RecorderOp.Refuse,
                RecordingId = packet.RecordingId,
              }
            );
          break;
        case RecorderOp.Mark:
          _clientRecording?.Mark(packet.Note);
          break;
        case RecorderOp.Summary:
          if (_clientRecording?.RecordingId == packet.RecordingId)
            _clientRecording.ServerSummaryJson = packet.HeaderJson;
          break;
        case RecorderOp.Stop:
          if (_clientRecording?.RecordingId == packet.RecordingId)
            Finish("stop", packet.HeaderJson, false);
          break;
      }
    }
    catch (Exception e)
    {
      Fail(e);
    }
  }

  private void OnEntry(RecorderEntryPacket packet)
  {
    try
    {
      _clientRecording?.Add(packet);
    }
    catch (Exception e)
    {
      Fail(e);
    }
  }

  private void OnLeaveWorld()
  {
    if (_clientRecording == null)
      return;
    try
    {
      Finish("left", null, true);
    }
    catch (Exception e)
    {
      _clientApi!.Logger.Error("Play recording not written: {0}", e.Message);
    }
  }

  #endregion

  public override void Dispose()
  {
    if (_hooked)
      Unhook();
    ServerRecording[] running = Snapshot();
    lock (_recordingsGate)
      _recordings.Clear();
    foreach (ServerRecording recording in running)
      recording.Detach();
    if (_clientApi != null)
      _clientApi.Event.LeaveWorld -= OnLeaveWorld;
    DisposeCrashed();
    _clientRecording?.Dispose();
    _clientRecording = null;
  }
}
#endif
