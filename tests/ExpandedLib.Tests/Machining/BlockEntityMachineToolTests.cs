using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Networks;
using ExpandedLib.Structures;
using ExpandedLib.Testing;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests.Machining;

/// <summary>The machine-tool host: its tick in game seconds, its state, its slots and its place on a real mpshaft run.</summary>
public sealed class BlockEntityMachineToolTests : System.IDisposable {
  // 822 W at 10 rad/s is 82.2 N*m; the job declares 140 MJ, which takes sqrt(140e6 / 822 / 30) / 10 real seconds
  // at 30 game seconds each, and the run is credited against that many joules.
  private const float PeriodJoules = 140_000_000f;
  private static readonly double Joules =
    30d * 822d * System.Math.Sqrt(PeriodJoules / 822d / 30d) / 10d;
  private static readonly MachineKind Lathe = new(
    "test:lathe",
    10f,
    5f,
    [],
    [new MachineKindStep("turn", CutMotion.Rotary, 822f, "cutter", null, null)],
    MachineFeed.Self
  );

  private static readonly MachineKind HeldLathe = Lathe with {
    Code = "test:heldlathe",
    Feed = MachineFeed.Held,
  };

  private class Host : BlockEntityMachineTool {
    public MachineKind? KindIs = Lathe;
    public MpRunReading Drive = new(10f, 1000f);
    public bool OnRun;
    public bool Gate = true;
    public bool BuiltYet = true;
    public readonly List<bool> Dirtied = [];
    public readonly List<string?> Done = [];
    public readonly MachiningJobRegistry JobSet = new();
    public readonly MachineKindRegistry KindSet = new();
    public readonly CuttingMaterialRegistry MaterialSet =
      MachiningTestData.MaterialRegistry(MachiningTestData.Materials);

    protected override MachineKind? Kind => KindIs;

    protected override MachiningJobRegistry Jobs => JobSet;

    protected override CuttingMaterialRegistry Materials => MaterialSet;

    protected override MachineKindRegistry Kinds => KindSet;

    protected override bool BeforeCut(float dt) => Gate;

    protected override bool IsBuilt => BuiltYet;

    protected override void OnJobDone(MachiningJob job) =>
      Done.Add(
        $"{job.Output}@{Inventory[WorkSlot].Itemstack?.Collectible.Code}"
      );

    protected override MpRunReading ReadDrive() =>
      OnRun ? base.ReadDrive() : Drive;

    public override void MarkDirty(
      bool redrawOnClient = false,
      IPlayer? skipPlayer = null
    ) {
      Dirtied.Add(redrawOnClient);
      base.MarkDirty(redrawOnClient, skipPlayer);
    }

    public void Join(BlockNetworkModSystem networks) =>
      NetworkSystem = networks;
  }

  private sealed class DrivenHost : Host, IMpEnergyProducer, IMpEnergyStorage {
    public float Inertia => 10f;

    public float DriveTorque(float speed) => 1000f * (1f - speed / 20f);

    public float DriveSlope(float speed) => -50f;
  }

  private sealed class OffCellHost(BlockPos drive) : Host {
    protected override BlockPos DriveCell => drive;
  }

  private readonly TestWorld _w = new();
  private readonly Item _cutter;
  private readonly Item _chips;
  private int _blockId = 700;

  public BlockEntityMachineToolTests() {
    TestLang.Init();
    _w.Calendar.SpeedOfTime.Returns(60f);
    _w.Calendar.CalendarSpeedMul.Returns(0.5f);
    _w.RegisterNetwork("mpshaft", sys => new MpShaftNetwork(sys));
    _w.RegisterItem("test:blank");
    _w.RegisterItem("test:blank2");
    _w.RegisterItem("test:turned");
    _w.RegisterItem("test:other");
    _w.RegisterItem("test:fixture");
    _w.RegisterItem("test:fixture2");
    _w.RegisterItem("test:spent");
    _chips = _w.RegisterItem("test:chips");
    _chips.MaxStackSize = 8;
    _cutter = _w.RegisterItem("test:cutter");
    _cutter.Durability = 3;
    _cutter.Attributes = new JsonObject(
      JObject.FromObject(MachineTool.Tier(2, "cutter", "test:spent", 1))
    );
  }

  public void Dispose() => _w.Dispose();

  private MachiningJob Job(
    string input = "test:blank",
    string output = "test:turned",
    int minTier = 0,
    string? fixture = null,
    params MachiningByproduct[] byproducts
  ) {
    MachiningJob job = MachiningTestData.Job(
      "turn",
      input,
      output,
      material: "castiron"
    ) with {
      MinTier = minTier,
      Fixture = fixture,
      Byproducts = byproducts,
      Energy = PeriodJoules,
    };
    job.RemovedKg = 1f;
    job.ResolvedMaterial = "castiron";
    return job;
  }

