#if GAME_GE_1_22
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ExpandedLib.DevTools;

/// <summary>The server half of one player's recording: builds each action entry from what the hooks
/// hand it and sends it, in order, over the recorder channel.</summary>
internal sealed class ServerRecording
{
  private sealed class PendingUse
  {
    public required bool Held;
    public required BlockSelection Selection;
    public required RecorderStack? With;
    public required string[] Keys;
    public required long OpenMs;
  }

  private sealed record PendingBreak(
    BlockPos Pos,
    string Code,
    RecorderStack? With,
    bool Sneak
  );

  private const int TicksPerSummary = 10;

  private readonly record struct QueuedLog(
    EnumLogType Type,
    string Message,
    long T
  );

  private readonly struct WorkScope : IDisposable
  {
    private readonly ServerRecording owner;
    private readonly bool outer;

    public WorkScope(ServerRecording owner)
    {
      this.owner = owner;
      outer = owner.working;
      owner.working = true;
    }

    public void Dispose() => owner.working = outer;
  }

  private sealed class Sink(ServerRecording owner) : IRecordingSink
  {
    public bool Closed { get; set; }

    public void Write(string kind, JObject fields, long started = 0)
    {
      RecordingSessions.CheckWrite(kind, fields);
      if (Closed)
        return;
      owner.written.Enqueue(
        (
          kind,
          fields,
          owner.Now,
          started != 0 ? Stopwatch.GetElapsedTime(started) : TimeSpan.Zero
        )
      );
    }
  }

  private readonly ICoreServerAPI api;
  private readonly IServerNetworkChannel channel;
  private readonly RecordingClock clock;
  private readonly DateTime startUtc = DateTime.UtcNow;
  private readonly RecorderSchematic schematic;
  private readonly ConcurrentQueue<QueuedLog> logs = new();
  private readonly ConcurrentQueue<(
    string Kind,
    JObject Fields,
    long T,
    TimeSpan Spent
  )> written = new();
  private readonly Sink sink;
  private RecordingSessions sessions;
  private PendingUse? pendingUse;
  private PendingBreak? pendingBreak;
  private bool working;
  private int seq;
  private int marks;
  private double tickSumMs;
  private double tickWorstMs;
  private int tickSamples;
  private readonly RecorderStalls stalls;
  private bool schematicStale;
  private RecorderWorld? world;
  private RecorderPlayer? playerState;
  private RecorderDamage? damageHook;
  private RecorderEating? eatingHook;
  private RecorderInventory? inventoryState;
  private RecorderCells? cells;
  private RecorderNearBlocks? nearby;
  private RecorderItems? items;
  private RecorderTreeDiff? trees;
  private RecorderNetworkSampler? networkSampler;
  private int passes;
  private readonly RecorderCaps caps = new();
  private readonly HashSet<RecorderPos> ownSincePass = [];
  private double scanSumMs;
  private double scanWorstMs;
  private int scanSamples;
  private readonly bool logsServer;
  private readonly ConcurrentQueue<(JObject Fields, TimeSpan Spent)> crashes =
    new();
  private int mainThread;

  public ServerRecording(
    ICoreServerAPI api,
    IServerNetworkChannel channel,
    IServerPlayer player,
    string choice,
    IGcSource? gc = null
  )
  {
    this.api = api;
    stalls = new RecorderStalls(gc ?? new RuntimeGcSource());
    this.channel = channel;
    Player = player;
    Choice = choice;
    Id = Guid.NewGuid().ToString("N");
    logsServer = player.HasPrivilege(Privilege.controlserver);
    Origin = Absolute(player.Entity.Pos.AsBlockPos);
    clock = new RecordingClock(api);
    schematic = new RecorderSchematic(api.World, Origin);
    sink = new Sink(this);
    sessions = new RecordingSessions(api, [], sink);
  }

  public IServerPlayer Player { get; }

  /// <summary>Raised on the main thread after a crash ended the half: it has sent its stop and crash entries and
  /// its Stop control, and the owner drops it.</summary>
  public event Action? Ended;

