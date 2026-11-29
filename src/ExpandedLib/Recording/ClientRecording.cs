using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Recording;

/// <summary>The client half of one recording: what the player was shown, the client's copy of what they
/// touched, the chat and the log, the screenshots, and the file that joins them with the server half's
/// entries.</summary>
internal sealed class ClientRecording : IDisposable {
  private const int ListenerIntervalMs = 100;
  private const int ShotDelayMs = 250;

  private readonly struct WorkScope : IDisposable {
    private readonly ClientRecording owner;
    private readonly bool outer;

    public WorkScope(ClientRecording owner) {
      this.owner = owner;
      outer = owner.working;
      owner.working = true;
    }

    public void Dispose() => owner.working = outer;
  }

  private sealed class FrameRenderer(ClientRecording owner) : IRenderer {
    public double RenderOrder => 1;

    public int RenderRange => 1;

    public void OnRenderFrame(float deltaTime, EnumRenderStage stage) =>
      owner.frames.Add(deltaTime * 1000.0);

    public void Dispose() { }
  }

  private sealed class Measure {
    private double sum;
    private double worst;
    private int samples;

    public double Last { get; private set; }

    public void Add(double ms) {
      Last = ms;
      sum += ms;
      worst = Math.Max(worst, ms);
      samples++;
    }

    public JObject Summary() =>
      new() {
        ["meanMs"] = Math.Round(samples == 0 ? 0 : sum / samples, 3),
        ["worstMs"] = Math.Round(worst, 3),
        ["samples"] = samples,
      };
  }

  private readonly ICoreClientAPI capi;
  private readonly IShotSource shots;
  private readonly JObject? serverHeader;
  private readonly RecordingAssembler? assembler;
  private readonly long startMs;
  private readonly DateTime startUtc = DateTime.UtcNow;
  private readonly JObject header;
  private readonly object gate = new();
  private readonly List<JObject> entries = [];
  private readonly List<byte[]> shotBytes = [];
  private readonly Measure ticks = new();
  private readonly Measure frames = new();
  private readonly FrameRenderer renderer;
  private readonly long listenerId;
  private bool working;
  private bool open = true;
  private int marks;

