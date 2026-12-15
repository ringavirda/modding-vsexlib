#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.DevTools;

/// <summary>The client half of one recording: what the player was shown, the client's copy of what they
/// touched, the chat and the log, the screenshots, and the file that joins them with the server half's
/// entries.</summary>
internal sealed class ClientRecording : IDisposable
{
  private const int ListenerIntervalMs = 100;
  private const int ShotDelayMs = 250;
  private const int CrashGateMs = 1000;
  private const int LoadWindowMs = 1000;
  private const string HudTypeName = "HudElementBlockAndEntityInfo";

  private sealed record HudFields(
    FieldInfo Title,
    FieldInfo Detail,
    FieldInfo Pos
  );

  private readonly struct WorkScope : IDisposable
  {
    private readonly ClientRecording owner;
    private readonly bool outer;

    public WorkScope(ClientRecording owner)
    {
      this.owner = owner;
      outer = owner.working;
      owner.working = true;
    }

    public void Dispose() => owner.working = outer;
  }

  private sealed class Burst(int number, long startedAt, BlockPos at)
  {
    public int Number => number;
    public long StartedAt => startedAt;
    public BlockPos At => at;
    public long NextSampleAt = RecorderMotion.SampleEveryMs;
    public int ShotsTaken;
    public JObject? Last;
  }

  private sealed class FrameRenderer(ClientRecording owner) : IRenderer
  {
    public double RenderOrder => 1;

    public int RenderRange => 1;

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage) =>
      owner.frames.Add(deltaTime * 1000.0);