  /// <summary><c>all</c> or <c>touched</c>.</summary>
  public string Choice { get; }

  /// <summary>The recording's id, a <c>Guid</c> in <c>"N"</c> form.</summary>
  public string Id { get; }

  /// <summary>The player's feet block at start; every step's <c>at</c> is relative to it.</summary>
  public RecorderPos Origin { get; }

  /// <summary>Every absolute position an action named.</summary>
  public HashSet<RecorderPos> Touched { get; } = [];

  /// <summary>The last tick time (ms) the 100 ms listener was handed.</summary>
  public double LastTickMs { get; private set; }

  /// <summary>Whether a block use or held item use is open and not yet written.</summary>
  public bool HasPendingUse => pendingUse != null;

  /// <summary>Whether the open use has ended: the player's use control is released.</summary>
  public bool UseReleased =>
    pendingUse != null
    && Player.Entity.Controls.HandUse == EnumHandInteract.None;

  /// <summary>Takes one tick of the recorder's listener; every tenth, the first included, also sends the
  /// client the tick summary so far. A tick over <see cref="RecorderStalls.ThresholdMs"/> also writes a <c>stall</c>
  /// entry.</summary>
  /// <param name="dtSeconds">The time since the listener's last call, in seconds.</param>
  public void AddTick(float dtSeconds)
  {
    LastTickMs = dtSeconds * 1000.0;
    tickSumMs += LastTickMs;
    tickWorstMs = Math.Max(tickWorstMs, LastTickMs);
    if (stalls.Take(LastTickMs) is { } stall)
      SendFields("stall", stall, Now, Stopwatch.StartNew());
    if (tickSamples++ % TicksPerSummary == 0)
      Control(
        new RecorderControlPacket
        {
          Op = RecorderOp.Summary,
          HeaderJson = TickSummary(),
        }
      );
  }

  /// <summary>Writes a <c>world</c> entry when the time, its speed or the weather where the player stands changed
  /// since the last call, as <see cref="RecorderWorld.Read"/> tells it.</summary>
  /// <param name="dtSeconds">The real time since the last call, in seconds.</param>
  public void ReadWorld(float dtSeconds)
  {
    var timer = Stopwatch.StartNew();
    using var scope = new WorkScope(this);
    if (world?.Read(api, Player.Entity.Pos.AsBlockPos, dtSeconds) is { } change)
      SendFields("world", change, Now, timer);
  }

  /// <summary>Writes a <c>player</c> entry holding the fields of the player's state that changed past their
  /// thresholds since the last call, as <see cref="RecorderPlayer.Read"/> tells it.</summary>
  public void ReadPlayer()
  {
    var timer = Stopwatch.StartNew();
    using var scope = new WorkScope(this);
    if (playerState?.Read(Player, Now) is { } change)
      SendFields("player", change, Now, timer);
  }

  /// <summary>Writes an <c>inventory</c> entry for each slot change since the last call, as
  /// <see cref="RecorderInventory.Read"/> settles them, and an <c>action</c> entry with a <c>window</c> step for each
  /// move in a block's dialog.</summary>
  public void ReadInventory()
  {
    if (inventoryState == null)
      return;
    using var scope = new WorkScope(this);
    RecorderInventory.Written written = inventoryState.Read();
    foreach ((long t, JObject fields) in written.Entries)
      SendFields("inventory", fields, t, Stopwatch.StartNew());
    foreach (RecorderInventory.DialogMove move in written.Moves)
      Dialog(move);
  }

  /// <summary>Writes a <c>blocks</c> entry for the cells that changed in the recorded area since the last call, and
  /// an <c>items</c> entry for the item entities that spawned or despawned in it. A change at a cell the player's own
  /// action named since the last call is left out; so is every item in a <c>touched</c> recording.</summary>
  public void ReadChanges()
  {
    if (cells == null)
      return;
    var pass = Stopwatch.StartNew();
    using var scope = new WorkScope(this);
    if (pendingUse != null)
      ownSincePass.Add(Absolute(pendingUse.Selection.Position));
    passes++;
    bool wrote = ReadBlocks();
    wrote |= ReadNearby();
    wrote |= ReadItems();
    wrote |= ReadTrees();
    if (passes % 10 == 0)
      wrote |= ReadNetworks();
    ownSincePass.Clear();
    if (wrote)
      return;
    double ms = pass.Elapsed.TotalMilliseconds;
    scanSumMs += ms;
    scanWorstMs = Math.Max(scanWorstMs, ms);
    scanSamples++;
  }

