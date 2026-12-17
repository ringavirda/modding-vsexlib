#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.DevTools;
using ExpandedLib.Recording;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>Pins the server half of the play recorder: each hook writes its entry with the right step, the
/// stop control comes after the entries, a disconnect drops the state, and a block entity's tree is read after
/// the action. Fails when the tree is read before the action, or when Stop is sent before the entries.</summary>
public sealed class RecorderServerTests : IDisposable
{
  private static readonly BlockPos Origin = new(100, 64, 200);

  private sealed class CounterEntity : BlockEntity
  {
    public int Count;
    public string Pad = "";
    public bool Fail;

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
      if (Fail)
        throw new System.InvalidOperationException("will not save");
      base.ToTreeAttributes(tree);
      tree.SetInt("count", Count);
      if (Pad.Length > 0)
        tree.SetString("pad", Pad);
    }
  }

  private readonly TestWorld _world = new();
  private readonly PlayRecorderModSystem _system = new();
  private readonly TestChannels _channels;
  private readonly IServerPlayer _player;
  private string _id = "";

  public RecorderServerTests()
  {
    _world.Api.ChatCommands.Parsers.Returns(
      new CommandArgumentParsers(_world.Api)
    );
    _system.StartServerSide(_world.Api);
    ExlibRecordingParts.Register(_world.Api);
    _channels = _world.Channels("exlibRecorder");
    _player = _channels.Sender;
    _player.Entity.Pos.SetPos(100.5, 64, 200.5);
  }

  public void Dispose()
  {
    _system.Dispose();
    _world.Dispose();
  }

  private void Begin(string choice = "all") =>
    _id = _system.Start(_player, choice);

  private IReadOnlyList<JObject> Entries()
  {
    var assembler = new RecordingAssembler();
    assembler.Begin(_id);
    foreach (
      RecorderEntryPacket part in _channels.SentToClients.OfType<RecorderEntryPacket>()
    )
      assembler.Add(part);
    return assembler.Finish();
  }

  private JObject Last(string kind) =>
    Entries().Last(e => (string?)e["kind"] == kind);

  private JObject LastStep() => (JObject)Last("action")["step"]!;

  private static BlockSelection Sel(BlockPos pos, string? box = null) =>
    new()
    {
      Position = pos,
      Face = BlockFacing.UP,
      HitPosition = new Vec3d(0.5, 1, 0.25),
      SelectionBoxId = box,
    };

  private Block Put(BlockPos pos, string code, BlockEntity? be = null)
  {
    Block block = TestBlocks.Configure(new Block(), code, 900 + pos.X);
    _world.Place(pos, block, be);
    return block;
  }

  private void RaisePlaced(BlockSelection sel) =>
    _world.Api.Event.DidPlaceBlock += Raise.Event<BlockPlacedDelegate>(
      _player,
      0,
      sel,
      null
    );

  private void RaiseUsed(BlockSelection sel) =>
    _world.Api.Event.DidUseBlock += Raise.Event<BlockUsedDelegate>(
      _player,
      sel
    );

  private void RaiseBreaking(BlockSelection sel) =>
    _world.Api.Event.BreakBlock += Raise.Event<BlockBreakDelegate>(
      _player,
      sel,
      1f,
      EnumHandling.PassThrough
    );

  private void RaiseBroken(int oldId, BlockSelection sel) =>
    _world.Api.Event.DidBreakBlock += Raise.Event<BlockBrokenDelegate>(
      _player,
      oldId,
      sel
    );

  private void RaiseHand(EnumHandInteractNw kind) =>
    _world.Api.Event.HandInteract += Raise.Event<HandInteractDelegate>(
      _player,
      kind,
      0f,
      EnumHandling.PassThrough
    );

  [Fact]
  public void Place_reaches_the_client_as_a_place_step_relative_to_the_origin()
  {
    Begin();
    var at = new BlockPos(102, 63, 201);
    Put(at, "iiex:anvil-iron");

    RaisePlaced(Sel(at));

    JObject action = Last("action");
    Assert.Equal(
      """{"place":{"code":"iiex:anvil-iron","at":[2,-1,1]}}""",
      action["step"]!.ToString(Newtonsoft.Json.Formatting.None)
    );
    Assert.Equal("iiex:anvil-iron", (string?)action["result"]!["block"]);
    Assert.Equal(
      new[] { 102, 63, 201 },
      action["selection"]!["abs"]!.Select(v => (int)v)
    );
  }

  private sealed class Lifted : BlockFilledMegastructure
  {
    public override int PlacingLift(IWorldAccessor world, BlockPos placing) =>
      1;
  }

  // Fails when the step is written at the aimed cell (mutant: ServerRecording.Place reads sel.Position, not the landed cell): the setup it makes then places nothing.
  [Fact]
  public void A_lifted_block_is_recorded_in_the_cell_it_landed_in()
  {
    Begin();
    var aimed = new BlockPos(102, 63, 201);
    var landed = new BlockPos(102, 64, 201);
    Block block = TestBlocks.Configure(new Lifted(), "iiex:ladle", 950);
    _world.Place(landed, block);

    _world.Api.Event.DidPlaceBlock += Raise.Event<BlockPlacedDelegate>(
      _player,
      0,
      Sel(aimed),
      new ItemStack(block)
    );

    JObject action = Last("action");
    Assert.Equal(
      """{"place":{"code":"iiex:ladle","at":[2,0,1]}}""",
      action["step"]!.ToString(Newtonsoft.Json.Formatting.None)
    );
    Assert.Equal("iiex:ladle", (string?)action["result"]!["block"]);
  }

  // Fails when the stamps follow the world's clock (mutant: RecordingClock.Read answers the world's ElapsedMilliseconds), which a paused game stops.
  [Fact]
  public void Entries_are_stamped_while_the_world_clock_stands_still()
  {
    _world.Api.ObjectCache.Remove("exlib:recordingclock");
    Begin();
    var at = new BlockPos(102, 63, 201);
    Put(at, "iiex:anvil-iron");
    RaisePlaced(Sel(at));
    long first = (long)Last("action")["t"]!;

    System.Threading.Thread.Sleep(60);
    RaisePlaced(Sel(at));
    long second = (long)Last("action")["t"]!;

    Assert.Equal(0, _world.Api.World.ElapsedMilliseconds);
    Assert.True(second - first >= 50, $"{first} then {second}");
  }

  [Fact]
  public void Interact_closes_when_the_use_control_is_released_and_carries_the_seconds()
  {
    Begin();
    var at = new BlockPos(101, 64, 200);
    Put(at, "iiex:lathe");
    _player.Entity.Controls.HandUse = EnumHandInteract.BlockInteract;
    _player.Entity.Controls.Sneak = true;

    RaiseUsed(Sel(at, "handwheel"));
    _world.AdvanceBlockEntityTime(1600);
    Assert.DoesNotContain(Entries(), e => (string?)e["kind"] == "action");
    _player.Entity.Controls.HandUse = EnumHandInteract.None;
    _world.AdvanceBlockEntityTime(100);

    JObject body = (JObject)LastStep()["interact"]!;
    Assert.Equal(1.6, (double)body["seconds"]!);
    Assert.Equal([1, 0, 0], body["at"]!.Select(v => (int)v));
    Assert.Equal("handwheel", (string?)body["control"]);
    Assert.Equal("u", (string?)body["face"]);
    Assert.Equal(["sneak"], body["keys"]!.Select(k => (string?)k));
    Assert.Equal([0.5, 1.0, 0.25], body["hit"]!.Select(v => (double)v));
  }

  [Fact]
  public void The_next_action_closes_an_open_interact_first()
  {
    Begin();
    var at = new BlockPos(101, 64, 200);
    Put(at, "iiex:lathe");
    _player.Entity.Controls.HandUse = EnumHandInteract.BlockInteract;
    RaiseUsed(Sel(at));
    _world.AdvanceBlockEntityTime(1000);

    _world.Api.Event.AfterActiveSlotChanged += Raise.Event<
      Action<IServerPlayer, ActiveSlotChangeEventArgs>
    >(_player, new ActiveSlotChangeEventArgs(0, 4));

    JObject[] actions = Entries()
      .Where(e => (string?)e["kind"] == "action")
      .ToArray();
    Assert.Equal(2, actions.Length);
    Assert.True(actions[0]["step"]!["interact"] != null);
    Assert.Equal(1.0, (double)actions[0]["step"]!["interact"]!["seconds"]!);
    Assert.Equal(4, (int)actions[1]["step"]!["select"]!["slot"]!);
  }

  [Fact]
  public void Break_writes_the_held_stack_and_sneak_captured_before_the_break()
  {
    Begin();
    var at = new BlockPos(103, 64, 200);
    Block block = Put(at, "game:ore-iron");
    Item axe = _world.RegisterItem("game:axe-iron");
    var stack = new ItemStack(axe, 2);
    axe.SetTemperature(_world.World, stack, 600f);
    _player.InventoryManager.ActiveHotbarSlot.Itemstack = stack;
    _player.Entity.Controls.ShiftKey = true;

    RaiseBreaking(Sel(at));
    _player.InventoryManager.ActiveHotbarSlot.Itemstack = null;
    _player.Entity.Controls.ShiftKey = false;
    _world.Place(at, TestBlocks.Configure(new Block(), "game:air", 0));
    RaiseBroken(block.BlockId, Sel(at));

    JObject action = Last("action");
    Assert.Equal(
      """{"break":{"at":[3,0,0],"with":{"stack":"game:axe-iron","count":2,"temperature":600},"sneak":true}}""",
      action["step"]!.ToString(Newtonsoft.Json.Formatting.None)
    );
    Assert.Equal("game:air", (string?)action["result"]!["block"]);
  }

  // Fails when the break entry does not carry the code the cell held before the break.
  [Fact]
  public void Break_names_the_block_that_was_broken()
  {
    Begin();
    var at = new BlockPos(103, 64, 200);
    Block block = Put(at, "game:ore-quartz-granite");

    RaiseBreaking(Sel(at));
    _world.Place(at, TestBlocks.Configure(new Block(), "game:air", 0));
    RaiseBroken(block.BlockId, Sel(at));

    Assert.Equal(
      "game:ore-quartz-granite",
      (string?)Last("action")["result"]!["broke"]
    );
  }

  [Fact]
  public void Slot_change_writes_a_select_step()
  {
    Begin();

    _world.Api.Event.AfterActiveSlotChanged += Raise.Event<
      Action<IServerPlayer, ActiveSlotChangeEventArgs>
    >(_player, new ActiveSlotChangeEventArgs(0, 6));

    Assert.Equal(
      """{"select":{"slot":6}}""",
      LastStep().ToString(Newtonsoft.Json.Formatting.None)
    );
  }

  [Fact]
  public void Held_item_use_writes_a_use_step_when_the_use_stops()
  {
    Begin();
    var at = new BlockPos(100, 63, 200);
    Put(at, "game:soil");
    _player.CurrentBlockSelection.Returns(Sel(at));
    _player.Entity.Controls.HandUse = EnumHandInteract.HeldItemInteract;

    RaiseHand(EnumHandInteractNw.StartHeldItemUse);
    _world.AdvanceBlockEntityTime(2000);
    RaiseHand(EnumHandInteractNw.StopHeldItemUse);

    JObject body = (JObject)LastStep()["use"]!;
    Assert.Equal(2.0, (double)body["seconds"]!);
    Assert.Equal([0, -1, 0], body["at"]!.Select(v => (int)v));
  }

  [Fact]
  public void Stop_control_arrives_after_every_entry_and_carries_the_tick_summary()
  {
    Begin();
    _world.AdvanceBlockEntityTime(300);
    _world.Api.Event.AfterActiveSlotChanged += Raise.Event<
      Action<IServerPlayer, ActiveSlotChangeEventArgs>
    >(_player, new ActiveSlotChangeEventArgs(0, 1));

    _system.Stop(_player);

    List<object> sent = _channels.SentToClients.ToList();
    var control = Assert.IsType<RecorderControlPacket>(sent[^1]);
    Assert.Equal(RecorderOp.Stop, control.Op);
    Assert.Equal(_id, control.RecordingId);
    Assert.Single(
      sent.OfType<RecorderControlPacket>(),
      c => c.Op == RecorderOp.Stop
    );
    Assert.Equal(
      3,
      (int)JObject.Parse(control.HeaderJson)["tick"]!["samples"]!
    );
    Assert.Equal(
      100.0,
      (double)JObject.Parse(control.HeaderJson)["tick"]!["meanMs"]!
    );
    string[] kinds = Entries()
      .Select(e => (string)e["kind"]!)
      .Where(kind => kind != "config")
      .ToArray();
    Assert.Equal(["schematic", "action", "stop", "schematic"], kinds);
  }

  [Fact]
  public void Disconnect_drops_the_state_and_stops_recording()
  {
    Begin();

    _world.Api.Event.PlayerDisconnect += Raise.Event<PlayerDelegate>(_player);
    int before = _channels.SentToClients.Count;
    RaisePlaced(Sel(new BlockPos(101, 64, 200)));

    Assert.False(_system.IsRecording(_player));
    Assert.Equal(before, _channels.SentToClients.Count);
  }

  [Fact]
  public void Hooks_are_released_when_the_last_recording_stops()
  {
    Begin();
    Put(new BlockPos(101, 64, 200), "iiex:anvil-iron");
    _system.Stop(_player);
    int before = _channels.SentToClients.Count;

    RaisePlaced(Sel(new BlockPos(101, 64, 200)));
    _world.AdvanceBlockEntityTime(500);

    Assert.Equal(before, _channels.SentToClients.Count);
    Assert.Empty(_world.TickListenerIds());
  }

  [Fact]
  public void Interact_on_a_block_entity_carries_the_tree_as_the_action_left_it()
  {
    Begin();
    var at = new BlockPos(101, 64, 200);
    var be = new CounterEntity { Count = 1 };
    Put(at, "iiex:lathe", be);
    _player.Entity.Controls.HandUse = EnumHandInteract.BlockInteract;

    RaiseUsed(Sel(at));
    be.Count = 7;
    _player.Entity.Controls.HandUse = EnumHandInteract.None;
    _world.AdvanceBlockEntityTime(100);

    Assert.Equal(7, (int)Last("action")["result"]!["tree"]!["count"]!);
  }

  [Fact]
  public void A_tree_that_will_not_save_is_written_as_treeError_and_recording_goes_on()
  {
    Begin();
    var at = new BlockPos(101, 64, 200);
    Put(at, "iiex:lathe", new CounterEntity { Fail = true });

    RaisePlaced(Sel(at));

    JObject result = (JObject)Last("action")["result"]!;
    Assert.NotNull(result["treeError"]);
    Assert.Null(result["tree"]);
    RaisePlaced(Sel(at));
    Assert.Equal(2, Entries().Count(e => (string?)e["kind"] == "action"));
  }

  [Fact]
  public void An_entry_over_the_part_limit_is_sent_in_parts_and_joins_whole()
  {
    Begin();
    var at = new BlockPos(101, 64, 200);
    string pad = new('p', RecorderEntryPacket.MaxPartChars + 10);
    Put(at, "iiex:lathe", new CounterEntity { Pad = pad });

    int before = _channels.SentToClients.Count;

    RaisePlaced(Sel(at));

    RecorderEntryPacket[] parts = _channels
      .SentToClients.Skip(before)
      .OfType<RecorderEntryPacket>()
      .ToArray();
    Assert.Equal(2, parts.Length);
    Assert.All(parts, p => Assert.Equal(2, p.Parts));
    Assert.Equal(pad, (string?)Last("action")["result"]!["tree"]!["pad"]);
  }

  [Fact]
  public void Mark_writes_a_numbered_entry_then_a_mark_control()
  {
    Begin();

    int first = _system.Mark(_player, "first");
    int second = _system.Mark(_player, "second");

    Assert.Equal([1, 2], new[] { first, second });
    JObject mark = Last("mark");
    Assert.Equal(2, (int)mark["n"]!);
    Assert.Equal("second", (string?)mark["note"]);
    Assert.Equal(
      RecorderOp.Mark,
      Assert.IsType<RecorderControlPacket>(_channels.SentToClients[^1]).Op
    );
  }

  [Fact]
  public void A_second_start_and_a_stop_with_none_are_refused()
  {
    Assert.Throws<InvalidOperationException>(() => _system.Stop(_player));
    Assert.Throws<InvalidOperationException>(() => _system.Mark(_player, ""));
    Begin();

    Assert.Throws<InvalidOperationException>(() =>
      _system.Start(_player, "all")
    );
  }

  // Fails when a Warning is recorded in touched mode.
  [Fact]
  public void A_server_warning_is_recorded_in_all_mode_only()
  {
    _world.Log.Expect(EnumLogType.Warning, "ring jammed");
    _player.HasPrivilege(Privilege.controlserver).Returns(true);
    Begin("all");
    _world.Api.Logger.Warning("ring jammed at {0}", 3);
    _world.Api.Logger.Notification("only a notice");
    _system.Stop(_player);

    JObject log = Last("log");
    Assert.Equal("Warning", (string?)log["level"]);
    Assert.Equal("ring jammed at 3", (string?)log["message"]);
    Assert.Single(Entries(), e => (string?)e["kind"] == "log");

    Begin("touched");
    _world.Api.Logger.Warning("ring jammed at {0}", 4);
    _system.Stop(_player);

    Assert.DoesNotContain(Entries(), e => (string?)e["kind"] == "log");
  }

  // Fails when the controlserver check is skipped, or read after the start instead of at it.
  [Fact]
  public void A_server_warning_is_recorded_only_for_a_player_with_controlserver_at_the_start()
  {
    _world.Log.Expect(EnumLogType.Warning, "ring jammed");
    _player.HasPrivilege(Privilege.controlserver).Returns(false);
    Begin("all");
    _player.HasPrivilege(Privilege.controlserver).Returns(true);
    _world.Api.Logger.Warning("ring jammed at {0}", 3);
    _system.Stop(_player);

    Assert.DoesNotContain(Entries(), e => (string?)e["kind"] == "log");

    Begin("all");
    _player.HasPrivilege(Privilege.controlserver).Returns(false);
    _world.Api.Logger.Warning("ring jammed at {0}", 4);
    _system.Stop(_player);

    JObject log = Last("log");
    Assert.Equal("ring jammed at 4", (string?)log["message"]);
  }

  // Fails when OnLogged writes on the logging thread, or when the tick does not drain the queue.
  [Fact]
  public async System.Threading.Tasks.Task A_warning_from_another_thread_is_written_on_the_next_tick()
  {
    _world.Log.Expect(EnumLogType.Warning, "jammed off thread");
    _player.HasPrivilege(Privilege.controlserver).Returns(true);
    Begin("all");

    await System.Threading.Tasks.Task.Run(() =>
      _world.Api.Logger.Warning("jammed off thread")
    );

    Assert.DoesNotContain(Entries(), e => (string?)e["kind"] == "log");
    _world.FireBlockEntityTicks(0.1f);
    JObject log = Last("log");
    Assert.Equal("Warning", (string?)log["level"]);
    Assert.Equal("jammed off thread", (string?)log["message"]);
  }

  // Fails when a throwing start leaves the recording registered.
  [Fact]
  public void A_start_that_throws_leaves_nothing_recording_and_the_command_says_so()
  {
    _world.Log.Expect(
      EnumLogType.Error,
      "Play recording server half failed: no world"
    );
    ((IServerWorldAccessor)_world.Api.World).WorldName.Returns<string>(_ =>
      throw new InvalidOperationException("no world")
    );
    var pending = new ExpandedLib.DevTools.RecordPending();
    ExpandedLib.DevTools.RecordSubCommand.DispatchStart(
      _system,
      pending,
      _player,
      null,
      true,
      0,
      "en"
    );

    TextCommandResult result =
      ExpandedLib.DevTools.RecordSubCommand.DispatchStart(
        _system,
        pending,
        _player,
        "all",
        true,
        0,
        "en"
      );

    Assert.Equal(EnumCommandStatus.Success, result.Status);
    Assert.Contains("command-record-failed", result.StatusMessage);
    Assert.False(_system.IsRecording(_player));
    Put(Origin, "game:rock-granite");
    RaisePlaced(Sel(Origin));
    Assert.Empty(_channels.SentToClients);
  }

  // Fails when a throwing stop leaves the recording registered.
  [Fact]
  public void A_stop_that_throws_is_logged_and_ends_the_server_half()
  {
    _world.Log.Expect(
      EnumLogType.Error,
      "Play recording server half failed: clock"
    );
    Begin("all");
    _world.Api.ObjectCache["exlib:recordingclock"] =
      (Func<long>)(() => throw new InvalidOperationException("clock"));

    string? failure = _system.Stop(_player);

    Assert.Equal("clock", failure);
    Assert.False(_system.IsRecording(_player));
  }
}
#endif