  private Host Machine(
    MachineKind? kind = null,
    bool tool = true,
    string piece = "test:blank",
    Block? block = null,
    BlockPos? at = null,
    params MachiningJob[] jobs
  ) {
    var host = new Host { KindIs = kind ?? Lathe };
    host.JobSet.Contribute(
      MachiningTestData.Set(jobs.Length == 0 ? [Job()] : jobs)
    );
    BlockPos pos = at ?? new(_blockId, 0, 0);
    _w.Place(
      pos,
      block
        ?? TestBlocks.Configure(new Block(), $"test:lathe{_blockId}", _blockId),
      host
    );
    _blockId++;
    _w.Initialize(host);
    if (tool)
      host.Inventory[BlockEntityMachineTool.ToolSlot].Itemstack = new ItemStack(
        _cutter
      );
    if (piece.Length > 0)
      host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
        _w.GetItem(new AssetLocation(piece))!
      );
    return host;
  }

  private string? Piece(Host host) =>
    host.Inventory[BlockEntityMachineTool.WorkSlot]
      .Itemstack?.Collectible.Code.ToString();

  private void Second(int times = 1) {
    for (int i = 0; i < times; i++) {
      _w.FireBlockEntityTicks(1f);
    }
  }

  private void Turn(MpShaftNetwork run, int ticks) {
    for (int i = 0; i < ticks; i++)
      run.OnTick(_w.Accessor, 0.2f, _w.Networks);
  }

  private static string Chips(Host host) =>
    host.Inventory[BlockEntityMachineTool.ChipsSlot] is { Itemstack: { } s }
      ? $"{s.Collectible.Code}x{s.StackSize}"
      : "";

  private MachiningJob Clipped() => Job() with { Clip = "feed" };

  // Fails when the fraction of the mounted clip is fixed instead of following the cut's progress.
  [Fact]
  public void The_mounted_clip_follows_the_cut() {
    Host host = Machine(jobs: Clipped());
    Assert.True(host.TryStart());

    Assert.Equal(("feed", 0f), host.MountClip);
    Second(3);

    (string Clip, float Fraction)? mounted = host.MountClip;
    Assert.Equal("feed", mounted!.Value.Clip);
    Assert.Equal((float)(3 * 24660d / Joules), mounted.Value.Fraction, 3);
  }

  // Fails when the finished piece's clip is held at the start instead of the end.
  [Fact]
  public void A_finished_piece_holds_its_clip_at_the_end() {
    Host host = Machine(jobs: Clipped());
    Assert.True(host.TryStart());

    Second(8);

    Assert.Equal("test:turned", Piece(host));
    Assert.Equal(("feed", 1f), host.MountClip);
  }

  // Fails when a piece whose jobs name no clip, or an empty work slot, reports one.
  [Fact]
  public void A_mount_with_no_clip_reports_none() {
    Host plain = Machine();
    Host empty = Machine(piece: "", jobs: Clipped());

    Assert.Null(plain.MountClip);
    Assert.Null(empty.MountClip);
  }

  // Fails when progress counts the tick's real seconds instead of the game seconds the calendar moved.
  [Fact]
  public void The_cut_counts_game_seconds_and_finishes_on_the_eighth_second() {
    Host host = Machine();
    Assert.True(host.TryStart());

    Second(7);
    Assert.Equal("test:blank", Piece(host));
    Assert.Equal(7 * 24660d / Joules, host.Progress, 4);

    Second();
    Assert.Equal("test:turned", Piece(host));
    Assert.Equal(0d, host.Progress);
  }

  // Fails when the work slot's change or the cut's completion syncs without asking the client to redraw, or progress alone asks for one.
  [Fact]
  public void The_client_redraws_when_the_drawn_piece_changes_and_not_for_progress() {
    Host host = Machine();
    host.Dirtied.Clear();
    Assert.True(host.TryStart());

    Second(3);
    Assert.NotEmpty(host.Dirtied);
    Assert.DoesNotContain(true, host.Dirtied);

    host.Dirtied.Clear();
    Second(5);
    Assert.Equal("test:turned", Piece(host));
    Assert.True(host.Dirtied.Contains(true), "completion");

    host.Dirtied.Clear();
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:blank"))!
    );
    host.Inventory[BlockEntityMachineTool.WorkSlot].MarkDirty();
    Assert.True(host.Dirtied.Contains(true), "slot swap");

    host.Dirtied.Clear();
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:blank2"))!
    );
    Second();
    Assert.True(host.Dirtied.Contains(true), "tick sees the swap");
  }

  // Fails when a change to the tool slot is not sent to the client.
  [Fact]
  public void A_tool_slot_change_syncs_to_the_client() {
    Host host = Machine(tool: false);
    host.Dirtied.Clear();

    host.Inventory[BlockEntityMachineTool.ToolSlot].Itemstack = new ItemStack(
      _cutter
    );
    host.Inventory[BlockEntityMachineTool.ToolSlot].MarkDirty();

    Assert.Contains(true, host.Dirtied);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);
    Host twin = Machine(tool: false);
    twin.FromTreeAttributes(tree, _w.World);
    Assert.False(twin.Inventory[BlockEntityMachineTool.ToolSlot].Empty);
  }

  // Fails when taking the chips is not sent to the client.
  [Fact]
  public void Taking_chips_syncs_to_the_client() {
    Host host = Machine();
    host.Inventory[BlockEntityMachineTool.ChipsSlot].Itemstack = new ItemStack(
      _chips,
      4
    );
    host.Dirtied.Clear();

    host.Inventory[BlockEntityMachineTool.ChipsSlot].Itemstack = null;
    host.Inventory[BlockEntityMachineTool.ChipsSlot].MarkDirty();

    Assert.Contains(true, host.Dirtied);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);
    Host twin = Machine();
    twin.Inventory[BlockEntityMachineTool.ChipsSlot].Itemstack = new ItemStack(
      _chips,
      4
    );
    twin.FromTreeAttributes(tree, _w.World);
    Assert.True(twin.Inventory[BlockEntityMachineTool.ChipsSlot].Empty);
  }

  private double OneSecond => 24660d / Joules;

  // Fails when the cut tick ignores the holds: a lapsed hold goes on cutting.
  [Fact]
  public void A_held_kind_cuts_only_while_held() {
    Host host = Machine(HeldLathe);
    Second(2);
    Assert.Equal(0d, host.Progress);
    Assert.False(host.IsRunning);

    host.Hold("a");
    host.Hold("b");
    Second();
    Assert.Equal(OneSecond, host.Progress, 4);

    host.Hold("b");
    host.Release("a");
    Assert.True(host.IsRunning);
    Second();
    Assert.Equal(2 * OneSecond, host.Progress, 4);

    Second(2);
    Assert.Equal(2 * OneSecond, host.Progress, 4);
    Assert.False(host.IsRunning);
    Assert.Equal(0f, host.LoadTorque(5f));
    Assert.Equal(5f, host.StandingNm);
  }

  // Fails when the lapse check is removed: a hold nobody refreshes holds the cut for good.
  [Fact]
  public void A_hold_lapses_after_a_second_without_a_step() {
    Host host = Machine(HeldLathe);
    host.Hold("a");

    Second();
    host.Hold("a");
    Second();
    Assert.Equal(2 * OneSecond, host.Progress, 4);
    Assert.True(host.IsRunning);

    Second(3);

    Assert.Equal(2 * OneSecond, host.Progress, 4);
    Assert.False(host.IsRunning);
  }

  // Fails when Release zeroes the joules.
  [Fact]
  public void Release_keeps_the_progress() {
    Host host = Machine(HeldLathe);
    host.Hold("a");
    Second();
    double cut = host.Progress;
    Assert.True(cut > 0d);

    host.Release("a");
    Second(2);

    Assert.Equal(cut, host.Progress, 6);
    Assert.False(host.IsRunning);
  }

  // Fails when TryStart ignores the feed and a held kind starts itself.
  [Fact]
  public void A_held_kind_refuses_TryStart() {
    Host host = Machine(HeldLathe);

    Assert.False(host.TryStart());
    Second(2);

    Assert.False(host.IsRunning);
    Assert.Equal(0d, host.Progress);
  }

  // Fails when a saved toolRunning credits the first tick after a load.
  [Fact]
  public void A_loaded_held_machine_starts_stopped() {
    Host host = Machine(HeldLathe);
    host.Hold("a");
    Second();
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);
    Host reloaded = Machine(HeldLathe);
    reloaded.FromTreeAttributes(tree, _w.World);
    Assert.True(reloaded.IsRunning);
    double saved = reloaded.Progress;

    Second();

    Assert.Equal(saved, reloaded.Progress, 6);
    Assert.False(reloaded.IsRunning);
  }

  // Fails when IsCutting follows IsRunning: a held machine on a stopped shaft or with no cutter is running and not cutting.
  [Fact]
  public void Is_cutting_only_while_credit_flows() {
    Host host = Machine(HeldLathe);
    Assert.False(host.IsCutting);
    host.Hold("a");
    Second();
    Assert.True(host.IsCutting);

    host.Hold("a");
    host.Drive = new MpRunReading(0f, 1000f);
    Second();
    Assert.True(host.IsRunning);
    Assert.False(host.IsCutting);

    host.Hold("a");
    host.Drive = new MpRunReading(10f, 1000f);
    Second();
    Assert.True(host.IsCutting);

    host.Release("a");
    Assert.False(host.IsCutting);
  }

  // Fails when OnCutTick does not call BeforeCut: a refused tick still credits and IsCutting stays true.
  [Fact]
  public void A_refused_tick_credits_nothing_and_does_not_cut() {
    Host host = Machine(HeldLathe);
    host.Hold("a");
    Second();
    Assert.True(host.IsCutting);
    double credited = host.Progress;

    host.Gate = false;
    host.Hold("a");
    Second();
    Assert.Equal(credited, host.Progress);
    Assert.False(host.IsCutting);
    Assert.True(host.IsRunning);
  }

  // Fails when a self kind needs a hold, or a hold engages it.
  [Fact]
  public void A_self_kind_still_starts_and_stops() {
    Host host = Machine();
    host.Hold("a");
    Assert.False(host.IsRunning);

    Assert.True(host.TryStart());
    Second();
    Assert.Equal(OneSecond, host.Progress, 4);

    host.Stop();
    Second();
    Assert.Equal(OneSecond, host.Progress, 4);
    Assert.False(host.IsRunning);
  }

  // Fails when a piece swapped mid-cut keeps the joules the first one was paid.
  [Fact]
  public void A_swapped_piece_starts_its_cut_over() {
    Host host = Machine(jobs: [Job(), Job("test:blank2")]);
    host.TryStart();
    Second(3);

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:blank2"))!
    );
    Second();

    Assert.Equal(24660d / Joules, host.Progress, 4);
  }

  [Fact]
  public void A_piece_with_no_job_runs_idle_and_says_no_job_here() {
    Host host = Machine(piece: "test:other");
    host.KindSet.Contribute(MachineKindSet(Lathe));
    var borer = Lathe with {
      Code = "test:borer",
      Steps = [new("bore", CutMotion.Rotary, 500f, "cutter", null, null)],
    };
    host.KindSet.Contribute(MachineKindSet(borer));
    host.JobSet.Contribute(
      MachiningTestData.Set(
        MachiningTestData.Job("bore", "test:other", "test:turned")
      )
    );
    host.TryStart();

    Second(2);

    Assert.Equal(0d, host.Progress);
    Assert.Equal("test:other", Piece(host));
    Assert.Contains("machine-tool-info-nojob", host.InfoLine());
    Assert.Equal(0f, host.LoadTorque(5f));
  }

  // Fails when a job that never resolved still finishes, or loads the shaft, on a tick that costs nothing.
  [Fact]
  public void An_unresolved_job_neither_cuts_nor_loads_the_shaft() {
    MachiningJob unresolved = Job() with { Energy = null };
    unresolved.RemovedKg = 0f;
    unresolved.ResolvedMaterial = null;
    Host host = Machine(jobs: unresolved);
    host.TryStart();

    Second(3);

    Assert.Equal("test:blank", Piece(host));
    Assert.Equal(0f, host.LoadTorque(5f));
  }

  // Fails when progress is reset only by a tick, so a piece swapped while the machine stands keeps the old joules.
  [Fact]
  public void A_piece_swapped_while_stopped_starts_from_nothing() {
    Host host = Machine(jobs: [Job(), Job("test:blank2")]);
    host.TryStart();
    Second(3);
    host.Stop();
    Assert.True(host.Progress > 0d);

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:blank2"))!
    );
    host.Inventory[BlockEntityMachineTool.WorkSlot].MarkDirty();

    Assert.Equal(0d, host.Progress);
  }

  // Fails when a piece the machine made reads as one it will not take.
  [Fact]
  public void A_finished_piece_says_it_is_done_and_a_foreign_one_says_no_job() {
    Host host = Machine(piece: "test:turned");

    Assert.Contains("machine-tool-info-done", host.InfoLine());

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:other"))!
    );

    Assert.Contains("machine-tool-info-nojob", host.InfoLine());
  }

  // Fails when the machine writes an info line its block's infoLines do not declare.
  [Fact]
  public void A_machine_prints_only_the_info_line_its_block_declares() {
    Block block = TestBlocks.Configure(new Block(), "test:lathedeclared", 9500);
    Host host = Machine(piece: "test:turned", block: block);
    Assert.Contains("machine-tool-info-done", host.InfoLine());

    block.Attributes = new JsonObject(
      new JObject {
        ["infoLines"] = new JArray("exlib:machine-tool-info-cutting"),
      }
    );

    Assert.Null(host.InfoLine());
  }

  [Fact]
  public void A_piece_no_machine_works_says_so() {
    Host host = Machine(piece: "test:other");

    Assert.Contains("machine-tool-info-nojob", host.InfoLine());
  }

  // Fails when the joules are left out of the declared state.
  [Fact]
  public void Joules_survive_a_tree_round_trip() {
    Host host = Machine();
    host.TryStart();
    Second(3);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);

    Host reloaded = Machine(tool: true, piece: "test:blank");
    reloaded.FromTreeAttributes(tree, _w.World);

    Assert.True(reloaded.IsRunning);
    Assert.Equal(3 * 24660d / Joules, reloaded.Progress, 4);
  }

  // Fails when the unloaded span is credited on reload: the calendar moved, no tick ran.
  [Fact]
  public void A_reload_credits_nothing_for_the_unloaded_span() {
    Host host = Machine();
    host.TryStart();
    Second(1);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);
    Host reloaded = Machine();
    reloaded.FromTreeAttributes(tree, _w.World);

    _w.AdvanceHours(5d);
    Assert.Equal(24660d / Joules, reloaded.Progress, 4);

    _w.FireBlockEntityTicks(1f);
    Assert.Equal(2 * 24660d / Joules, reloaded.Progress, 4);
    Assert.Equal("test:blank", Piece(reloaded));
  }

  // Fails when a calendar jump is credited as the hours it moved instead of the one tick that ran.
  [Fact]
  public void A_time_jump_credits_one_tick() {
    Host host = Machine();
    host.TryStart();
    Second(1);

    _w.AdvanceHours(5d);
    _w.FireBlockEntityTicks(1f);

    Assert.Equal(2 * 24660d / Joules, host.Progress, 4);
    Assert.Equal("test:blank", Piece(host));
  }

  // Fails when the credit is a fixed 30 game seconds a real second and the calendar's speed is not read.
  [Fact]
  public void Sleep_speeds_the_cut() {
    Host host = Machine();
    host.TryStart();
    _w.Calendar.SpeedOfTime.Returns(120f);

    Second(1);

    Assert.Equal(2 * 24660d / Joules, host.Progress, 4);
  }

  // Fails when a world with no calendar is credited at a default speed.
  [Fact]
  public void No_calendar_credits_nothing() {
    Host host = Machine();
    host.TryStart();
    _w.World.Calendar.Returns((IGameCalendar)null!);

    Second(2);

    Assert.Equal(0d, host.Progress);
  }

  // Fails when a tick on no run is credited, or the next live tick is credited more than its own seconds.
  [Fact]
  public void A_tick_on_no_run_credits_nothing_and_the_next_live_tick_credits_one_tick() {
    Host host = Machine();
    host.TryStart();
    host.Drive = MpRunReading.None;

    Second(3);
    Assert.Equal(0d, host.Progress);

    host.Drive = new MpRunReading(10f, 1000f);
    Second();
    Assert.Equal(24660d / Joules, host.Progress, 4);
  }

  [Fact]
  public void A_stopped_machine_credits_nothing() {
    Host host = Machine();

    Second(2);
    host.TryStart();
    host.Stop();
    host.Stop();
    Second(2);

    Assert.Equal(0d, host.Progress);
    Assert.False(host.IsRunning);
  }

  // Fails when the wear, the byproducts or the spent drop are skipped at completion.
  [Fact]
  public void A_finished_cut_wears_the_tool_and_leaves_chips() {
    Host host = Machine(
      jobs: Job(byproducts: [new MachiningByproduct("test:chips", 2)])
    );
    host.TryStart();

    Second(8);

    Assert.Equal("test:chipsx2", Chips(host));
    ItemStack tool = host.Inventory[BlockEntityMachineTool.ToolSlot].Itemstack;
    Assert.Equal(2, _cutter.GetRemainingDurability(tool));
  }

  // Fails when the spent drop is lost instead of dropped at the block while the chips are taken by another item.
  [Fact]
  public void A_worn_out_tool_drops_its_spent_item_at_the_block_when_the_chips_hold_another() {
    Host host = Machine();
    host.Inventory[BlockEntityMachineTool.ChipsSlot].Itemstack = new ItemStack(
      _chips,
      1
    );
    host.Inventory[BlockEntityMachineTool.ToolSlot]
      .Itemstack.Attributes.SetInt("durability", 1);
    host.TryStart();

    Second(8);

    Assert.Null(host.Inventory[BlockEntityMachineTool.ToolSlot].Itemstack);
    Assert.Equal(
      "test:spent",
      _w.Spawns.Single().Stack.Collectible.Code.ToString()
    );
  }

  // Fails when a full chips slot does not hold the cut back.
  [Fact]
  public void Byproducts_that_do_not_fit_the_chips_stop_the_cut() {
    Host host = Machine(
      jobs: Job(byproducts: [new MachiningByproduct("test:chips", 3)])
    );
    host.Inventory[BlockEntityMachineTool.ChipsSlot].Itemstack = new ItemStack(
      _chips,
      7
    );
    host.TryStart();

    Second(2);

    Assert.Equal(MachineCutVerdict.ChipsFull, host.Verdict);
    Assert.Equal(0d, host.Progress);
    Assert.Contains("machine-tool-info-chips", host.InfoLine());
  }

  [Fact]
  public void Byproducts_of_two_items_cannot_share_one_chips_slot() {
    Host host = Machine(
      jobs: Job(
        byproducts:
        [
          new MachiningByproduct("test:chips", 1),
          new MachiningByproduct("test:spent", 1),
        ]
      )
    );
    host.TryStart();

    Second();

    Assert.Equal(MachineCutVerdict.ChipsFull, host.Verdict);
  }

  [Fact]
  public void Chips_of_another_item_hold_the_cut_back_even_when_there_is_room() {
    Host host = Machine(
      jobs: Job(byproducts: [new MachiningByproduct("test:chips", 1)])
    );
    host.Inventory[BlockEntityMachineTool.ChipsSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:spent"))!,
      1
    );
    host.TryStart();

    Second();

    Assert.Equal(MachineCutVerdict.ChipsFull, host.Verdict);
  }

  [Fact]
  public void A_stopped_drive_names_no_drive_and_credits_nothing() {
    Host host = Machine();
    host.Drive = new MpRunReading(0f, 1000f);
    host.TryStart();

    Second(2);

    Assert.Equal(MachineCutVerdict.NoDrive, host.Verdict);
    Assert.Equal(0d, host.Progress);
    Assert.Contains("machine-tool-info-nodrive", host.InfoLine());
  }

  // Fails when a machine not cutting is judged as if its drive turned (mutant: InfoEntry evaluates at speed 1 again),
  // or the tick reads the drive only with the work slot empty.
  [Fact]
  public void A_released_machine_on_a_still_drive_reads_no_drive() {
    Host host = Machine(HeldLathe);
    Second();
    Assert.Contains("machine-tool-info-held", host.InfoLine());

    host.Drive = new MpRunReading(0f, 1000f);
    Second();

    Assert.Contains("machine-tool-info-nodrive", host.InfoLine());
  }

  // Fails when a turning drive gives no drive line or a still one keeps it, or the synced reading is signed or
  // stale (mutant: OnCutTick stores the speed and torque only when the drive starts or stops).
  [Fact]
  public void A_turning_drive_reads_its_speed_and_spare_torque() {
    Host host = Machine();
    host.Drive = new MpRunReading(-10f, 1000f);
    Second();
    Assert.Contains("machine-tool-info-drive", host.DriveLine());

    host.Drive = new MpRunReading(-12f, 640f);
    Second();
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);
    Assert.Equal(12f, tree.GetFloat("toolDriveRadS"));
    Assert.Equal(640f, tree.GetFloat("toolDriveNm"));

    host.Drive = new MpRunReading(0f, 1000f);
    Second();
    Assert.Null(host.DriveLine());
  }

  [Fact]
  public void The_tool_verdicts_reach_the_block_info() {
    Host noTool = Machine(tool: false);
    Assert.Contains("machine-tool-info-notool", noTool.InfoLine());

    Host tier = Machine(jobs: Job(minTier: 3));
    Assert.Contains("machine-tool-info-tier", tier.InfoLine());

    Host wrong = Machine();
    Item bit = _w.RegisterItem("test:bit");
    bit.Attributes = new JsonObject(
      JObject.FromObject(MachineTool.Tier(2, "bit"))
    );
    wrong.Inventory[BlockEntityMachineTool.ToolSlot].Itemstack = new ItemStack(
      bit
    );
    Assert.Contains("machine-tool-info-wrongtool", wrong.InfoLine());

    Host stopped = Machine();
    Second();
    Assert.Contains("machine-tool-info-stopped", stopped.InfoLine());

    Host cutting = Machine();
    cutting.TryStart();
    Second();
    Assert.Contains("machine-tool-info-cutting", cutting.InfoLine());

    Assert.Null(Machine(piece: "").InfoLine());
  }

  // Fails when an empty driven machine names the wrong wants or keeps them once the drive stands (mutants: the tick
  // skips the empty slot's drive read; WaitsFor ignores the drive, the fitted tool or the feed).
  [Fact]
  public void An_empty_machine_on_a_turning_drive_names_what_it_waits_for() {
    Host bare = Machine(tool: false, piece: "");
    Host held = Machine(kind: HeldLathe, piece: "");
    Second();

    Assert.Equal(
      ["exlib:machine-tool-wait-piece", "exlib:machine-tool-wait-tool"],
      bare.WaitsFor()
    );
    Assert.Equal(
      ["exlib:machine-tool-wait-piece", "exlib:machine-tool-wait-hold"],
      held.WaitsFor()
    );
    Assert.Contains("machine-tool-info-empty", bare.InfoLine());

    bare.Drive = new MpRunReading(0f, 1000f);
    Second();
    Assert.Null(bare.WaitsFor());
    Assert.Null(bare.InfoLine());
  }

  private MachiningJob[] Roller() =>
    [
      Job(output: "test:turned", fixture: "test:fixture"),
      Job(output: "test:other", fixture: "test:fixture2"),
      Job(output: "test:blank2", fixture: "test:spent"),
    ];

  private TestPlayer Feeder(string uid, string? diagram = null) {
    TestPlayer player = TestPlayer.Create(_w, uid);
    if (diagram != null)
      player.OffHandSlot.Itemstack = new ItemStack(
        _w.GetItem(new AssetLocation(diagram))!
      );
    return player;
  }

  private void Feed(Host host, TestPlayer player, int seconds) {
    for (int i = 0; i < seconds; i++) {
      host.Hold(player.Player.PlayerUID);
      Second();
    }
  }

  // Fails when a diagram in the off hand does not pick its own job, or a job is picked by position.
  [Theory]
  [InlineData("test:fixture", "test:turned")]
  [InlineData("test:fixture2", "test:other")]
  [InlineData("test:spent", "test:blank2")]
  public void Each_diagram_in_the_off_hand_picks_its_job(
    string diagram,
    string output
  ) {
    Host host = Machine(HeldLathe, jobs: Roller());
    TestPlayer player = Feeder("a", diagram);

    Feed(host, player, 8);

    Assert.Equal(output, Piece(host));
    Assert.Equal(
      diagram,
      player.OffHandSlot.Itemstack.Collectible.Code.ToString()
    );
  }

  // Fails when a missing, unrelated or other-input diagram lets the cut advance or is taken from the hand.
  [Theory]
  [InlineData(null)]
  [InlineData("test:cutter")]
  [InlineData("test:chips")]
  public void No_diagram_a_non_diagram_and_another_inputs_diagram_advance_nothing(
    string? held
  ) {
    MachiningJob[] jobs =
    [
      .. Roller(),
      Job(input: "test:other", output: "test:spent", fixture: "test:chips"),
    ];
    Host host = Machine(HeldLathe, jobs: jobs);
    TestPlayer player = Feeder("a", held);

    Feed(host, player, 3);

    Assert.Equal(0d, host.Progress);
    Assert.Equal(MachineCutVerdict.NoFixture, host.Verdict);
    Assert.Equal("test:blank", Piece(host));
    Assert.Contains("machine-tool-info-nofixture", host.InfoLine());
    Assert.Equal(
      held,
      player.OffHandSlot.Itemstack?.Collectible.Code.ToString()
    );
    Assert.Equal(3, host.DiagramsNeeded().Count);
  }

  // Fails when a press with no diagram in the off hand sends no error, or a held press repeats it.
  [Fact]
  public void A_press_with_no_diagram_sends_one_error_naming_the_diagrams() {
    Host host = Machine(HeldLathe, jobs: Roller());
    TestPlayer player = Feeder("a");

    Feed(host, player, 3);

    player
      .ServerPlayer!.Received(1)
      .SendIngameError(
        "machine-tool-needs-diagram",
        Arg.Any<string>(),
        Arg.Any<object[]>()
      );
    host.Release("a");
    Feed(host, player, 1);
    player
      .ServerPlayer!.Received(2)
      .SendIngameError(
        "machine-tool-needs-diagram",
        Arg.Any<string>(),
        Arg.Any<object[]>()
      );
  }

  // Fails when a press that holds the right diagram, or a one-job input, sends the error.
  [Theory]
  [InlineData("test:fixture", true)]
  [InlineData(null, false)]
  public void A_press_that_needs_no_diagram_sends_no_error(
    string? held,
    bool several
  ) {
    Host host = several
      ? Machine(HeldLathe, jobs: Roller())
      : Machine(HeldLathe, jobs: Job(fixture: "test:fixture"));
    TestPlayer player = Feeder("a", held);

    Feed(host, player, 2);

    player
      .ServerPlayer!.DidNotReceiveWithAnyArgs()
      .SendIngameError(default!, default, default!);
  }

  // Fails when the fixed job is dropped on a save and load, or follows the off hand after the cut began.
  [Fact]
  public void The_fixed_job_survives_a_reload_and_a_changed_off_hand() {
    Host host = Machine(HeldLathe, jobs: Roller());
    TestPlayer player = Feeder("a", "test:fixture");
    Feed(host, player, 2);
    Assert.Empty(host.DiagramsNeeded());

    player.OffHandSlot.Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:fixture2"))!
    );
    Feed(host, player, 1);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);
    Host reloaded = Machine(HeldLathe, jobs: Roller());
    reloaded.FromTreeAttributes(tree, _w.World);
    player.OffHandSlot.Itemstack = null;

    Feed(reloaded, player, 8);

    Assert.Equal("test:turned", Piece(reloaded));
  }

  // Fails when an input with one job waits for its diagram or reads the off hand.
  [Theory]
  [InlineData(null)]
  [InlineData("test:fixture2")]
  public void A_one_job_input_ignores_the_off_hand(string? held) {
    Host host = Machine(HeldLathe, jobs: Job(fixture: "test:fixture"));
    TestPlayer player = Feeder("a", held);

    Feed(host, player, 2);

    Assert.Equal(MachineCutVerdict.Ready, host.Verdict);
    Assert.True(host.Progress > 0d);
    Assert.Empty(host.DiagramsNeeded());
  }

  // Fails when a fixed job asks the next player to hold a diagram too.
  [Fact]
  public void A_second_player_feeds_a_fixed_job_with_no_diagram() {
    Host host = Machine(HeldLathe, jobs: Roller());
    Feed(host, Feeder("a", "test:fixture"), 1);
    double first = host.Progress;
    Assert.True(first > 0d);

    Feed(host, Feeder("b"), 1);

    Assert.True(host.Progress > first);
  }

  // Fails when the standing torque is read only while engaged: an idle machine has no friction on its line.
  [Fact]
  public void The_load_is_the_cut_torque_while_cutting_and_the_standing_torque_whenever_built() {
    Host host = Machine();
    Assert.Equal(0f, host.LoadTorque(5f));
    Assert.Equal(5f, host.StandingNm);

    host.TryStart();

    Assert.Equal(82.2f, host.LoadTorque(0f), 3);
    Assert.Equal(5f, host.StandingNm);
  }

  // Fails when a machine short of its last stage loads its line: IsBuilt ignored.
  [Fact]
  public void A_machine_short_of_its_last_stage_has_no_standing_torque() {
    Host host = Machine();
    host.BuiltYet = false;

    Assert.Equal(0f, host.StandingNm);
  }

  // Fails when the idle tool carries no standing torque: the run it alone sits on keeps the speed it was saved at.
  [Fact]
  public void A_tool_alone_on_a_run_saved_coasting_stops_within_two_seconds() {
    var host = new Host { OnRun = true };
    var at = new BlockPos(0, 0, 0);
    _w.Place(at, TestNetworkBlock.Create("mpshaft", "we", 802), host);
    _w.Initialize(host);
    host.Join(_w.Networks);
    var run = (MpShaftNetwork)_w.NetworkAt(at)!;
    run.RestoreState(new MpShaftRunState(1.556f, 10f));

    Turn(run, 1);
    Assert.False(host.IsRunning);
    Turn(run, 10);

    Assert.Equal(0f, MpRun.Read(_w.Networks, NodeKey.Centre(at)).SpeedRadS, 3);
  }

  [Fact]
  public void A_block_with_no_declared_kind_does_not_start() {
    Host host = Machine();
    host.KindIs = null;

    Assert.False(host.TryStart());
    Assert.Equal(0f, host.LoadTorque(5f));
    Assert.Equal(0f, host.StandingNm);
    Assert.Null(host.InfoLine());
    Assert.Equal(0d, host.Progress);
  }

  [Fact]
  public void A_machine_already_engaged_does_not_start_again() {
    Host host = Machine();

    Assert.True(host.TryStart());
    Assert.False(host.TryStart());
  }

  [Fact]
  public void An_output_that_names_nothing_leaves_the_piece_and_logs() {
    _w.Log.Expect(EnumLogType.Warning, "names no item or block");
    Host host = Machine(jobs: Job(output: "test:missing"));
    host.TryStart();

    Second(8);

    Assert.Equal("test:blank", Piece(host));
    Assert.Equal(0d, host.Progress);
  }

  // Fails when the tool slot takes an item that declares no tool kind, or the work slot takes a stack.
  [Fact]
  public void The_slots_take_what_they_are_for() {
    Host host = Machine();
    var plain = new DummySlot(
      new ItemStack(_w.GetItem(new AssetLocation("test:other"))!)
    );
    var kinded = new DummySlot(new ItemStack(_cutter));

    Assert.False(
      host.Inventory[BlockEntityMachineTool.ToolSlot].CanHold(plain)
    );
    Assert.True(
      host.Inventory[BlockEntityMachineTool.ToolSlot].CanHold(kinded)
    );
    Assert.Equal(
      1,
      host.Inventory[BlockEntityMachineTool.WorkSlot].MaxSlotStackSize
    );
    Assert.Equal(3, host.Inventory.Count);
  }

  // Fails when the host reads the drive at a constant instead of the run: the cut would neither slow nor stall.
  [Fact]
  public void On_a_real_run_the_cut_slows_the_run_and_stalls_past_the_drives_torque() {
    var host = new DrivenHost { OnRun = true };
    host.JobSet.Contribute(MachiningTestData.Set(Job()));
    var at = new BlockPos(0, 0, 0);
    _w.Place(at, TestNetworkBlock.Create("mpshaft", "we", 802), host);
    _w.Initialize(host);
    host.Join(_w.Networks);
    host.Inventory[BlockEntityMachineTool.ToolSlot].Itemstack = new ItemStack(
      _cutter
    );
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:blank"))!
    );
    var run = (MpShaftNetwork)_w.NetworkAt(at)!;

    Turn(run, 300);
    float free = MpRun.Read(_w.Networks, NodeKey.Centre(at)).SpeedRadS;
    host.TryStart();
    Turn(run, 300);
    float cutting = MpRun.Read(_w.Networks, NodeKey.Centre(at)).SpeedRadS;

    Assert.True(free > 15f, $"free={free}");
    Assert.True(cutting < free - 1f);
    Assert.True(cutting > 0f);

    Second();
    Assert.Equal(82.2d * cutting * 30d / Joules, host.Progress, 4);

    host.KindIs = Lathe with {
      Steps = [new("turn", CutMotion.Rotary, 40000f, "cutter", null, null)],
    };
    Turn(run, 300);
    Assert.Equal(0f, MpRun.Read(_w.Networks, NodeKey.Centre(at)).SpeedRadS, 3);
  }

  private Host OnClient(BlockPos at, bool block) {
    var host = new Host {
      KindIs = Lathe with {
        Spindle = new MachineSpindle(EnumAxis.Y, Vector3.Zero, 90f),
      },
    };
    host.Pos = at.Copy();
    if (block)
      _w.Place(
        at,
        TestBlocks.Configure(new Block(), $"test:lathe{_blockId}", _blockId++),
        host
      );
    host.Initialize(_w.ClientApi);
    return host;
  }

  // Fails when the piece renderer is registered whatever the cell holds: a late update makes the entity over air.
  [Fact]
  public void An_entity_over_air_on_the_client_registers_no_renderer() {
    int before = _w.ClientRendererCount;

    OnClient(new BlockPos(40, 0, 0), block: false);

    Assert.Equal(before, _w.ClientRendererCount);
  }

  // Fails when the renderer is never registered: the check above would pass on a machine that draws nothing.
  [Fact]
  public void An_entity_over_its_own_block_on_the_client_registers_its_renderer() {
    int before = _w.ClientRendererCount;

    OnClient(new BlockPos(41, 0, 0), block: true);

    Assert.Equal(before + 1, _w.ClientRendererCount);
  }

  private (BlockEntity Host, BEBehaviorTurningParts Turning) PlaceTurning(
    Host host,
    BlockPos at
  ) {
    var turning = new BEBehaviorTurningParts(host);
    host.Behaviors.Add(turning);
    _w.Place(at, TestNetworkBlock.Create("mpshaft", "we", 810), host);
    _w.Initialize(host);
    host.Join(_w.Networks);
    return (host, turning);
  }

  private void RefreshEach(params BlockPos[] order) {
    foreach (BlockPos pos in order)
      foreach (
        var net in _w
          .Networks.AllNetworks.OfType<MpShaftNetwork>()
          .Where(n => n.NodeKeys.Any(k => k.Pos.Equals(pos)))
          .ToList()
      ) {
        ReflectionHelpers.SetField(net, "_anchorTopology", -1);
        _w.Networks.ListenerTick(_w.Accessor, 0.2f);
      }
  }

  // Fails when the host registers a node of its own at the principal whatever its drive cell: the principal's
  // network refreshed last names a run that never turns.
  [Fact]
  public void A_tool_driven_off_its_own_cell_keeps_the_drive_nodes_run() {
    var principal = new BlockPos(0, 0, 0);
    var hub = new BlockPos(0, 4, 0);
    var host = new OffCellHost(hub);
    host.JobSet.Contribute(MachiningTestData.Set(Job()));
    var (_, turning) = PlaceTurning(host, principal);
    _w.Place(
      hub,
      TestNetworkBlock.Create("mpshaft", "we", 811),
      new BlockEntityStructureFiller { Principal = principal }
    );
    _w.Networks.AddNode(_w.Accessor, hub, "mpshaft");

    RefreshEach(hub, principal);

    Assert.Equal([NodeKey.Centre(hub)], turning.RunAnchors.ToArray());
  }

  // Fails when the node is dropped for every tool: a tool driven on its own cell has no run.
  [Fact]
  public void A_tool_driven_on_its_own_cell_keeps_its_node() {
    var principal = new BlockPos(0, 0, 0);
    var host = new Host();
    host.JobSet.Contribute(MachiningTestData.Set(Job()));
    var (_, turning) = PlaceTurning(host, principal);

    RefreshEach(principal);

    Assert.Equal([NodeKey.Centre(principal)], turning.RunAnchors.ToArray());
  }

  // Fails when toolRate is left out of the declared state: the twin reads a standing machine.
  [Fact]
  public void The_rate_reaches_the_client() {
    Host host = Machine();
    host.TryStart();
    Second();
    Assert.Equal((float)OneSecond, host.ProgressRate, 4);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);

    Host twin = Machine();
    twin.FromTreeAttributes(tree, _w.World);

    Assert.Equal((float)OneSecond, twin.ProgressRate, 4);
  }

  // Fails when a released hold leaves the last tick's rate standing.
  [Fact]
  public void The_rate_is_zero_when_the_cut_stops() {
    Host host = Machine(HeldLathe);
    Assert.Equal(0f, host.ProgressRate);
    host.Hold("a");
    Second();
    Assert.True(host.ProgressRate > 0f);

    host.Release("a");

    Assert.Equal(0f, host.ProgressRate);
  }

  // Fails when Stop leaves the last tick's rate standing.
  [Fact]
  public void The_rate_is_zero_after_stop() {
    Host host = Machine();
    host.TryStart();
    Second();
    Assert.True(host.ProgressRate > 0f);

    host.Stop();

    Assert.Equal(0f, host.ProgressRate);
  }

  // Fails when a tick the BeforeCut hook refuses leaves the last tick's rate standing.
  [Fact]
  public void The_rate_is_zero_when_the_hook_refuses_the_cut() {
    Host host = Machine();
    host.TryStart();
    Second();
    Assert.True(host.ProgressRate > 0f);

    host.Gate = false;
    Second();

    Assert.Equal(0f, host.ProgressRate);
  }

  // Fails when a hold that lapses leaves the last tick's rate standing.
  [Fact]
  public void The_rate_is_zero_when_the_hold_lapses() {
    Host host = Machine(HeldLathe);
    host.Hold("a");
    Second();
    Assert.True(host.ProgressRate > 0f);

    Second(2);

    Assert.Equal(0f, host.ProgressRate);
  }

  // Fails when OnJobDone is not called, or is called before the output is in the work slot.
  [Fact]
  public void A_finished_job_calls_the_done_hook_after_the_swap() {
    Host host = Machine();
    host.TryStart();

    Second(7);
    Assert.Empty(host.Done);
    Second();

    Assert.Equal(["test:turned@test:turned"], host.Done);
  }

  private static readonly MachineAnchor Centres = new(
    "centres",
    new Vector3(2f, 3f, 4f),
    Vector3.Zero,
    1f
  );

  private static readonly MachineKind Chucked = Lathe with {
    Code = "test:chucked",
    Anchors = [Centres],
    Mounts =
    [
      new("test:blank", "centres"),
      new("test:turned", "centres"),
      new("test:blank2", "centres")
      {
        Box = new Cuboidf(0f, 0f, 0f, 3f, 5f, 7f),
      },
    ],
    PieceControl = "chuck",
  };

  private void Shaped(string code, string shapePath, string elements) {
    _w.GetItem(new AssetLocation(code))!.Shape = new CompositeShape {
      Base = new AssetLocation("test", shapePath),
    };
    var at = new AssetLocation("test", $"shapes/{shapePath}.json");
    _w.Api.Assets.TryGet(
        Arg.Is<AssetLocation>(l => l.Path == at.Path),
        Arg.Any<bool>()
      )
      .Returns(
        ExSyntheticAsset.Create(
          at,
          Encoding.UTF8.GetBytes($$"""{ "elements": [ {{elements}} ] }"""),
          null!
        )
      );
  }

  private Host Chuck(string piece = "test:blank") {
    Shaped(
      "test:blank",
      "item/blank",
      """{ "from": [0, 0, 0], "to": [4, 2, 2], "faces": {} }"""
    );
    Shaped(
      "test:turned",
      "item/turned",
      """{ "from": [0, 0, 0], "to": [4, 1, 1], "faces": {} }"""
    );
    return Machine(Chucked, piece: piece);
  }

  private static void AssertBox(Cuboidf expected, Cuboidf actual) {
    Assert.Equal(expected.X1, actual.X1, 3);
    Assert.Equal(expected.Y1, actual.Y1, 3);
    Assert.Equal(expected.Z1, actual.Z1, 3);
    Assert.Equal(expected.X2, actual.X2, 3);
    Assert.Equal(expected.Y2, actual.Y2, 3);
    Assert.Equal(expected.Z2, actual.Z2, 3);
  }

  // Fails when the hull is not placed at the anchor's origin.
  [Fact]
  public void The_mounted_piece_has_a_box_over_its_shape() {
    Host host = Chuck();

    AssertBox(
      new Cuboidf(-6f, -5f, -4f, -2f, -3f, -2f),
      Assert.Single(host.ControlBoxesOf("chuck"))
    );
  }

  // Fails when the anchor's rotation is left out of the hull.
  [Fact]
  public void The_box_turns_with_the_anchor_rotation() {
    Host host = Chuck();
    host.KindIs = Chucked with {
      Anchors = [Centres with { Rotation = new Vector3(0f, 0f, 90f) }],
    };

    Cuboidf box = Assert.Single(host.ControlBoxesOf("chuck"));

    Assert.Equal(4f, box.Y2 - box.Y1, 3);
    Assert.Equal(2f, box.X2 - box.X1, 3);
  }

  // Fails when the mount's rotation is left out of the hull.
  [Fact]
  public void The_box_turns_with_the_mount_rotation() {
    Host host = Chuck();
    host.KindIs = Chucked with {
      Mounts =
      [
        new("test:blank", "centres") { Rotation = new Vector3(90f, 0f, 0f) },
      ],
    };

    Cuboidf box = Assert.Single(host.ControlBoxesOf("chuck"));

    Assert.Equal(2f, box.Y2 - box.Y1, 3);
    Assert.Equal(4f, box.X2 - box.X1, 3);
    Assert.Equal(2f, box.Z2 - box.Z1, 3);
  }

  // Fails when the cache is keyed without the mount's rotation: a rotated mount keeps the unturned box.
  [Fact]
  public void The_box_cache_tells_mount_rotations_apart() {
    Host host = Chuck();
    MachineAnchor seat = Centres with { Origin = new Vector3(9f, 9f, 9f) };
    host.KindIs = Chucked with {
      Anchors = [seat],
      Mounts = [new("test:blank", "centres")],
    };
    Cuboidf flat = Assert.Single(host.ControlBoxesOf("chuck"));
    host.KindIs = Chucked with {
      Anchors = [seat],
      Mounts =
      [
        new("test:blank", "centres") { Rotation = new Vector3(0f, 0f, 90f) },
      ],
    };

    Cuboidf turned = Assert.Single(host.ControlBoxesOf("chuck"));

    Assert.Equal(2f, flat.Y2 - flat.Y1, 3);
    Assert.Equal(4f, turned.Y2 - turned.Y1, 3);
  }

  // Fails when the cache is keyed by the anchor alone: the turned piece keeps the blank's box.
  [Fact]
  public void The_box_follows_the_turned_piece() {
    Host host = Chuck();
    Cuboidf blank = Assert.Single(host.ControlBoxesOf("chuck"));
    Assert.Equal(2f, blank.Y2 - blank.Y1, 3);
    host.TryStart();

    Second(8);

    Assert.Equal("test:turned", Piece(host));
    AssertBox(
      new Cuboidf(-6f, -5f, -4f, -2f, -4f, -3f),
      Assert.Single(host.ControlBoxesOf("chuck"))
    );
  }

  private Host Carried(string offsets) {
    MachineClipOffset.Reset();
    Shaped(
      "test:blank",
      "item/blank",
      """{ "from": [0, 0, 0], "to": [4, 2, 2], "faces": {} }"""
    );
    var at = new AssetLocation("test", "shapes/block/seat.json");
    _w.Api.Assets.TryGet(
        Arg.Is<AssetLocation>(l => l.Path == at.Path),
        Arg.Any<bool>()
      )
      .Returns(
        ExSyntheticAsset.Create(
          at,
          Encoding.UTF8.GetBytes(
            $$"""
            {
              "elements": [ { "name": "Bed", "from": [0, 0, 0], "to": [1, 1, 1] } ],
              "animations": [
                {
                  "name": "feed", "code": "feed", "quantityframes": 3, "onActivityStopped": "Rewind",
                  "keyframes": [ {{offsets}} ]
                }
              ]
            }
            """
          ),
          null!
        )
      );
    Block block = TestBlocks.Configure(
      new Block(),
      $"test:lathe{_blockId}",
      _blockId
    );
    block.Shape = new CompositeShape {
      Base = new AssetLocation("test", "block/seat"),
    };
    return Machine(
      Chucked with {
        Anchors = [Centres with { Parent = "Bed" }],
      },
      block: block,
      jobs: Clipped()
    );
  }

  // Fails when the box stays where the piece rests while the clip lowers its parent element (mutant: the offset left
  // out of ControlBoxesOf).
  [Fact]
  public void The_box_follows_the_anchors_parent_in_the_job_clip() {
    Host host = Carried(
      """
      { "frame": 0, "elements": { "Bed": { "offsetY": -2 } } },
      { "frame": 2, "elements": { "Bed": { "offsetY": -2 } } }
      """
    );

    AssertBox(
      new Cuboidf(-6f, -7f, -4f, -2f, -5f, -2f),
      Assert.Single(host.ControlBoxesOf("chuck"))
    );
  }

  // Fails when each read of the box parses the machine's shape again (mutant: the clip offset read past its cache).
  [Fact]
  public void The_machine_shape_is_read_once_over_many_box_reads() {
    Host host = Carried(
      """
      { "frame": 0, "elements": { "Bed": { "offsetY": -2 } } }
      """
    );
    int ReadsOfSeat() =>
      _w
        .Api.Assets.ReceivedCalls()
        .Count(c =>
          c.GetArguments()
            is [AssetLocation { Path: "shapes/block/seat.json" }, ..]
        );

    for (int i = 0; i < 50; i++)
      Assert.Single(host.ControlBoxesOf("chuck"));

    Assert.Equal(1, ReadsOfSeat());
  }

  // Fails when the offset is read at the job's start whatever the progress (mutant: the fraction fixed at 0).
  [Fact]
  public void The_box_moves_with_the_clip_as_the_cut_goes_on() {
    Host host = Carried(
      """
      { "frame": 0, "elements": { "Bed": { "offsetY": 0 } } },
      { "frame": 2, "elements": { "Bed": { "offsetY": -8 } } }
      """
    );
    AssertBox(
      new Cuboidf(-6f, -5f, -4f, -2f, -3f, -2f),
      Assert.Single(host.ControlBoxesOf("chuck"))
    );
    Assert.True(host.TryStart());

    Second(4);

    Cuboidf box = Assert.Single(host.ControlBoxesOf("chuck"));
    float lowered = -8f * (float)host.Progress;
    AssertBox(
      new Cuboidf(-6f, -5f + lowered, -4f, -2f, -3f + lowered, -2f),
      box
    );
    Assert.True(lowered < -1f);
  }

  // Fails when the box outlives the piece.
  [Fact]
  public void The_box_is_gone_with_the_slot_empty() {
    Host host = Chuck();
    Assert.Single(host.ControlBoxesOf("chuck"));

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = null;

    Assert.Empty(host.ControlBoxesOf("chuck"));
  }

  // Fails when a stack whose collectible did not resolve is read for its code (mutant: the Collectible test dropped
  // from the work-slot guard in ControlBoxesOf).
  [Fact]
  public void An_unresolved_piece_has_no_box_and_no_throw() {
    Host host = Chuck();
    Assert.Single(host.ControlBoxesOf("chuck"));

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack();

    Assert.Empty(host.ControlBoxesOf("chuck"));
  }

  // Fails when an unresolved piece is read for its name (mutant: the Collectible test dropped from InfoEntry).
  [Fact]
  public void An_unresolved_piece_prints_no_line() {
    Host host = Machine(piece: "test:turned");
    Assert.Contains("machine-tool-info-done", host.InfoLine());

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack();

    Assert.Null(host.InfoLine());
  }

  // Fails when a machine that was never initialised throws for its piece control.
  [Fact]
  public void A_machine_not_yet_initialised_has_no_box() {
    var host = new Host { KindIs = Chucked };

    Assert.Empty(host.ControlBoxesOf("chuck"));
  }

  // Fails when the mount's box is ignored for the hull.
  [Fact]
  public void A_mount_box_override_replaces_the_hull() {
    Host host = Chuck("test:blank2");

    AssertBox(
      new Cuboidf(2f, 3f, 4f, 5f, 8f, 11f),
      Assert.Single(host.ControlBoxesOf("chuck"))
    );
  }

  // Fails when the box is offered to a control the kind does not name.
  [Fact]
  public void Only_the_piece_control_gets_the_box() {
    Host host = Chuck();

    Assert.Empty(host.ControlBoxesOf("tailstock"));
  }

  // Fails when a kind with no pieceControl still offers a box.
  [Fact]
  public void A_kind_without_a_piece_control_offers_no_box() {
    Host host = Chuck();
    host.KindIs = Chucked with { PieceControl = null };

    Assert.Empty(host.ControlBoxesOf("chuck"));
  }

  // Fails when a piece with no mount entry still gets a box.
  [Fact]
  public void A_piece_with_no_mount_has_no_box() {
    Shaped(
      "test:other",
      "item/other",
      """{ "from": [0, 0, 0], "to": [4, 2, 2], "faces": {} }"""
    );
    Host host = Chuck("test:other");

    Assert.Empty(host.ControlBoxesOf("chuck"));
  }

  private void Turned(Host host, double turns, long step) =>
    host.Drive = host.Drive with {
      AngleRad = turns * 2d * System.Math.PI,
      Step = step,
    };

  // Fails when the stroke branch is removed and the job is counted by energy: it would finish on the eighth second.
  [Fact]
  public void A_stroke_job_ends_on_its_last_drive_turn_at_a_fixed_speed() {
    Host host = Machine(jobs: Job() with { Strokes = 3 });
    Assert.True(host.TryStart());
    Turned(host, 0d, 1);
    Second();

    for (int i = 1; i <= 5; i++) {
      Turned(host, i * 0.5d, 1 + i);
      Second();
    }
    Assert.Equal("test:blank", Piece(host));
    Assert.Equal(2.5d / 3d, host.Progress, 6);

    Turned(host, 3d, 7);
    Second();
    Assert.Equal("test:turned", Piece(host));
    Assert.Single(host.Done);
  }

  // Fails when the angle delta is signed instead of absolute.
  [Fact]
  public void A_reversed_drive_counts_its_turns() {
    Host host = Machine(jobs: Job() with { Strokes = 3 });
    Assert.True(host.TryStart());
    Turned(host, 0d, 1);
    Second();

    for (int i = 1; i <= 5; i++) {
      Turned(host, -i * 0.5d, 1 + i);
      Second();
    }
    Assert.Equal("test:blank", Piece(host));
    Assert.Equal(2.5d / 3d, host.Progress, 6);

    Turned(host, -3d, 7);
    Second();
    Assert.Equal("test:turned", Piece(host));
  }

  // Fails when Release zeroes the turns, or when Release leaves the angle baseline so the turns moved meanwhile count.
  [Fact]
  public void A_released_hold_keeps_its_strokes_and_counts_no_angle_turned_meanwhile() {
    Host host = Machine(HeldLathe, jobs: Job() with { Strokes = 4 });
    host.Hold("a");
    Turned(host, 0d, 1);
    Second();
    host.Hold("a");
    Turned(host, 1d, 2);
    Second();
    Assert.Equal(1, host.StrokesDone);

    host.Release("a");
    Turned(host, 6d, 3);

    host.Hold("a");
    Turned(host, 6d, 4);
    Second();
    host.Hold("a");
    Turned(host, 7d, 5);
    Second();
    Assert.Equal(2, host.StrokesDone);
    Assert.Equal("test:blank", Piece(host));
  }

  // Fails when the first reading of a re-formed run (a lower step) credits the angle it jumped.
  [Fact]
  public void A_reformed_run_credits_no_turn_on_its_first_reading() {
    Host host = Machine(jobs: Job() with { Strokes = 3 });
    Assert.True(host.TryStart());
    Turned(host, 0d, 100);
    Second();

    Turned(host, 20d, 0);
    Second();

    Assert.Equal(0, host.StrokesDone);
    Assert.Equal("test:blank", Piece(host));
  }

  // Fails when toolTurns is not saved, or the angle baseline is saved and so credits the angle moved while unloaded.
  [Fact]
  public void A_loaded_stroke_job_keeps_its_strokes_and_credits_nothing_for_the_angle_moved_while_unloaded() {
    Host host = Machine(jobs: Job() with { Strokes = 4 });
    Assert.True(host.TryStart());
    Turned(host, 0d, 1);
    Second();
    Turned(host, 2d, 2);
    Second();
    Assert.Equal(2, host.StrokesDone);
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);

    Host reloaded = Machine(jobs: Job() with { Strokes = 4 });
    reloaded.FromTreeAttributes(tree, _w.World);
    Turned(reloaded, 12d, 3);
    Second();

    Assert.Equal(2, reloaded.StrokesDone);
    Assert.Equal("test:blank", Piece(reloaded));
  }

  // Fails when the default info arm ignores the job's strokes and shows its percent.
  [Fact]
  public void A_stroke_job_shows_its_strokes_in_the_info_line() {
    Host host = Machine(jobs: Job() with { Strokes = 3 });
    Assert.True(host.TryStart());

    Assert.Contains("machine-tool-info-cutting-strokes", host.InfoLine());
  }

  // Fails when the stroke branch is taken for a job that declares no strokes.
  [Fact]
  public void An_energy_job_ignores_the_drive_angle() {
    Host host = Machine();
    Assert.True(host.TryStart());

    for (int i = 0; i < 7; i++) {
      Turned(host, i * 50d, 1 + i);
      Second();
    }
    Assert.Equal("test:blank", Piece(host));

    Turned(host, 400d, 9);
    Second();
    Assert.Equal("test:turned", Piece(host));
    Assert.Equal(0, host.StrokesDone);
  }

  private MachiningJob Halved(string input = "test:blank") =>
    Job(input) with {
      TurnAt = 0.5f,
    };

  private Host AtHalf(MachiningJob? job = null) {
    Host host = Machine(jobs: job ?? Halved());
    Assert.True(host.TryStart());
    Second(4);
    return host;
  }

  // Fails when the energy goal ignores the turn-over (mutant: the goal is energy alone) or the stop answers no verdict
  // (mutant: Evaluate does not answer TurnDue).
  [Fact]
  public void An_energy_job_credits_nothing_past_its_turn_without_the_turn() {
    Host host = AtHalf();

    Assert.Equal(0.5d, host.Progress, 6);
    Assert.True(host.AwaitsTurn);

    Second();
    Assert.Equal(MachineCutVerdict.TurnDue, host.Verdict);
    Assert.Contains("machine-tool-info-turn", host.InfoLine());
    Second(4);

    Assert.Equal(0.5d, host.Progress, 6);
    Assert.Equal("test:blank", Piece(host));
    Assert.False(host.IsCutting);
  }

  // Fails when a stroke job's goal ignores the turn-over, so a jump of drive turns credits past the half (mutant: the
  // stroke goal is strokes alone).
  [Fact]
  public void A_stroke_job_credits_nothing_past_its_turn_without_the_turn() {
    Host host = Machine(jobs: Halved() with { Strokes = 4 });
    Assert.True(host.TryStart());
    Turned(host, 0d, 1);
    Second();

    Turned(host, 3d, 2);
    Second();

    Assert.Equal(2, host.StrokesDone);
    Assert.Equal(0.5d, host.Progress, 6);
    Assert.True(host.AwaitsTurn);

    Turned(host, 9d, 3);
    Second();
    Turned(host, 20d, 4);
    Second();

    Assert.Equal(2, host.StrokesDone);
    Assert.Equal("test:blank", Piece(host));
  }

  // Fails when the turn does not let the cut go on to the end (mutant: TurnOver does not set the state); fails when the
  // job ends at its half after the turn (mutant: the cut keeps the job's turn-over once turned).
  [Fact]
  public void A_turned_energy_job_finishes() {
    Host host = AtHalf();

    Assert.True(host.TurnOver());
    Assert.True(host.IsTurned);
    Assert.False(host.AwaitsTurn);
    Second(3);
    Assert.Equal("test:blank", Piece(host));
    Second();

    Assert.Equal("test:turned", Piece(host));
    Assert.Single(host.Done);
  }

  // Fails when a turned stroke job stops at its half again (mutant: the cut keeps the job's turn-over once turned).
  [Fact]
  public void A_turned_stroke_job_finishes() {
    Host host = Machine(jobs: Halved() with { Strokes = 4 });
    Assert.True(host.TryStart());
    Turned(host, 0d, 1);
    Second();
    Turned(host, 2d, 2);
    Second();
    Assert.True(host.AwaitsTurn);
    Assert.True(host.TurnOver());

    Turned(host, 2d, 3);
    Second();
    Turned(host, 3d, 4);
    Second();
    Assert.Equal("test:blank", Piece(host));
    Turned(host, 4d, 5);
    Second();

    Assert.Equal("test:turned", Piece(host));
  }

  // Fails when a piece not yet at its half can be turned (mutant: TurnOver does not test AwaitsTurn); fails when a job
  // with no turn-over awaits one (mutant: AwaitsTurn drops the job's TurnAt test).
  [Fact]
  public void A_piece_short_of_its_half_or_with_no_turn_is_not_turned() {
    Host host = Machine(jobs: Halved());
    Assert.True(host.TryStart());
    Second(2);

    Assert.False(host.TurnOver());
    Assert.False(host.IsTurned);
    Second(2);
    Assert.True(host.AwaitsTurn);

    Host plain = Machine();
    Assert.True(plain.TryStart());
    Second(4);
    Assert.False(plain.AwaitsTurn);
    Assert.False(plain.TurnOver());
  }

  // Fails when a reload at the half comes back turned (mutant: the toolTurned state loads as true).
  [Fact]
  public void A_reload_at_the_half_still_awaits_the_turn() {
    Host host = AtHalf();
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);

    Host reloaded = Machine(jobs: Halved());
    reloaded.FromTreeAttributes(tree, _w.World);
    Second(5);

    Assert.True(reloaded.AwaitsTurn);
    Assert.False(reloaded.IsTurned);
    Assert.Equal(0.5d, reloaded.Progress, 6);
    Assert.Equal("test:blank", Piece(reloaded));
  }

  // Fails when the turned state is left out of the declared state (mutant: the toolTurned line dropped).
  [Fact]
  public void A_reload_after_the_turn_keeps_it_and_finishes() {
    Host host = AtHalf();
    Assert.True(host.TurnOver());
    var tree = new TreeAttribute();
    host.ToTreeAttributes(tree);

    Host reloaded = Machine(jobs: Halved());
    reloaded.FromTreeAttributes(tree, _w.World);

    Assert.True(reloaded.IsTurned);
    Assert.False(reloaded.AwaitsTurn);
    Second(5);
    Assert.Equal("test:turned", Piece(reloaded));
  }

  // Fails when a piece taken out at the half comes back turned (mutant: Resume reads the turned state as true).
  [Fact]
  public void A_piece_taken_out_at_the_half_and_put_back_still_awaits_the_turn() {
    Host host = AtHalf();

    ItemStack piece = host.TakeWork()!;
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = piece;
    host.Inventory[BlockEntityMachineTool.WorkSlot].MarkDirty();

    Assert.False(host.IsTurned);
    Assert.Equal(0.5d, host.Progress, 4);
    Assert.True(host.AwaitsTurn);
    Second(5);
    Assert.Equal("test:blank", Piece(host));
  }

  // Fails when a half saved a float short of the goal reads as not yet reached (mutant: TurnSlack is 0).
  [Fact]
  public void A_saved_half_a_float_short_still_awaits_the_turn() {
    Host host = AtHalf();
    ItemStack piece = host.TakeWork()!;
    piece.Attributes.SetFloat(
      WorkProgress.WithinKey,
      System.MathF.BitDecrement(WorkProgress.Within(piece.Attributes))
    );

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = piece;
    host.Inventory[BlockEntityMachineTool.WorkSlot].MarkDirty();

    Assert.True(host.AwaitsTurn);
    Second(5);
    Assert.Equal(0.5d, host.Progress, 4);
    Assert.Equal("test:blank", Piece(host));
  }

  // Fails when a turned piece taken out comes back unturned (mutant: Carry does not write the turned attribute).
  [Fact]
  public void A_turned_piece_taken_out_and_put_back_stays_turned() {
    Host host = AtHalf();
    Assert.True(host.TurnOver());

    ItemStack piece = host.TakeWork()!;
    Assert.True(piece.Attributes.GetBool(WorkProgress.TurnedKey));
    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = piece;
    host.Inventory[BlockEntityMachineTool.WorkSlot].MarkDirty();

    Assert.True(host.IsTurned);
    Assert.False(host.AwaitsTurn);
    Second(5);
    Assert.Equal("test:turned", Piece(host));
  }

  // Fails when a piece mounted after a turned one starts turned (mutant: SyncPiece does not clear the turned state).
  [Fact]
  public void A_fresh_piece_is_not_turned() {
    Host host = Machine(jobs: [Halved(), Halved("test:blank2")]);
    Assert.True(host.TryStart());
    Second(4);
    Assert.True(host.TurnOver());

    host.Inventory[BlockEntityMachineTool.WorkSlot].Itemstack = new ItemStack(
      _w.GetItem(new AssetLocation("test:blank2"))!
    );
    Second();

    Assert.False(host.IsTurned);
    Assert.Equal(24660d / Joules, host.Progress, 4);
    Second(3);
    Assert.True(host.AwaitsTurn);
  }

  private static MachineKindSet MachineKindSet(MachineKind kind) =>
    new(1, [kind]);
}