  private bool ReadBlocks()
  {
    var timer = Stopwatch.StartNew();
    List<RecorderCells.Change> changes = cells!.Read(ownSincePass);
    if (changes.Count == 0)
      return false;
    (int write, int left, bool reached) = caps.Blocks.Take(changes.Count);
    if (write == 0)
      return false;
    var rows = new JArray();
    foreach (RecorderCells.Change change in changes.GetRange(0, write))
      rows.Add(
        new JObject
        {
          ["at"] = new JArray(
            change.At.X - Origin.X,
            change.At.Y - Origin.Y,
            change.At.Z - Origin.Z
          ),
          ["layer"] = change.Layer,
          ["old"] = BlockCode(change.Old),
          ["new"] = BlockCode(change.New),
        }
      );
    var fields = new JObject { ["cells"] = rows };
    if (left > 0)
      fields["truncated"] = left;
    if (reached)
      fields["capped"] = "recording";
    SendFields("blocks", fields, Now, timer);
    return true;
  }

  private bool ReadNearby()
  {
    var timer = Stopwatch.StartNew();
    List<RecorderNearBlocks.Change> changes = nearby!.Read(
      ownSincePass,
      Choice == "touched" ? Touched.Contains : cells!.InBox
    );
    if (changes.Count == 0)
      return false;
    (int write, int left, bool reached) = caps.Nearby.Take(changes.Count);
    if (write == 0)
      return false;
    var rows = new JArray();
    foreach (RecorderNearBlocks.Change change in changes.GetRange(0, write))
      rows.Add(
        new JObject
        {
          ["at"] = new JArray(
            change.At.X - Origin.X,
            change.At.Y - Origin.Y,
            change.At.Z - Origin.Z
          ),
          ["old"] = BlockCode(change.Old),
          ["new"] = BlockCode(change.New),
        }
      );
    var fields = new JObject { ["cells"] = rows };
    if (left > 0)
      fields["truncated"] = left;
    if (reached)
      fields["capped"] = "recording";
    SendFields("nearby", fields, Now, timer);
    return true;
  }

  private bool ReadItems()
  {
    var timer = Stopwatch.StartNew();
    if (items?.Drain(caps.Items) is not { } fields)
      return false;
    SendFields("items", fields, Now, timer);
    return true;
  }

  private bool ReadTrees()
  {
    var timer = Stopwatch.StartNew();
    if (trees?.Sample(passes) is not { } fields)
      return false;
    SendFields("tree", fields, Now, timer);
    return true;
  }

  private bool ReadNetworks()
  {
    var timer = Stopwatch.StartNew();
    if (networkSampler?.Sample(caps.Networks) is not { } fields)
      return false;
    SendFields("networks", fields, Now, timer);
    return true;
  }

  private string BlockCode(int id) =>
    id == 0 ? "air" : api.World.GetBlock(id)?.Code.ToString() ?? "block-" + id;

  /// <summary>Notes that the game marked a chunk dirty or loaded it. Safe on any thread.</summary>
  /// <param name="chunk">The chunk's coordinate.</param>
  /// <param name="reason">Only <see cref="EnumChunkDirtyReason.MarkedDirty"/> and
  /// <see cref="EnumChunkDirtyReason.NewlyLoaded"/> are taken.</param>
  public void ChunkChanged(Vec3i chunk, EnumChunkDirtyReason reason)
  {
    if (reason == EnumChunkDirtyReason.MarkedDirty)
    {
      cells?.MarkDirty(chunk.X, chunk.Y, chunk.Z);
      nearby?.MarkDirty(chunk.X, chunk.Y, chunk.Z);
    }
    else if (reason == EnumChunkDirtyReason.NewlyLoaded)
    {
      cells?.MarkLoaded(chunk.X, chunk.Y, chunk.Z);
      nearby?.MarkLoaded(chunk.X, chunk.Y, chunk.Z);
    }
  }