    public void Dispose() { }
  }

  private sealed class Measure
  {
    private double sum;
    private double worst;
    private int samples;

    public double Last { get; private set; }

    public void Add(double ms)
    {
      Last = ms;
      sum += ms;
      worst = Math.Max(worst, ms);
      samples++;
    }

    public JObject Summary() =>
      new()
      {
        ["meanMs"] = Math.Round(samples == 0 ? 0 : sum / samples, 3),
        ["worstMs"] = Math.Round(worst, 3),
        ["samples"] = samples,
      };
  }

  private sealed class Sink(ClientRecording owner) : IRecordingSink
  {
    public void Write(string kind, JObject fields, long started = 0)
    {
      RecordingSessions.CheckWrite(kind, fields);
      var entry = new JObject { ["kind"] = kind, ["t"] = owner.Now };
      foreach (JProperty field in fields.Properties())
        entry[field.Name] = field.Value;
      entry["costMs"] = Math.Round(
        Stopwatch
          .GetElapsedTime(started != 0 ? started : Stopwatch.GetTimestamp())
          .TotalMilliseconds,
        3
      );
      lock (owner.gate)
        if (owner.open)
          owner.entries.Add(entry);
    }
  }

  private readonly ICoreClientAPI capi;
  private readonly IShotSource shots;
  private readonly RecordingSessions sessions;
  private readonly JObject? serverHeader;
  private readonly RecordingAssembler? assembler;
  private readonly RecordingClock clock;
  private readonly DateTime startUtc = DateTime.UtcNow;
  private readonly JObject header;
  private readonly object gate = new();
  private readonly List<JObject> entries = [];
  private readonly string folder;
  private readonly string shotDir;
  private readonly Dictionary<int, long> inFlight = [];
  private int shotFiles;
  private int tickets;
  private readonly Measure ticks = new();
  private readonly RecorderStalls stalls;
  private readonly Measure frames = new();
  private readonly FrameRenderer renderer;
  private readonly long listenerId;
  private readonly JObject settingsHeld;
  private readonly Action unwatch;
  private HudFields? hudFields;
  private bool hudResolved;
  private bool working;
  private bool open = true;
  private bool finished;
  private int marks;
  private bool observing;
  private Burst? burst;
  private int bursts;
  private int burstShots;
  private int chunkRedraws;
  private long loadFrom;
  private long lightsSeen;
  private bool shotsCapNoted;
  private int crashing;
  private bool unhooked;

  /// <summary>Starts the client half and hooks the client's events.</summary>
  /// <param name="folder">The recordings folder; the pictures stream to a temporary folder under it until the
  /// zip is written.</param>
  /// <param name="choice"><c>all</c> or <c>touched</c>.</param>
  /// <param name="recordingId">The id of the server half this one joins; null for a recording with no server
  /// half.</param>
  /// <param name="serverHeader">The header the server half sent at start; null with no server half.</param>
  public ClientRecording(
    ICoreClientAPI capi,
    IShotSource shots,
    string folder,
    string choice,
    string? recordingId,
    JObject? serverHeader,
    IGcSource? gc = null
  )
  {
    this.capi = capi;
    stalls = new RecorderStalls(gc ?? new RuntimeGcSource());
    this.shots = shots;
    this.folder = folder;
    this.serverHeader = serverHeader;
    Choice = choice;
    RecordingId = recordingId;
    shotDir = Path.Combine(
      folder,
      $".recording-{recordingId ?? Guid.NewGuid().ToString("N")}"
    );
    clock = new RecordingClock(capi);
    header = RecorderHeaders.Build(
      capi,
      choice,
      startUtc,
      capi.World.Player?.Entity?.Pos?.AsBlockPos
    );
    if (recordingId != null)
    {
      assembler = new RecordingAssembler();
      assembler.Begin(recordingId);
    }
    renderer = new FrameRenderer(this);
    capi.Event.RegisterRenderer(
      renderer,
      EnumRenderStage.AfterFinalComposition,
      "exlib-recorder-frame"
    );
    listenerId = capi.Event.RegisterGameTickListener(
      OnTick,
      ListenerIntervalMs
    );
    capi.Event.MouseUp += OnMouseUp;
    capi.Event.ChatMessage += OnChat;
    capi.Event.InGameError += OnIngameError;
    capi.Event.ChunkDirty += OnChunkDirty;
    lightsSeen = RecorderLoad.LightChanges;
    RecorderLoad.TakeLightBy();
    RecorderLoad.Keying = true;
    capi.Logger.EntryAdded += OnLogged;
    capi.Logger.EntryAdded += OnCrash;
    if (recordingId == null)
      capi.Event.OnSendChatMessage += OnSent;
    settingsHeld = (JObject?)header["settings"]?.DeepClone() ?? [];
    unwatch = RecorderClientSettings.Watch(capi.Settings, OnSetting);
    sessions = new RecordingSessions(
      capi,
      RecordingProviders.Entries(capi),
      new Sink(this)
    );
  }

  /// <summary>Whether a right click and a mark start a motion burst. Only the size measurement turns it
  /// off.</summary>
  internal bool Bursts { get; set; } = true;

  /// <summary>The burst pictures one recording takes before samples go on without them.</summary>
  internal int BurstShotCap { get; set; } = RecorderMotion.BurstShotCap;

  /// <summary>Raised when a screenshot or observation after a click throws; the recording is not usable
  /// after.</summary>
  public event Action<Exception>? Failed;

  /// <summary><c>all</c> or <c>touched</c>.</summary>
  public string Choice { get; }

  /// <summary>The id of the server half this recording joins; null with no server half.</summary>
  public string? RecordingId { get; }

  /// <summary>Whether a server half feeds this recording.</summary>
  public bool WithServer => RecordingId != null;

  /// <summary>The server half's tick summary as JSON, as last sent while recording; empty until one
  /// arrives.</summary>
  public string ServerSummaryJson { get; set; } = "";

  /// <summary>Takes one part of a server entry; false when the part belongs to another recording.</summary>
  public bool Add(RecorderEntryPacket packet) =>
    assembler?.Add(packet) ?? false;

  /// <summary>The time since the recording began, in milliseconds, on a clock that a paused game does not stop.</summary>
  public long Now => clock.Now;

  /// <summary>Writes a <c>command</c> entry.</summary>
  /// <param name="t">When it was run, as <see cref="Now"/> gave it.</param>
  /// <param name="fields">The entry's other fields.</param>
  public void Command(long t, JObject fields)
  {
    var timer = Stopwatch.StartNew();
    var entry = Entry("command");
    entry["t"] = t;
    foreach (JProperty field in fields.Properties())
      entry[field.Name] = field.Value.DeepClone();
    Add(entry, timer);
  }

  // With no server half, a server command is known only as the line sent.
  private void OnSent(int groupId, ref string message, ref EnumHandling handled)
  {
    if (!message.StartsWith('/'))
      return;
    string[] words = message[1..].Split(' ', 2);
    if (RecorderCommands.IsOwn(words[0], words.Length > 1 ? words[1] : ""))
      return;
    Command(Now, new JObject { ["side"] = "server", ["text"] = message });
  }

  /// <summary>Takes a screenshot and a copy of what the player aims at. With no server half it also writes
  /// the mark entry; with one, the server's own mark entry is already in the recording.</summary>
  /// <returns>The mark's number, from 1.</returns>
  public int Mark(string note)
  {
    var timer = Stopwatch.StartNew();
    int n = ++marks;
    using var scope = new WorkScope(this);
    if (!WithServer)
    {
      var entry = Entry("mark");
      entry["n"] = n;
      entry["note"] = note;
      Add(entry, timer);
    }
    RequestShot();
    if (capi.World.Player?.CurrentBlockSelection is { } sel)
    {
      AddClientCopy(sel);
      StartBurst(sel.Position);
    }
    return n;
  }

  /// <summary>Ends the recording and prepares its file. Shots still being taken are entered as pending at
  /// stop.</summary>
  /// <param name="ended"><c>stop</c> or <c>left</c>; written in a stop entry when the server half sent none.</param>
  /// <param name="serverSummaryJson">The server half's tick summary as JSON, from its Stop control; null or
  /// empty to take <see cref="ServerSummaryJson"/>.</param>
  /// <returns>The writer of the zip: it creates the recordings folder if missing, may run on any thread, and
  /// returns the path written. It deletes the temporary picture folder whether or not it throws.</returns>
  public Func<string> Finish(string ended, string? serverSummaryJson)
  {
    Seal();
    Unhook();
    return Build(ended, serverSummaryJson, null);
  }

  /// <summary>Raised on the crashing thread with the path of the zip <see cref="Crashed"/> wrote.</summary>
  public event Action<string>? CrashWritten;

  /// <summary>Writes the recording as the game crashes: a stop entry ended <c>crash</c>, then the crash entry, the
  /// zip written on the calling thread. The hooks stay in place for a later <see cref="Dispose"/>.</summary>
  /// <param name="crash">The fields <see cref="RecorderCrash.Read"/> returned.</param>
  /// <returns>The path written; null when the gate stayed held for a second, another crash was already taken, or the
  /// write failed (a Warning is logged). Never throws.</returns>
  internal string? Crashed(JObject crash)
  {
    var timer = Stopwatch.StartNew();
    if (Interlocked.Exchange(ref crashing, 1) != 0)
      return null;
    if (!Monitor.TryEnter(gate, CrashGateMs))
      return null;
    try
    {
      Seal();
      crash["kind"] = "crash";
      crash["side"] = "client";
      crash["thread"] =
        Thread.CurrentThread.Name
        ?? Environment.CurrentManagedThreadId.ToString();
      crash["t"] = Now;
      crash["costMs"] = Math.Round(timer.Elapsed.TotalMilliseconds, 3);
      return Build("crash", null, crash)();
    }
    catch (Exception e)
    {
      capi.Logger.Warning("Play recording not written: {0}", e.Message);
      return null;
    }
    finally
    {
      Monitor.Exit(gate);
    }
  }

  private Func<string> Build(
    string ended,
    string? serverSummaryJson,
    JObject? crash
  )
  {
    if (string.IsNullOrEmpty(serverSummaryJson))
      serverSummaryJson = ServerSummaryJson;
    var document = new RecordingDocument();
    var all = new List<JObject>();
    foreach (JObject entry in assembler?.Finish() ?? [])
      if ((string?)entry["kind"] == "schematic")
      {
        document.Schematic = entry["schematic"] as JObject ?? [];
        if (entry["schematicError"] != null)
          all.Add(entry);
      }
      else
        all.Add(entry);
    bool stopped = all.Any(e => (string?)e["kind"] == "stop");
    List<JObject> mine;
    lock (gate)
    {
      mine = [.. entries];
      finished = true;
    }
    long last = all.Concat(mine)
      .Select(e => (long)e["t"]!)
      .DefaultIfEmpty(0)
      .Max();
    if (!stopped)
    {
      var stop = Entry("stop");
      stop["ended"] = ended;
      stop["costMs"] = 0;
      if (crash != null)
        stop["t"] = Math.Max(last, (long)stop["t"]!);
      mine.Add(stop);
    }
    if (crash != null)
    {
      crash["t"] = Math.Max(last, (long)crash["t"]!);
      mine.Add(crash);
    }
    document.Entries.AddRange(
      RecorderCommands.WithoutRepeatedReplies([
        .. all.Concat(mine)
          .Select((e, i) => (Entry: e, Index: i))
          .OrderBy(p => (long)p.Entry["t"]!)
          .ThenBy(p => p.Index)
          .Select(p => p.Entry),
      ])
    );
    header["tick"] = ticks.Summary();
    header["frame"] = frames.Summary();
    document.Client = header;
    if (serverHeader != null)
    {
      if (!string.IsNullOrEmpty(serverSummaryJson))
        serverHeader.Merge(JObject.Parse(serverSummaryJson));
      document.Server = serverHeader;
    }
    string[] files =
    [
      .. mine.Select(e => (string?)e["file"])
        .OfType<string>()
        .Select(file => Path.Combine(shotDir, Path.GetFileName(file))),
    ];
    string world = RecordingWriter.WorldName(
      document,
      capi.World.SavegameIdentifier
    );
    return () =>
    {
      try
      {
        return RecordingWriter.WriteFiles(folder, world, document, files);
      }
      finally
      {
        DeleteShotDir();
      }
    };
  }

  public void Dispose()
  {
    Seal();
    Unhook();
    bool keep;
    lock (gate)
      keep = finished;
    if (!keep)
      DeleteShotDir();
  }

  private void DeleteShotDir()
  {
    try
    {
      if (Directory.Exists(shotDir))
        Directory.Delete(shotDir, true);
    }
    catch (IOException) { }
  }

  private void Seal()
  {
    lock (gate)
    {
      if (!open)
        return;
      open = false;
      foreach ((int _, long requestedAt) in inFlight)
        entries.Add(
          new JObject
          {
            ["kind"] = "shot",
            ["t"] = requestedAt,
            ["error"] = "pending at stop",
            ["costMs"] = 0,
          }
        );
      inFlight.Clear();
    }
  }

  private void Unhook()
  {
    if (unhooked)
      return;
    unhooked = true;
    capi.Event.MouseUp -= OnMouseUp;
    capi.Event.ChatMessage -= OnChat;
    capi.Event.InGameError -= OnIngameError;
    capi.Event.ChunkDirty -= OnChunkDirty;
    RecorderLoad.Keying = false;
    capi.Logger.EntryAdded -= OnLogged;
    capi.Logger.EntryAdded -= OnCrash;
    sessions.Dispose();
    unwatch();
    if (!WithServer)
      capi.Event.OnSendChatMessage -= OnSent;
    capi.Event.UnregisterGameTickListener(listenerId);
    capi.Event.UnregisterRenderer(
      renderer,
      EnumRenderStage.AfterFinalComposition
    );
    shots.Dispose();
  }

  private void OnTick(float dt)
  {
    ticks.Add(dt * 1000.0);
    JObject? stall = stalls.Take(dt * 1000.0);
    if (!open)
      return;
    if (stall != null)
    {
      var entry = Entry("stall");
      foreach (JProperty field in stall.Properties())
        entry[field.Name] = field.Value;
      Add(entry, Stopwatch.StartNew());
    }
    try
    {
      using var scope = new WorkScope(this);
      AddLoad();
      sessions.Tick();
      AdvanceBurst();
    }
    catch (Exception e)
    {
      Failed?.Invoke(e);
    }
  }

  private void OnMouseUp(MouseEvent e)
  {
    if (e.Button is not (EnumMouseButton.Left or EnumMouseButton.Right))
      return;
    if (capi.World.Player?.CurrentBlockSelection?.Clone() is not { } sel)
      return;
    if (observing || capi.IsGamePaused)
      return;
    observing = true;
    capi.Event.RegisterCallback(_ => Observe(sel), ShotDelayMs);
    if (e.Button == EnumMouseButton.Right && open)
      StartBurst(sel.Position);
  }

  private void StartBurst(BlockPos looked)
  {
    burst = null;
    if (!Bursts)
      return;
    try
    {
      var timer = Stopwatch.StartNew();
      using var scope = new WorkScope(this);
      BlockPos at = sessions.AnimatedAt(looked);
      if (SampleBlock(at) is not { } sample)
        return;
      var started = new Burst(++bursts, Now, at);
      burst = started;
      WriteSample(started, 0, sample, timer);
    }
    catch (Exception e)
    {
      Failed?.Invoke(e);
    }
  }

  private void AdvanceBurst()
  {
    if (burst is not { } running)
      return;
    long at = Now - running.StartedAt;
    bool sampleDue = at >= running.NextSampleAt;
    bool shotDue =
      running.ShotsTaken < RecorderMotion.ShotAtMs.Length
      && at >= RecorderMotion.ShotAtMs[running.ShotsTaken];
    if (!sampleDue && !shotDue)
      return;
    var timer = Stopwatch.StartNew();
    if (SampleBlock(running.At) is not { } sample)
    {
      burst = null;
      return;
    }
    if (sampleDue)
    {
      WriteSample(running, at, sample, timer);
      running.NextSampleAt =
        (at / RecorderMotion.SampleEveryMs + 1) * RecorderMotion.SampleEveryMs;
    }
    while (
      running.ShotsTaken < RecorderMotion.ShotAtMs.Length
      && at >= RecorderMotion.ShotAtMs[running.ShotsTaken]
    )
    {
      running.ShotsTaken++;
      TakeBurstShot(running);
    }
    if (at >= RecorderMotion.BurstMs)
      burst = null;
  }

  // Null when the block at pos has neither an animator nor a pose to report.
  private JObject? SampleBlock(BlockPos at)
  {
    IBlockAccessor blocks = capi.World.BlockAccessor;
    AnimatorBase? animator = RecorderMotion.AnimatorAt(blocks, at);
    var pose = new JObject();
    sessions.PoseAt(at, pose);
    if (animator == null && pose.Count == 0)
      return null;
    var sample = new JObject
    {
      ["abs"] = new JArray(at.X, at.Y, at.Z),
      ["block"] = blocks.GetBlock(at)?.Code?.ToString(),
      ["clips"] = animator != null ? RecorderMotion.Clips(animator) : [],
    };
    if (pose.Count > 0)
      sample["pose"] = pose;
    return sample;
  }

  private void WriteSample(
    Burst running,
    long at,
    JObject sample,
    Stopwatch timer
  )
  {
    if (JToken.DeepEquals(sample, running.Last))
      return;
    running.Last = sample;
    var entry = Entry("motion");
    entry["burst"] = running.Number;
    entry["at"] = at;
    foreach (JProperty field in sample.Properties())
      entry[field.Name] = field.Value.DeepClone();
    Add(entry, timer);
  }

  private void TakeBurstShot(Burst running)
  {
    if (burstShots < BurstShotCap)
    {
      burstShots++;
      RequestShot(running.Number);
      return;
    }
    if (shotsCapNoted)
      return;
    shotsCapNoted = true;
    var timer = Stopwatch.StartNew();
    var entry = Entry("motion");
    entry["burst"] = running.Number;
    entry["shotsCapped"] = true;
    Add(entry, timer);
  }

  private void Observe(BlockSelection sel)
  {
    observing = false;
    if (!open)
      return;
    try
    {
      using var scope = new WorkScope(this);
      RequestShot();
      AddShown(sel);
      AddClientCopy(sel);
    }
    catch (Exception e)
    {
      Failed?.Invoke(e);
    }
  }

  private void OnChat(
    int groupId,
    string message,
    EnumChatType chatType,
    string? data
  )
  {
    if (!open || working)
      return;
    var timer = Stopwatch.StartNew();
    var entry = Entry("chat");
    entry["group"] = groupId;
    entry["text"] = message;
    Add(entry, timer);
  }

  private void OnIngameError(object sender, string errorCode, string text)
  {
    if (!open || working)
      return;
    var timer = Stopwatch.StartNew();
    var entry = Entry("error");
    entry["code"] = errorCode;
    entry["text"] = text;
    Add(entry, timer);
  }

  private void OnLogged(EnumLogType type, string message, params object[] args)
  {
    if (!open || working || type < EnumLogType.Debug)
      return;
    var timer = Stopwatch.StartNew();
    var entry = Entry("log");
    entry["level"] = type.ToString();
    entry["message"] = Format(message, args);
    Add(entry, timer);
  }

  private void OnCrash(EnumLogType type, string message, params object[] args)
  {
    try
    {
      if (RecorderCrash.Read(type, message, args) is not { } crash)
        return;
      if (Crashed(crash) is { } path)
        CrashWritten?.Invoke(path);
    }
    catch (Exception) { }
  }

  private void OnSetting(string which, JToken now)
  {
    var timer = Stopwatch.StartNew();
    JToken? was;
    lock (gate)
    {
      was = settingsHeld[which];
      if (was != null && JToken.DeepEquals(was, now))
        return;
      settingsHeld[which] = now;
    }
    var entry = Entry("settings");
    entry["which"] = which;
    entry["old"] = was?.DeepClone();
    entry["new"] = now.DeepClone();
    Add(entry, timer);
  }

  private void RequestShot(int inBurst = 0)
  {
    long requestedAt = Now;
    int ticket;
    lock (gate)
    {
      ticket = ++tickets;
      inFlight[ticket] = requestedAt;
    }
    shots.Request(
      (bytes, error, offThreadMs) =>
        OnShot(ticket, requestedAt, inBurst, bytes, error, offThreadMs)
    );
  }

  private void OnShot(
    int ticket,
    long requestedAt,
    int inBurst,
    byte[]? bytes,
    string? error,
    double offThreadMs
  )
  {
    var timer = Stopwatch.StartNew();
    var entry = new JObject
    {
      ["kind"] = "shot",
      ["t"] = requestedAt,
      ["offThreadMs"] = Math.Round(offThreadMs, 3),
    };
    if (inBurst > 0)
      entry["burst"] = inBurst;
    int number;
    lock (gate)
    {
      if (!open)
        return;
      number = ++shotFiles;
    }
    if (bytes != null)
    {
      string name = $"{number:000}.jpg";
      try
      {
        Directory.CreateDirectory(shotDir);
        File.WriteAllBytes(Path.Combine(shotDir, name), bytes);
        entry["file"] = RecordingWriter.ShotFolder + name;
      }
      catch (Exception e)
      {
        entry["error"] = e.Message;
      }
    }
    else
      entry["error"] = error ?? "no image";
    entry["costMs"] = Math.Round(timer.Elapsed.TotalMilliseconds, 3);
    lock (gate)
    {
      if (!open)
        return;
      inFlight.Remove(ticket);
      entries.Add(entry);
    }
  }

  private void AddShown(BlockSelection sel)
  {
    var timer = Stopwatch.StartNew();
    BlockPos pos = sel.Position;
    IWorldAccessor world = capi.World;
    Block block = capi.World.BlockAccessor.GetBlock(pos);
    if (block.Id == 0)
      return;
    var entry = Entry("shown");
    entry["block"] = Safe(() => block.GetPlacedBlockName(world, pos));
    if (HudText(pos) is { } hud)
    {
      entry["from"] = "hud";
      entry["title"] = hud.Title;
      entry["info"] = hud.Info;
    }
    else
    {
      entry["from"] = "call";
      entry["info"] = Safe(() =>
        block.GetPlacedBlockInfo(world, pos, capi.World.Player)
      );
    }
    entry["help"] = Safe(() => Help(block, sel));
    Add(entry, timer);
  }

  // The text the client's block info HUD built for the block at pos, which is what the player saw; null
  // when the HUD is off, shows another block, or the client's HUD no longer has the fields read here.
  private (string Title, string Info)? HudText(BlockPos pos)
  {
    GuiDialog? hud = capi.Gui?.LoadedGuis?.FirstOrDefault(g =>
      g.GetType().Name == HudTypeName
    );
    if (hud == null || !hud.IsOpened())
      return null;
    if (!hudResolved)
    {
      hudResolved = true;
      Type type = hud.GetType();
      FieldInfo? title = AccessTools.Field(type, "title");
      FieldInfo? detail = AccessTools.Field(type, "detail");
      FieldInfo? at = AccessTools.Field(type, "currentPos");
      if (title != null && detail != null && at != null)
        hudFields = new HudFields(title, detail, at);
    }
    if (hudFields is not { } fields)
      return null;
    if (!pos.Equals(fields.Pos.GetValue(hud) as BlockPos))
      return null;
    if (
      fields.Title.GetValue(hud) is not string text
      || fields.Detail.GetValue(hud) is not string info
    )
      return null;
    return (text, info);
  }

  private JToken Help(Block block, BlockSelection sel)
  {
    var help = new JArray();
    foreach (
      WorldInteraction item in block.GetPlacedBlockInteractionHelp(
        capi.World,
        sel,
        capi.World.Player
      ) ?? []
    )
      help.Add(
        new JObject
        {
          ["action"] = Lang.Get(item.ActionLangCode),
          ["hotkey"] = item.HotKeyCodes is { Length: > 0 }
            ? string.Join("+", item.HotKeyCodes)
            : item.HotKeyCode,
          ["mouse"] = item.MouseButton.ToString(),
        }
      );
    return help;
  }

  private void OnChunkDirty(
    Vec3i chunk,
    IWorldChunk _,
    EnumChunkDirtyReason reason
  )
  {
    if (reason == EnumChunkDirtyReason.MarkedDirty)
      Interlocked.Increment(ref chunkRedraws);
  }

  // One entry per second with a count to show, so a quiet recording carries none.
  private void AddLoad()
  {
    long now = Now;
    if (now - loadFrom < LoadWindowMs)
      return;
    var timer = Stopwatch.StartNew();
    long lights = RecorderLoad.LightChanges;
    int redraws = Interlocked.Exchange(ref chunkRedraws, 0);
    long changed = lights - lightsSeen;
    lightsSeen = lights;
    var by = RecorderLoad.TakeLightBy();
    loadFrom = now;
    if (changed == 0 && redraws == 0)
      return;
    var entry = Entry("load");
    entry["lightChanges"] = changed;
    if (by.Count > 0)
      entry["lightBy"] = new JObject(
        by.Select(p => new JProperty(p.Key, p.Value))
      );
    entry["chunkRedraws"] = redraws;
    Add(entry, timer);
  }

  private void AddClientCopy(BlockSelection sel)
  {
    var timer = Stopwatch.StartNew();
    BlockPos pos = sel.Position;
    IBlockAccessor accessor = capi.World.BlockAccessor;
    var entry = Entry("client");
    entry["abs"] = new JArray(pos.X, pos.Y, pos.Z);
    entry["block"] = accessor.GetBlock(pos).Code.ToString();
    entry.Merge(RecorderTrees.Read(accessor, pos));
    if (RecorderNetworks.Mechanical(accessor.GetBlockEntity(pos)) is { } m)
      entry["mechanical"] = m;
    entry["tickMs"] = Math.Round(ticks.Last, 3);
    entry["frameMs"] = Math.Round(frames.Last, 3);
    Add(entry, timer);
  }

  private static JToken Safe(Func<JToken> read)
  {
    try
    {
      return read();
    }
    catch (Exception e)
    {
      return new JObject { ["error"] = e.Message };
    }
  }

  private static string Format(string message, object[] args)
  {
    if (args is not { Length: > 0 })
      return message;
    try
    {
      return string.Format(message, args);
    }
    catch (FormatException)
    {
      return message;
    }
  }

  private JObject Entry(string kind) => new() { ["kind"] = kind, ["t"] = Now };

  private void Add(JObject entry, Stopwatch timer)
  {
    entry["costMs"] = Math.Round(timer.Elapsed.TotalMilliseconds, 3);
    lock (gate)
      if (open)
        entries.Add(entry);
  }
}
#endif