  /// <summary>Starts the client half and hooks the client's events.</summary>
  /// <param name="choice"><c>all</c> or <c>touched</c>.</param>
  /// <param name="recordingId">The id of the server half this one joins; null for a recording with no server
  /// half.</param>
  /// <param name="serverHeader">The header the server half sent at start; null with no server half.</param>
  public ClientRecording(
    ICoreClientAPI capi,
    IShotSource shots,
    string choice,
    string? recordingId,
    JObject? serverHeader
  ) {
    this.capi = capi;
    this.shots = shots;
    this.serverHeader = serverHeader;
    Choice = choice;
    RecordingId = recordingId;
    startMs = capi.World.ElapsedMilliseconds;
    header = RecorderHeaders.Build(capi, choice, startUtc);
    if (recordingId != null) {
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
    capi.Logger.EntryAdded += OnLogged;
  }

  /// <summary>Raised when a screenshot or observation after a click throws; the recording is not usable
  /// after.</summary>
  public event Action<Exception>? Failed;

  /// <summary><c>all</c> or <c>touched</c>.</summary>
  public string Choice { get; }

  /// <summary>The id of the server half this recording joins; null with no server half.</summary>
  public string? RecordingId { get; }

  /// <summary>Whether a server half feeds this recording.</summary>
  public bool WithServer => RecordingId != null;

  /// <summary>Takes one part of a server entry; false when the part belongs to another recording.</summary>
  public bool Add(RecorderEntryPacket packet) =>
    assembler?.Add(packet) ?? false;

  /// <summary>Takes a screenshot and a copy of what the player aims at. With no server half it also writes
  /// the mark entry; with one, the server's own mark entry is already in the recording.</summary>
  /// <returns>The mark's number, from 1.</returns>
  public int Mark(string note) {
    var timer = Stopwatch.StartNew();
    int n = ++marks;
    using var scope = new WorkScope(this);
    if (!WithServer) {
      var entry = Entry("mark");
      entry["n"] = n;
      entry["note"] = note;
      Add(entry, timer);
    }
    RequestShot();
    if (capi.World.Player?.CurrentBlockSelection is { } sel)
      AddClientCopy(sel);
    return n;
  }

  /// <summary>Ends the recording and writes its file.</summary>
  /// <param name="folder">The folder the zip goes in; created when missing.</param>
  /// <param name="ended"><c>stop</c> or <c>left</c>; written in a stop entry when the server half sent none.</param>
  /// <param name="serverSummaryJson">The server half's tick summary as JSON, from its Stop control; null or
  /// empty when there is none.</param>
  /// <returns>The path of the zip.</returns>
  public string Finish(string folder, string ended, string? serverSummaryJson) {
    Close();
    var document = new RecordingDocument();
    var all = new List<JObject>();
    foreach (JObject entry in assembler?.Finish() ?? [])
      if ((string?)entry["kind"] == "schematic") {
        document.Schematic = entry["schematic"] as JObject ?? [];
        if (entry["schematicError"] != null)
          all.Add(entry);
      } else
        all.Add(entry);
    bool stopped = all.Any(e => (string?)e["kind"] == "stop");
    List<JObject> mine;
    lock (gate)
      mine = [.. entries];
    if (!stopped) {
      var stop = Entry("stop");
      stop["ended"] = ended;
      stop["costMs"] = 0;
      mine.Add(stop);
    }
    document.Entries.AddRange(
      all.Concat(mine)
        .Select((e, i) => (Entry: e, Index: i))
        .OrderBy(p => (long)p.Entry["t"]!)
        .ThenBy(p => p.Index)
        .Select(p => p.Entry)
    );
    header["tick"] = ticks.Summary();
    header["frame"] = frames.Summary();
    document.Client = header;
    if (serverHeader != null) {
      if (!string.IsNullOrEmpty(serverSummaryJson))
        serverHeader.Merge(JObject.Parse(serverSummaryJson));
      document.Server = serverHeader;
    }
    List<byte[]> pictures;
    lock (gate)
      pictures = [.. shotBytes];
    return RecordingWriter.Write(
      folder,
      RecordingWriter.WorldName(document, capi.World.SavegameIdentifier),
      document,
      pictures
    );
  }

  public void Dispose() => Close();

  private void Close() {
    lock (gate) {
      if (!open)
        return;
      open = false;
    }
    capi.Event.MouseUp -= OnMouseUp;
    capi.Event.ChatMessage -= OnChat;
    capi.Logger.EntryAdded -= OnLogged;
    capi.Event.UnregisterGameTickListener(listenerId);
    capi.Event.UnregisterRenderer(
      renderer,
      EnumRenderStage.AfterFinalComposition
    );
    shots.Dispose();
  }

  private void OnTick(float dt) => ticks.Add(dt * 1000.0);

  private void OnMouseUp(MouseEvent e) {
    if (e.Button is not (EnumMouseButton.Left or EnumMouseButton.Right))
      return;
    if (capi.World.Player?.CurrentBlockSelection?.Clone() is not { } sel)
      return;
    capi.Event.RegisterCallback(_ => Observe(sel), ShotDelayMs);
  }

  private void Observe(BlockSelection sel) {
    if (!open)
      return;
    try {
      using var scope = new WorkScope(this);
      RequestShot();
      AddShown(sel);
      AddClientCopy(sel);
    } catch (Exception e) {
      Failed?.Invoke(e);
    }
  }

  private void OnChat(
    int groupId,
    string message,
    EnumChatType chatType,
    string? data
  ) {
    if (!open || working)
      return;
    var timer = Stopwatch.StartNew();
    var entry = Entry("chat");
    entry["group"] = groupId;
    entry["text"] = message;
    Add(entry, timer);
  }

  private void OnLogged(EnumLogType type, string message, params object[] args) {
    if (!open || working || type < EnumLogType.Debug)
      return;
    var timer = Stopwatch.StartNew();
    var entry = Entry("log");
    entry["level"] = type.ToString();
    entry["message"] = Format(message, args);
    Add(entry, timer);
  }

  private void RequestShot() {
    long requestedAt = capi.World.ElapsedMilliseconds - startMs;
    shots.Request((bytes, error) => OnShot(requestedAt, bytes, error));
  }

  private void OnShot(long requestedAt, byte[]? bytes, string? error) {
    var timer = Stopwatch.StartNew();
    var entry = new JObject { ["kind"] = "shot", ["t"] = requestedAt };
    lock (gate) {
      if (!open)
        return;
      if (bytes != null) {
        shotBytes.Add(bytes);
        entry["file"] =
          $"{RecordingWriter.ShotFolder}{shotBytes.Count:000}.png";
      } else
        entry["error"] = error ?? "no image";
      entry["costMs"] = Math.Round(timer.Elapsed.TotalMilliseconds, 3);
      entries.Add(entry);
    }
  }

  private void AddShown(BlockSelection sel) {
    var timer = Stopwatch.StartNew();
    BlockPos pos = sel.Position;
    IWorldAccessor world = capi.World;
    Block block = capi.World.BlockAccessor.GetBlock(pos);
    var entry = Entry("shown");
    entry["block"] = Safe(() => block.GetPlacedBlockName(world, pos));
    entry["info"] = Safe(() =>
      block.GetPlacedBlockInfo(world, pos, capi.World.Player)
    );
    entry["help"] = Safe(() => Help(block, sel));
    Add(entry, timer);
  }

  private JToken Help(Block block, BlockSelection sel) {
    var help = new JArray();
    foreach (
      WorldInteraction item in block.GetPlacedBlockInteractionHelp(
        capi.World,
        sel,
        capi.World.Player
      ) ?? []
    )
      help.Add(
        new JObject {
          ["action"] = Lang.Get(item.ActionLangCode),
          ["hotkey"] = item.HotKeyCodes is { Length: > 0 }
            ? string.Join("+", item.HotKeyCodes)
            : item.HotKeyCode,
          ["mouse"] = item.MouseButton.ToString(),
        }
      );
    return help;
  }

  private void AddClientCopy(BlockSelection sel) {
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

  private static JToken Safe(Func<JToken> read) {
    try {
      return read();
    } catch (Exception e) {
      return new JObject { ["error"] = e.Message };
    }
  }

  private static string Format(string message, object[] args) {
    if (args is not { Length: > 0 })
      return message;
    try {
      return string.Format(message, args);
    } catch (FormatException) {
      return message;
    }
  }

  private JObject Entry(string kind) =>
    new() { ["kind"] = kind, ["t"] = capi.World.ElapsedMilliseconds - startMs };

  private void Add(JObject entry, Stopwatch timer) {
    entry["costMs"] = Math.Round(timer.Elapsed.TotalMilliseconds, 3);
    lock (gate)
      if (open)
        entries.Add(entry);
  }
}