  /// <summary>Notes an entity the game spawned. Safe on any thread.</summary>
  public void EntitySpawned(Entity entity) => items?.Spawned(entity);

  /// <summary>Notes an entity the game despawned. Safe on any thread.</summary>
  public void EntityDespawned(Entity entity, EnumDespawnReason reason) =>
    items?.Despawned(entity, reason);

  /// <summary>Notes a stack the game said the player collected.</summary>
  public void Collected(ItemStack stack) => inventoryState?.Collected(stack);

  /// <summary>Notes a stack the game said the player crafted, with the recipe the crafting grid held.</summary>
  public void Crafted(ItemStack stack) =>
    inventoryState?.Crafted(stack, RecorderRecipes.Matching(Player, stack));

  /// <summary>Notes that the game is about to wear or break the tool in <paramref name="slot"/>.</summary>
  public void Tooled(ItemSlot slot, bool broken) =>
    inventoryState?.Tooled(slot, broken);

  /// <summary>Removes the hooks from the player's entity and stops watching the inventories. Does nothing when
  /// they are not on it.</summary>
  public void Detach()
  {
    api.Logger.EntryAdded -= OnCrash;
    EndSessions();
    inventoryState?.Detach();
    inventoryState = null;
    if (eatingHook != null)
      Player.Entity.RemoveBehavior(eatingHook);
    eatingHook = null;
    if (damageHook == null)
      return;
    Player.Entity.RemoveBehavior(damageHook);
    damageHook = null;
  }

  private void Dialog(RecorderInventory.DialogMove move)
  {
    var timer = Stopwatch.StartNew();
    Touch(move.Pos);
    var entry = Entry("action");
    entry["t"] = move.T;
    entry["step"] = move.Put
      ? RecorderSteps.WindowPut(
        Absolute(move.Pos),
        Origin,
        move.Slot,
        move.Code,
        move.Count
      )
      : RecorderSteps.WindowTake(Absolute(move.Pos), Origin, move.Slot);
    entry["result"] = new JObject { ["block"] = move.Block };
    entry["held"] = HeldHands();
    entry["tickMs"] = Math.Round(LastTickMs, 3);
    Send(entry, timer);
  }

  private void Damaged(JObject fields)
  {
    var timer = Stopwatch.StartNew();
    using var scope = new WorkScope(this);
    SendFields("damage", fields, Now, timer);
  }

  /// <summary>The time since the recording began, in milliseconds, on a clock that a paused game does not stop.</summary>
  public long Now => clock.Now;

  /// <summary>Writes a <c>command</c> entry for a server command the player ran.</summary>
  /// <param name="t">When it was run, as <see cref="Now"/> gave it.</param>
  /// <param name="fields">The entry's other fields.</param>
  public void Command(long t, JObject fields) =>
    SendFields("command", fields, t, Stopwatch.StartNew());

  private void SendFields(string kind, JObject fields, long t, Stopwatch timer)
  {
    var entry = Entry(kind);
    entry["t"] = t;
    foreach (JProperty field in fields.Properties())
      entry[field.Name] = field.Value.DeepClone();
    Send(entry, timer);
  }

  /// <summary>Sends the schematic again when a <c>touched</c> recording has gained a cell since the last
  /// one sent.</summary>
  public void SendStaleSchematic()
  {
    if (schematicStale)
      SendSchematic();
  }

  /// <summary>Sends the client its Start with the server header, then the schematic.</summary>
  public void Start()
  {
    mainThread = Environment.CurrentManagedThreadId;
    api.Logger.EntryAdded += OnCrash;
    using var scope = new WorkScope(this);
    BlockPos at = Player.Entity.Pos.AsBlockPos;
    JObject header = RecorderHeaders.Build(api, Choice, startUtc, at);
    world = new RecorderWorld(api, at);
    playerState = new RecorderPlayer(Player, Now);
    header["player"] = RecorderPlayer.State(Player);
    damageHook = new RecorderDamage(Player.Entity, Damaged);
    Player.Entity.AddBehavior(damageHook);
    inventoryState = new RecorderInventory(Player, api.World, () => Now);
    header["inventory"] = RecorderInventory.State(Player, api.World);
    eatingHook = new RecorderEating(Player.Entity, inventoryState.Ate);
    Player.Entity.AddBehavior(eatingHook);
    IReadOnlyList<IRecordingEntryProvider> providers =
      RecordingProviders.Entries(api);
    trees = new RecorderTreeDiff(
      api,
      Origin,
      caps,
      RecordingSessions.Domains(api, providers)
    );
    cells = new RecorderCells(
      api.World.BlockAccessor,
      Origin,
      Choice == "touched",
      trees.Seen
    );
    nearby = new RecorderNearBlocks(
      api.World.BlockAccessor,
      () => Absolute(Player.Entity.Pos.AsBlockPos)
    );
    sessions = new RecordingSessions(api, providers, sink);
    networkSampler = new RecorderNetworkSampler(
      api,
      sessions,
      Choice == "touched" ? Touched.Contains : cells.InBox,
      () => trees.Entities
    );
    if (Choice == "all")
      items = new RecorderItems(Origin, schematic.Contains);
    header["world"] = api.World.WorldName;
    header["savegameId"] = api.World.SavegameIdentifier;
    header["origin"] = new JArray(Origin.X, Origin.Y, Origin.Z);
    Control(
      new RecorderControlPacket
      {
        Op = RecorderOp.Start,
        Choice = Choice,
        HeaderJson = header.ToString(Newtonsoft.Json.Formatting.None),
      }
    );
    SendSchematic();
  }

  private void SendSchematic()
  {
    var timer = Stopwatch.StartNew();
    schematicStale = false;
    var packed = Entry("schematic");
    using var scope = new WorkScope(this);
    try
    {
      packed["schematic"] = schematic.Pack(Choice == "touched", Touched);
    }
    catch (Exception e)
    {
      packed["schematic"] = new JObject();
      packed["schematicError"] = e.Message;
    }
    Send(packed, timer);
  }

  private string TickSummary() =>
    new JObject
    {
      ["tick"] = new JObject
      {
        ["meanMs"] = Math.Round(
          tickSamples == 0 ? 0 : tickSumMs / tickSamples,
          3
        ),
        ["worstMs"] = Math.Round(tickWorstMs, 3),
        ["samples"] = tickSamples,
      },
      ["scanMs"] = new JObject
      {
        ["mean"] = Math.Round(
          scanSamples == 0 ? 0 : scanSumMs / scanSamples,
          3
        ),
        ["worst"] = Math.Round(scanWorstMs, 3),
        ["samples"] = scanSamples,
      },
    }.ToString(Newtonsoft.Json.Formatting.None);

  /// <summary>Queues a line the server logged. Only an <c>all</c> recording takes it, only when its player had
  /// the <c>controlserver</c> privilege at start, and only at Warning and above; a line raised while the
  /// recorder itself is working is left out. Safe on any thread; the line is written by
  /// <see cref="Drain"/>.</summary>
  public void Log(EnumLogType type, string message, object[] args)
  {
    if (
      Choice != "all"
      || !logsServer
      || type
        is not (EnumLogType.Warning or EnumLogType.Error or EnumLogType.Fatal)
      || working
    )
      return;
    logs.Enqueue(new QueuedLog(type, Format(message, args), Now));
  }

  private void OnCrash(EnumLogType type, string message, params object[] args)
  {
    try
    {
      var timer = Stopwatch.StartNew();
      if (RecorderCrash.Read(type, message, args) is not { } fields)
        return;
      fields["side"] = "server";
      fields["thread"] =
        Thread.CurrentThread.Name
        ?? Environment.CurrentManagedThreadId.ToString();
      if (!logsServer)
      {
        fields.Remove("stack");
        fields.Remove("stackCut");
        fields.Remove("mods");
        fields["stackHidden"] = true;
      }
      if (Environment.CurrentManagedThreadId == mainThread && !working)
        EndCrashed(fields, timer.Elapsed);
      else
        crashes.Enqueue((fields, timer.Elapsed));
    }
    catch (Exception) { }
  }

  /// <summary>Sends the crash an off-thread log call queued, then ends the half as a stop would. Main thread
  /// only.</summary>
  /// <returns>Whether the half ended.</returns>
  public bool EndQueuedCrash()
  {
    if (!crashes.TryDequeue(out var queued))
      return false;
    EndCrashed(queued.Fields, queued.Spent);
    return true;
  }

  private void EndCrashed(JObject fields, TimeSpan spent)
  {
    try
    {
      End("crash", fields, spent);
    }
    catch (Exception e)
    {
      api.Logger.Warning("Play recording server half failed: {0}", e.Message);
    }
    Ended?.Invoke();
  }

  /// <summary>Ticks the entry providers' sessions. Main thread only.</summary>
  public void Tick() => sessions.Tick();

  private void EndSessions()
  {
    sessions.Dispose();
    sink.Closed = true;
  }

  /// <summary>Writes and sends the entries the sessions queued, then the log entries queued by
  /// <see cref="Log"/>. Main thread only.</summary>
  public void Drain()
  {
    while (written.TryDequeue(out var queued))
    {
      var timer = Stopwatch.StartNew();
      using var scope = new WorkScope(this);
      var entry = new JObject { ["kind"] = queued.Kind, ["t"] = queued.T };
      foreach (JProperty field in queued.Fields.Properties())
        entry[field.Name] = field.Value;
      Send(entry, queued.Spent + timer.Elapsed);
    }
    while (logs.TryDequeue(out QueuedLog line))
    {
      var timer = Stopwatch.StartNew();
      using var scope = new WorkScope(this);
      var entry = Entry("log");
      entry["t"] = line.T;
      entry["level"] = line.Type.ToString();
      entry["message"] = line.Message;
      Send(entry, timer);
    }
  }

  public void Place(BlockSelection sel, Block? held)
  {
    Close();
    var timer = Stopwatch.StartNew();
    BlockPos pos = IMegablockFootprint.Landed(api.World, held, sel.Position);
    Block block = api.World.BlockAccessor.GetBlock(pos);
    JObject step = RecorderSteps.Place(
      Absolute(pos),
      Origin,
      block.Code.ToString()
    );
    Action(step, sel, pos, timer);
  }

  /// <summary>Writes an action entry for a hand-assembly gesture at <paramref name="cell"/>.</summary>
  /// <param name="gesture">The gesture: fix, takeoff, fit, cap, captakeoff or key.</param>
  /// <param name="code">The code of the part the gesture was done with; null for none.</param>
  /// <param name="result"><c>ok</c>, or the refusal code.</param>
  public void Assembled(
    string gesture,
    BlockPos cell,
    string? code,
    string result
  )
  {
    Close();
    var timer = Stopwatch.StartNew();
    JObject step = RecorderSteps.Assemble(
      Absolute(cell),
      Origin,
      gesture,
      code,
      result
    );
    Action(step, new BlockSelection { Position = cell.Copy() }, cell, timer);
  }

  public void BreakStart(BlockSelection sel)
  {
    Close();
    BlockPos pos = sel.Position;
    Block block = api.World.BlockAccessor.GetBlock(pos);
    Touch(pos);
    pendingBreak = new PendingBreak(
      pos.Copy(),
      block.Code.ToString(),
      Held(Player.InventoryManager.ActiveHotbarSlot),
      Sneaking()
    );
  }

  public void BreakDone(int oldBlockId, BlockSelection sel)
  {
    var timer = Stopwatch.StartNew();
    BlockPos pos = sel.Position;
    PendingBreak? taken =
      pendingBreak != null && pendingBreak.Pos.Equals(pos)
        ? pendingBreak
        : null;
    pendingBreak = null;
    taken ??= new PendingBreak(
      pos.Copy(),
      api.World.GetBlock(oldBlockId).Code.ToString(),
      Held(Player.InventoryManager.ActiveHotbarSlot),
      Sneaking()
    );
    JObject step = RecorderSteps.Break(
      Absolute(pos),
      Origin,
      taken.With,
      taken.Sneak
    );
    Action(step, sel, pos, timer, taken.Code);
  }

  public void BlockUseStart(BlockSelection sel)
  {
    Close();
    Open(held: false, sel);
  }

  /// <summary>Opens a held item use on the block the player aims at; ignored when none is selected.</summary>
  public void HeldUseStart()
  {
    Close();
    if (Player.CurrentBlockSelection is { } sel)
      Open(held: true, sel);
  }

  public void Select(int slot)
  {
    Close();
    var timer = Stopwatch.StartNew();
    var entry = Entry("action");
    entry["step"] = RecorderSteps.Select(slot);
    entry["held"] = HeldHands();
    entry["tickMs"] = Math.Round(LastTickMs, 3);
    Send(entry, timer);
  }

  /// <summary>Writes the open use, if any, with the time it was held and the result as it stands now.</summary>
  public void Close()
  {
    if (pendingUse is not { } use)
      return;
    pendingUse = null;
    var timer = Stopwatch.StartNew();
    double seconds = (api.World.ElapsedMilliseconds - use.OpenMs) / 1000.0;
    BlockSelection sel = use.Selection;
    RecorderPos at = Absolute(sel.Position);
    string? face = RecorderSteps.FaceLetter(sel.Face?.Code);
    RecorderHit? hit = sel.HitPosition is { } h
      ? new RecorderHit(h.X, h.Y, h.Z)
      : null;
    JObject step = use.Held
      ? RecorderSteps.Use(
        at,
        Origin,
        use.With,
        use.Keys,
        face,
        seconds,
        sel.SelectionBoxId,
        hit
      )
      : RecorderSteps.Interact(
        at,
        Origin,
        use.With,
        use.Keys,
        face,
        seconds,
        sel.SelectionBoxId,
        hit
      );
    Action(step, sel, sel.Position, timer);
  }

  /// <summary>Writes a mark entry and tells the client to write its own and take a shot.</summary>
  /// <returns>The mark's number, from 1.</returns>
  public int Mark(string note)
  {
    Close();
    var timer = Stopwatch.StartNew();
    int n = ++marks;
    var entry = Entry("mark");
    entry["n"] = n;
    entry["note"] = note;
    Send(entry, timer);
    Control(new RecorderControlPacket { Op = RecorderOp.Mark, Note = note });
    return n;
  }

  /// <summary>Sends the stop entry, the schematic, then the Stop control carrying the tick summary.</summary>
  public void Stop() => End("stop", null, TimeSpan.Zero);

  private void End(string ended, JObject? crash, TimeSpan spent)
  {
    Close();
    Tick();
    Drain();
    EndSessions();
    ReadChanges();
    var timer = Stopwatch.StartNew();
    var stop = Entry("stop");
    stop["ended"] = ended;
    if (caps.Truncated() is { } truncated)
      stop["truncated"] = truncated;
    Send(stop, timer);
    if (crash != null)
    {
      timer = Stopwatch.StartNew();
      var entry = Entry("crash");
      foreach (JProperty field in crash.Properties())
        entry[field.Name] = field.Value;
      Send(entry, spent + timer.Elapsed);
    }
    SendSchematic();
    Control(
      new RecorderControlPacket
      {
        Op = RecorderOp.Stop,
        HeaderJson = TickSummary(),
      }
    );
  }

  private void Open(bool held, BlockSelection sel)
  {
    Touch(sel.Position);
    if (held && sel.Face != null)
      Touch(sel.Position.AddCopy(sel.Face));
    pendingUse = new PendingUse
    {
      Held = held,
      Selection = sel.Clone(),
      With = Held(Player.InventoryManager.ActiveHotbarSlot),
      Keys = KeysHeld(),
      OpenMs = api.World.ElapsedMilliseconds,
    };
  }

  private void Action(
    JObject step,
    BlockSelection sel,
    BlockPos pos,
    Stopwatch timer,
    string? broke = null
  )
  {
    using var scope = new WorkScope(this);
    ownSincePass.Add(Absolute(pos));
    Touch(pos);
    List<JObject>? changes = trees?.Rebaseline(Absolute(pos));
    var entry = Entry("action");
    entry["step"] = step;
    entry["selection"] = Selection(sel);
    var result = new JObject
    {
      ["block"] = api.World.BlockAccessor.GetBlock(pos).Code.ToString(),
    };
    if (broke != null)
      result["broke"] = broke;
    result.Merge(RecorderTrees.Read(api.World.BlockAccessor, pos));
    if (changes is { Count: > 0 })
      result["changes"] = new JArray(changes);
    result["networks"] = RecorderNetworks.At(api, pos, sessions);
    entry["result"] = result;
    entry["held"] = HeldHands();
    entry["tickMs"] = Math.Round(LastTickMs, 3);
    Send(entry, timer);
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

  private void Touch(BlockPos pos)
  {
    RecorderPos at = Absolute(pos);
    if (!Touched.Add(at))
      return;
    schematic.Touch(at);
    cells?.Hold(at);
    schematicStale |= Choice == "touched";
  }

  private JObject Entry(string kind) => new() { ["kind"] = kind, ["t"] = Now };

  private void Send(JObject entry, Stopwatch timer) =>
    Send(entry, timer.Elapsed);

  private void Send(JObject entry, TimeSpan cost)
  {
    entry["costMs"] = Math.Round(cost.TotalMilliseconds, 3);
    string json = entry.ToString(Newtonsoft.Json.Formatting.None);
    using var scope = new WorkScope(this);
    foreach (
      RecorderEntryPacket part in RecorderEntryPacket.Split(Id, seq++, json)
    )
      channel.SendPacket(part, Player);
  }

  private void Control(RecorderControlPacket packet)
  {
    packet.RecordingId = Id;
    channel.SendPacket(packet, Player);
  }

  private static JObject Selection(BlockSelection sel)
  {
    var result = new JObject
    {
      ["boxIndex"] = sel.SelectionBoxIndex,
      ["abs"] = new JArray(sel.Position.X, sel.Position.Y, sel.Position.Z),
    };
    if (sel.SelectionBoxId != null)
      result["boxId"] = sel.SelectionBoxId;
    if (sel.HitPosition is { } h)
      result["hit"] = new JArray(
        Math.Round(h.X, 3),
        Math.Round(h.Y, 3),
        Math.Round(h.Z, 3)
      );
    if (RecorderSteps.FaceLetter(sel.Face?.Code) is { } face)
      result["face"] = face;
    return result;
  }

  private JObject HeldHands()
  {
    var hands = new JObject();
    if (Held(Player.InventoryManager.ActiveHotbarSlot) is { } right)
      hands["right"] = HeldJson(right);
    if (Held(Player.Entity.LeftHandItemSlot) is { } left)
      hands["left"] = HeldJson(left);
    return hands;
  }

  private static JObject HeldJson(RecorderStack stack) =>
    new()
    {
      ["stack"] = stack.Code,
      ["count"] = stack.Count,
      ["temperature"] = Math.Round(stack.Temperature),
    };

  private RecorderStack? Held(ItemSlot? slot)
  {
    ItemStack? stack = slot?.Itemstack;
    if (stack?.Collectible == null)
      return null;
    return new RecorderStack(
      stack.Collectible.Code.ToString(),
      stack.StackSize,
      stack.Collectible.GetTemperature(api.World, stack)
    );
  }

  private bool Sneaking()
  {
    EntityControls controls = Player.Entity.Controls;
    return controls.ShiftKey || controls.Sneak;
  }

  private string[] KeysHeld()
  {
    EntityControls controls = Player.Entity.Controls;
    var keys = new List<string>();
    if (Sneaking())
      keys.Add("sneak");
    if (controls.CtrlKey)
      keys.Add("ctrl");
    if (controls.Sprint)
      keys.Add("sprint");
    return [.. keys];
  }

  private static RecorderPos Absolute(BlockPos pos) => new(pos.X, pos.Y, pos.Z);
}
#endif
