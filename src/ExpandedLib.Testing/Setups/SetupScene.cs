#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Assembling;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Config;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Machines;
using ExpandedLib.Scenarios;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>
/// A setup file built into a fresh world: mods and vanilla codes loaded, layout placed, every step
/// but run executed and the mechanical lines joined.
/// </summary>
public sealed partial class SetupScene : IDisposable
{
  private static readonly Dictionary<string, string> Lacking = new()
  {
    ["paste"] = "the fake world has no structure files to paste",
    ["source"] = "the fake world has no creative medium source",
    ["reload"] = "the fake world has no chunk save and load to reload through",
    ["timespeed"] =
      "the fake world has no calendar speed to run a span of server clock through",
    ["climate"] = "the fake world has no weather to hold a climate with",
  };

  private const string NoPowerSource =
    "the fake world has no creative power source";

  private const string NoBreaker = "the fake world has no player to break with";

  /// <summary>The block the harness lays a file's <c>ground</c> of.</summary>
  internal const string GroundCode = "game:soil-medium-none";

  /// <summary>Why the fake world cannot run <paramref name="step"/>: a <c>power</c> that names no
  /// <c>mpshaft</c> network, a <c>break</c> that is not <c>by: "world"</c> or carries <c>with</c>,
  /// <c>sneak</c> or <c>take</c>, or a verb of the <c>Lacking</c> table.</summary>
  /// <returns>The reason, or null when the harness runs the step.</returns>
  private static string? LackOf(SetupStep step) =>
    step.Kind switch
    {
      "power" => (string?)step.Body["network"] == "mpshaft"
        ? null
        : NoPowerSource,
      "break" => (string?)step.Body["by"] == "world"
      && step.Body["with"] == null
      && step.Body["sneak"] == null
      && step.Body["take"] == null
        ? null
        : NoBreaker,
      _ => Lacking.GetValueOrDefault(step.Kind),
    };

  /// <summary>The first verb of <paramref name="file"/> that the fake world lacks, which only the live
  /// runner runs.</summary>
  /// <returns>The verb (<c>climate</c> for a file that holds a climate), or null when the harness runs
  /// every step.</returns>
  internal static string? LackedVerb(SetupFile file) =>
    file.Model.HasClimate
      ? "climate"
      : SetupStepWalk
        .Of(file.Model)
        .Where(step => LackOf(step) != null)
        .Select(step => step.Kind)
        .FirstOrDefault();

  private readonly SetupFile _file;
  private readonly Dictionary<string, SetupPlacement> _placed = [];
  private readonly Dictionary<BlockPos, HashSet<long>> _listeners = [];
  private readonly HashSet<int> _ready = [];
  private readonly List<string> _standIns = [];
  private readonly Dictionary<
    BlockPos,
    (string Wanted, string First)
  > _raised = [];
  private HashSet<long> _lineListeners = [];
  private readonly SetupConfig _config;
  private readonly bool _borrowed;
  private readonly HashSet<(int X, int Y, int Z)> _laid = [];
  private bool _joined;

  private SetupScene(SetupFile file, Scene? scene = null)
  {
    _file = file;
    _config = new SetupConfig(file.Name);
    _borrowed = scene != null;
    Scene = scene ?? new();
    View = new SetupWorldView(World, _placed);
    NetworkTick = () => World.NetworkFire(_lineListeners);
  }

  /// <summary>Called after each step and each second of the run, or null.</summary>
  internal Action<SetupScene>? Observer { get; init; }

  /// <summary>The scene the file was built into.</summary>
  public Scene Scene { get; }

  /// <summary>The scene's world.</summary>
  public TestWorld World => Scene.World;

  /// <summary>The file the scene was built from.</summary>
  public SetupFile File => _file;

  /// <summary>One <c>stand-in &lt;code&gt;: &lt;text&gt;</c> line for each code a placer placed in
  /// place of the game, in the order they were first placed.</summary>
  public IReadOnlyList<string> StandIns => _standIns;

  internal ISetupWorld View { get; }

  /// <summary>Releases the scene's world.</summary>
  public void Dispose()
  {
    _config.Restore();
    if (!_borrowed)
      World.Dispose();
  }

  /// <summary>The cell the layout entry or step with <paramref name="id"/> placed; a run's first
  /// cell.</summary>
  /// <param name="id">An entry <c>id</c>, a run id or a step <c>id</c>.</param>
  /// <exception cref="InvalidOperationException">The id has placed nothing.</exception>
  public BlockPos PositionOf(string id) =>
    _placed.TryGetValue(id, out SetupPlacement? placed)
      ? placed.Cell.Copy()
      : throw new InvalidOperationException(
        $"{_file.Name}: \"{id}\" has placed nothing."
      );

  /// <summary>Every cell the entry or step with <paramref name="id"/> placed; a run's cells in path
  /// order.</summary>
  /// <param name="id">An entry <c>id</c>, a run id or a step <c>id</c>.</param>
  /// <exception cref="InvalidOperationException">The id has placed nothing.</exception>
  public IReadOnlyList<BlockPos> CellsOf(string id) =>
    _placed.TryGetValue(id, out SetupPlacement? placed)
      ? [.. placed.Cells.Select(c => c.Copy())]
      : throw new InvalidOperationException(
        $"{_file.Name}: \"{id}\" has placed nothing."
      );

  internal IReadOnlyDictionary<string, SetupPlacement> Placements => _placed;

  /// <summary>For each cell a multiblock's completion filled, the code its layout wants there as
  /// authored and that code with every alternation reduced to its first branch.</summary>
  internal IReadOnlyDictionary<
    BlockPos,
    (string Wanted, string First)
  > Raised => _raised;

  /// <summary>Builds <paramref name="file"/> into a fresh world.</summary>
  /// <param name="file">The validated file.</param>
  /// <param name="modPaths">The folders of the file's <see cref="SetupFile.Mods"/>, in the same
  /// order, as <see cref="TestWorld.LoadAssets(IReadOnlyList{string}, string)"/> takes them.</param>
  /// <returns>The scene, its layout and steps placed.</returns>
  /// <exception cref="ArgumentException"><paramref name="modPaths"/> does not hold one folder for
  /// each of the file's mods.</exception>
  /// <exception cref="InvalidOperationException">The file uses a step kind the fake world cannot
  /// run or a key the reader refuses (<c>tree</c>, <c>materials</c> of a placement,
  /// <c>complete</c> to a stage on a placement or legend entry); or a step
  /// fails: a code the load did not register, a cell that is not air, a layout or run that does not
  /// fit, a step at a cell without the block entity, member, key, slot or method it names, a hold, <c>returns</c>, <c>wait</c> or <c>repeat</c> not
  /// met, or an <c>expect</c> that does not hold. The message names the file and where.</exception>
  public static SetupScene Build(
    SetupFile file,
    IReadOnlyList<string> modPaths
  ) => Build(file, modPaths, null);

  internal static SetupScene Build(
    SetupFile file,
    IReadOnlyList<string> modPaths,
    Action<TestWorld>? afterLoad,
    Action<TestWorld>? beforeLoad = null,
    System.Func<string, SetupFileModel?>? stages = null,
    Action<SetupScene>? observe = null
  )
  {
    ArgumentNullException.ThrowIfNull(file);
    ArgumentNullException.ThrowIfNull(modPaths);
    if (modPaths.Count != file.Mods.Count)
      throw new ArgumentException(
        $"{file.Name} lists {file.Mods.Count} mods, {modPaths.Count} folders given.",
        nameof(modPaths)
      );
    var scene = new SetupScene(file) { Observer = observe };
    scene.World.SpawnInitializesBeforeRegistering = true;
    try
    {
      scene.Refuse();
      beforeLoad?.Invoke(scene.World);
      scene.Load(modPaths);
      afterLoad?.Invoke(scene.World);
      scene._config.Apply(scene.Model.Config);
      scene.StartPack(stages);
      scene.Preflight(stages);
      scene.LayGround();
      scene.PlaceLayout();
      scene.RunSteps();
      scene.JoinLines();
      scene.Scene.Build();
    }
    catch (SetupFileException e)
    {
      scene.Dispose();
      throw new InvalidOperationException(e.Message, e);
    }
    catch
    {
      scene.Dispose();
      throw;
    }
    return scene;
  }

  /// <summary>A scene over a world that is already loaded, for code that places and crafts in it
  /// as a setup does. Disposing the scene leaves the world alone.</summary>
  /// <param name="world">The loaded world.</param>
  /// <param name="name">What failure messages call the scene.</param>
  internal static SetupScene Over(TestWorld world, string name) =>
    new(
      SetupFile.Parse(
        "{\"setup\": \""
          + name
          + "\", \"description\": \""
          + name
          + "\", \"mods\": [], \"steps\": [], \"seconds\": 10, \"record\": {}}",
        name
      ),
      new Scene(world)
    );

  /// <summary>Places <paramref name="block"/> at <paramref name="at"/> as a <c>place</c> step does
  /// and records it under <paramref name="id"/>.</summary>
  /// <exception cref="InvalidOperationException">The cell is not air or a placer refuses the
  /// block.</exception>
  internal void PlaceAt(string id, Block block, BlockPos at)
  {
    Put(block, at, id);
    Record(id, at, block);
  }

  private SetupFileModel Model => _file.Model;

  private InvalidOperationException Fail(string where, string message) =>
    new($"{_file.Name}: {where}: {message}");

  private static string Describe(BlockPos pos) =>
    $"({pos.X}, {pos.Y}, {pos.Z})";

  #region Refusals

  private void Refuse()
  {
    if (Model.HasClimate)
      throw Fail("climate", $"\"climate\" is refused: {Lacking["climate"]}.");
    foreach (SetupStep step in SetupStepWalk.Of(Model))
    {
      JToken body = step.Body;
      if (LackOf(step) is { } lacks)
        throw Fail(step.Path, $"\"{step.Kind}\" is refused: {lacks}.");
      if (body is JObject && body["eye"] != null)
      {
        if (step.Kind == "interact" ? !RaysStep(step) : Model.Aim != "ray")
          throw Fail(
            step.Path,
            "\"eye\" aims a ray and needs \"aim\": \"ray\"."
          );
        if (body["face"] != null)
          throw Fail(
            step.Path,
            "\"eye\" and \"face\" are both aims: the ray from the eye enters by the side it meets."
          );
        if (step.Kind == "expect" && body["info"] == null)
          throw Fail(step.Path, "\"eye\" aims an expect only with \"info\".");
      }
      switch (step.Kind)
      {
        case "power":
          RefuseKeys(step.Path, body, "face");
          break;
        case "place":
          if ((string?)body["by"] == "player")
            throw Fail(
              step.Path,
              "\"place\" by the player is refused: the fake world has no player to place with."
            );
          RefuseKeys(step.Path, body, "complete", "materials", "tree");
          break;
        case "expect":
          if (body["drops"] != null)
            throw Fail(
              step.Path,
              "\"expect drops\" is refused: the fake world has no item entities, a spawned drop is a stack in TestWorld.Drops."
            );
          if (body["player"] != null)
            throw Fail(
              step.Path,
              "\"expect player\" is refused: the fake world's player has no health."
            );
          break;
      }
    }
    if (Model.Drawn is { } layout)
      foreach (LayoutEntry entry in layout.Entries)
        if (entry.Kind == LayoutEntryKind.Block)
          RefuseKeys(
            $"legend \"{entry.Glyph}\"",
            entry.Body,
            "complete",
            "materials",
            "tree"
          );
  }

  private void RefuseKeys(string where, JToken body, params string[] keys)
  {
    foreach (string key in keys)
    {
      JToken? value = body[key];
      if (value == null)
        continue;
      if (key == "complete" && (string?)value == "all")
        continue;
      throw Fail(
        where,
        key == "complete"
          ? "\"complete\" to a stage on a place or legend entry is refused: the harness completes to a stage only in a complete step."
          : $"\"{key}\" is not built; the harness reader refuses it."
      );
    }
  }

  #endregion

  #region Loading

  private void Load(IReadOnlyList<string> modPaths)
  {
    bool crafts =
      Model.Recipes
      || EveryStep()
        .Any(s =>
          s.Kind == "craft"
          || (
            s.Kind == "interact"
            && (s.Body["offHand"] != null || s.Body["control"] != null)
          )
          || (s.Kind == "use" && s.Body["offHand"] != null)
        );
    World.LoadAssets(
      modPaths,
      null,
      VanillaCodes(),
      crafts,
      constructionCodes: true
    );
    MetalCatalogueLoader.Load(World.Api);
    GradeLadderLoader.Load(World.Api);
    foreach (
      string error in GradeLadders.Shared.Resolve(World.World.Collectibles)
    )
      throw new InvalidOperationException($"invalid grade ladder - {error}");
    CollectibleBehaviorGrade.Attach(World.Api);
    if (World.Mods.GetModSystem<SurvivalCoreSystem>() == null)
    {
      var core = new SurvivalCoreSystem();
      World.Mods.Register(core);
      core.AssetsLoaded(World.Api);
    }
    ResolveSmeltedStacks();
    if (World.Mods.GetModSystem<WeatherSystemBase>() == null)
      World.StartModSystem<SetupDryWeather>();
    if (crafts)
    {
      World.LoadRecipes();
      CraftSequenceLoader.Load(World.Api);
      JobLoader.Load(World.Api);
      CraftSequenceGate.Register(World.Api.Event);
    }
    if (World.Mods.GetModSystem<MechanicalPowerMod>() == null)
    {
      HashSet<long> before = World.TickListenerIds();
      var power = new MechanicalPowerMod();
      World.Mods.Register(power);
      power.Start(World.Api);
      _lineListeners = [.. World.TickListenerIds().Except(before)];
    }
    if (BeltPaths.Of(World.Api) == null)
      BeltPaths.Start(World.Api);
    BlockLaws.StartRooms(World);
    foreach (Block block in World.World.Blocks.ToArray())
      if (block is { Id: not 0 } && _file.Mods.Contains(block.Code.Domain))
        Ready(block);
  }

  private void ResolveSmeltedStacks()
  {
    foreach (
      CollectibleObject collectible in World
        .World.Items.Where(i => i?.Code != null)
        .Cast<CollectibleObject>()
        .Concat(World.World.Blocks.Where(b => b is { Id: not 0 }))
    )
      if (
        collectible.CombustibleProps?.SmeltedStack
          is { ResolvedItemstack: null } smelted
        && SmeltedTargetLoaded(smelted)
      )
        smelted.Resolve(World.World, $"smelted stack of {collectible.Code}");
  }

  private bool SmeltedTargetLoaded(JsonItemStack smelted) =>
    smelted.Type == EnumItemClass.Block
      ? World.World.GetBlock(smelted.Code) is { Id: not 0 }
      : World.World.GetItem(smelted.Code) != null;

  private IEnumerable<SetupStep> EveryStep() =>
    Model
      .AllSteps.Concat(Model.During.SelectMany(d => d.Steps))
      .SelectMany(s => s.All());

  private string[] VanillaCodes()
  {
    IEnumerable<JToken> roots =
    [
      .. Model.Layout == null ? [] : (JToken[])[Model.Layout],
      .. EveryStep().Select(s => s.Body),
    ];
    return
    [
      .. roots
        .SelectMany(r => r is JContainer c ? c.DescendantsAndSelf() : [r])
        .OfType<JValue>()
        .Select(v => v.Value as string)
        .OfType<string>()
        .Where(v => v.StartsWith("game:"))
        .Concat(Model.Load)
        .Concat(Model.Ground > 0 ? [GroundCode] : [])
        .Distinct(),
    ];
  }

  private void Ready(Block block)
  {
    if (_ready.Add(block.BlockId))
      StructureBreaks.Ready(World, block);
  }

  private Block Resolve(string code, string where)
  {
    Block? block = World.World.GetBlock(new AssetLocation(code));
    if (block == null)
      throw Fail(where, $"\"{code}\" is not registered by the load.");
    return block;
  }

  #endregion

  #region Placing

  private void Put(
    Block block,
    BlockPos pos,
    string where,
    string? kind = null,
    bool draws = true
  )
  {
    string code = block.Code.ToString();
    if (draws)
      DrawBlock(where, kind ?? code, pos, Describe(pos), pos);
    BlockPos at = pos.Copy();
    _laid.Add((at.X, at.Y, at.Z));
    HashSet<long> before = World.TickListenerIds();
    if (SetupPlacers.For(code) is { } placer)
    {
      if (
        placer.StandIn(code) is { } text
        && !_standIns.Any(s => s.StartsWith($"stand-in {code}: "))
      )
        _standIns.Add($"stand-in {code}: {text}");
      placer.Place(this, block, at);
    }
    else
    {
      Ready(block);
      Block held = World.GetBlock(at);
      if (held.Id != 0)
        throw Fail(where, $"cell {Describe(at)} holds {held.Code}, not air.");
      if (block is IFillerHost host)
        foreach (
          FillerCell cell in SetupStructureCheck.Footprint(
            World.World,
            host,
            at,
            AngleOf(block)
          )
        )
          if (World.GetBlock(cell.Pos).Id != 0)
            throw Fail(
              where,
              $"footprint cell {Describe(cell.Pos)} of {code} holds {World.GetBlock(cell.Pos).Code}, not air."
            );
      if (block is IFillerHost)
        World.Accessor.SetBlock(block.BlockId, at, new ItemStack(block));
      else
        World.Accessor.SetBlock(block.BlockId, at);
    }
    _listeners[at] = [.. World.TickListenerIds().Except(before)];
  }

  private static int AngleOf(Block block) =>
    block switch
    {
      IFillerHost host => host.StructureAngle,
      _ => 0,
    };

  private SetupFrame? FrameOf(Block block, BlockPos pos)
  {
    BlockEntity? be = World.GetBlockEntity(pos);
    if (block is IFillerHost host)
    {
      int angle = AngleOf(block);
      return new SetupFrame(
        pos.Copy(),
        angle,
        SetupStructureCheck.Footprint(World.World, host, pos, angle),
        SetupStructureCheck.IsMultiblock(block, be)
          ? o => ExOrientation.GlobalPos(pos, o.X, o.Y, o.Z, angle)
          : null
      );
    }
    if (be is BlockEntityMultiblockStructure mb)
      return new SetupFrame(
        pos.Copy(),
        mb.LayoutAngle,
        [],
        o => ExOrientation.GlobalPos(pos, o.X, o.Y, o.Z, mb.LayoutAngle)
      );
    return null;
  }

  private void Record(string id, BlockPos pos, Block block) =>
    _placed[id] = new SetupPlacement(
      pos.Copy(),
      [pos.Copy()],
      FrameOf(block, pos)
    );

  /// <summary>Brings the <see cref="ExRightClickConstructable"/> of the entity at
  /// <paramref name="pos"/> up to the stage <paramref name="to"/> names as the live walk does: the
  /// stages' requirements are drawn from the pack, then the scene's player right-clicks the cell's
  /// south face once per stage, the supply in the hotbar, the tool in the main hand and the off-hand tool in the off hand.</summary>
  /// <remarks>Whatever the block does on a paid stage happens here as in game. Each click replaces the
  /// whole hotbar and empties it after.</remarks>
  /// <param name="be">The block entity at <paramref name="pos"/>.</param>
  /// <param name="pos">The entity's cell.</param>
  /// <param name="where">The step path a failure is reported under.</param>
  /// <param name="to">The stage to stop at, or "all" or null for the last.</param>
  /// <param name="materials">The variant each stored wildcard key is supplied in, or null.</param>
  /// <returns>Whether the entity carries a construction; false leaves it untouched.</returns>
  /// <exception cref="InvalidOperationException">The pack lacks a requirement or tool, <paramref name="to"/>
  /// or <paramref name="materials"/> is malformed, nothing registered supplies an ingredient, or a click
  /// does not build its stage.</exception>
  internal bool CompleteConstruction(
    BlockEntity be,
    BlockPos pos,
    string where,
    JToken? to = null,
    JToken? materials = null
  )
  {
    if (be.GetBehavior<ExRightClickConstructable>() is not { } construction)
      return false;
    ExRightClickConstruction rcc = construction.Construction;
    int target;
    Dictionary<string, string> variants;
    try
    {
      target = SetupConstruction.Target(to, rcc.Stages.Length);
      variants = SetupConstruction.Materials(materials);
    }
    catch (SetupFileException e)
    {
      throw Fail(where, e.Message);
    }
    DrawStages(
      where,
      rcc.Stages,
      rcc.CurrentCompletedStage + 1,
      Describe(pos),
      pos,
      target,
      variants
    );
    while (rcc.CurrentCompletedStage < target)
    {
      int stage = rcc.CurrentCompletedStage + 1;
      List<ItemStack> supply;
      try
      {
        supply = SetupConstruction.Supply(World.World, rcc, stage, variants);
      }
      catch (SetupFileException e)
      {
        throw Fail(where, $"{Describe(pos)}: {e.Message}");
      }
      supply.AddRange(OwedKeys(where, rcc.Stages[stage], pos));
      PayStage(where, rcc, pos, stage, supply);
    }
    return true;
  }

  // A stage that opens ports also takes a fastener for each fixed shaft end standing against one.
  private List<ItemStack> OwedKeys(
    string where,
    ExConstructionStage stage,
    BlockPos pos
  )
  {
    if (!stage.OpensPorts || HandAssemblyGate.IsCreative(Player.Player))
      return [];
    List<ItemStack> keys =
    [
      .. HandAssemblyMachineKeys
        .OwedAt(World.World, pos)
        .GroupBy(j => j.Spec.Fastener)
        .Select(g => new ItemStack(
          World.GetItem(new AssetLocation(g.Key))
            ?? throw Fail(
              where,
              $"{Describe(pos)} meets a shaft keyed with {g.Key}, which is no registered item."
            ),
          g.Sum(j => j.Spec.PerJoint)
        )),
    ];
    if (_pack is { DrawsBlocks: true } && !_pack.TookStanding(pos))
      keys.ForEach(k => Draw(where, k));
    return keys;
  }

  private void PayStage(
    string where,
    ExRightClickConstruction rcc,
    BlockPos pos,
    int stage,
    List<ItemStack> supply
  )
  {
    BlockPos click =
      SetupConstruction.ClickCell(World.Accessor, pos)
      ?? throw Fail(
        where,
        $"stage {stage} of {Describe(pos)} cannot be paid: no cell of it has a selection box at stage {rcc.CurrentCompletedStage}."
      );
    ItemStack? tool = null;
    string? drawn = null;
    if (rcc.Stages[stage].Tool is { } pattern)
      try
      {
        tool = SetupTools.Held(World.World, pattern, _pack, out drawn);
      }
      catch (InvalidOperationException e)
      {
        throw Fail(where, $"stage {stage} of {Describe(pos)}: {e.Message}");
      }
    if (drawn != null)
      Draw(where, drawn, 1);
    ItemStack? offHand;
    string? offDrawn;
    try
    {
      offHand = SetupTools.OffHand(
        World.World,
        rcc.Stages[stage],
        tool,
        _pack,
        out offDrawn
      );
    }
    catch (InvalidOperationException e)
    {
      Give(tool);
      throw Fail(where, $"stage {stage} of {Describe(pos)}: {e.Message}");
    }
    if (offDrawn != null)
      Draw(where, offDrawn, 1);
    bool answered = ClickStage(
      where,
      click,
      supply,
      tool,
      offHand,
      out ItemStack? toolLeft
    );
    Give(toolLeft);
    Give(offHand);
    if (rcc.CurrentCompletedStage == stage)
      return;
    string given = string.Join(
      ", ",
      supply.Select(s => $"{s.Collectible.Code} x {s.StackSize}")
    );
    throw Fail(
      where,
      $"stage {stage} of {Describe(pos)} was not built: OnBlockInteractStart answered {answered} with {(given.Length == 0 ? "nothing" : given)} in the hotbar"
        + (tool == null ? "" : $" and {tool.Collectible.Code} in the main hand")
        + (
          offHand == null
            ? ""
            : $" and {offHand.Collectible.Code} in the off hand"
        )
        + "."
    );
  }

  private bool ClickStage(
    string where,
    BlockPos pos,
    List<ItemStack> supply,
    ItemStack? tool,
    ItemStack? offHand,
    out ItemStack? toolLeft
  )
  {
    toolLeft = null;
    InventoryGeneric hotbar = Player.Hotbar;
    if (
      supply.Count
      > hotbar.Count - (tool == null ? 0 : 1) - (offHand == null ? 0 : 1)
    )
      throw Fail(
        where,
        $"a stage of {Describe(pos)} asks for {supply.Count} stacks and the hotbar has {hotbar.Count} slots."
      );
    ItemStack?[] laid = SetupConstruction.Lay(
      hotbar.Count,
      Player.ActiveNumber,
      supply,
      tool
    );
    for (int i = 0; i < hotbar.Count; i++)
      hotbar[i].Itemstack = laid[i];
    try
    {
      Player.HoldOffHand(offHand);
      return Player.Interact(
        pos,
        null,
        false,
        false,
        false,
        0f,
        BlockFacing.SOUTH,
        null
      );
    }
    finally
    {
      if (tool != null)
        toolLeft = hotbar[Player.ActiveNumber].Itemstack;
      foreach (ItemSlot slot in hotbar)
        slot.Itemstack = null;
    }
  }

  private void Complete(
    BlockPos pos,
    string where,
    JToken? to = null,
    JToken? materials = null
  )
  {
    Block block = World.GetBlock(pos);
    BlockEntity be =
      World.GetBlockEntity(pos)
      ?? throw Fail(
        where,
        $"cell {Describe(pos)} has no block entity to complete."
      );
    try
    {
      SetupConstruction.RequireConstruction(
        to,
        be.GetBehavior<ExRightClickConstructable>() != null,
        $"{block.Code} at {Describe(pos)}"
      );
    }
    catch (SetupFileException e)
    {
      throw Fail(where, e.Message);
    }
    bool completed = false;
    if (SetupStructureCheck.IsMultiblock(block, be))
    {
      var multiblock = (BlockEntityMultiblockStructure)be;
      CompleteConstruction(be, pos, where, to, materials);
      if (
        be.GetBehavior<ExRightClickConstructable>()?.Construction
          is { } anchorRcc
        && SetupConstruction.Target(to, anchorRcc.Stages.Length)
          < anchorRcc.Stages.Length - 1
      )
        return;
      StructureRig rig = StructureRig
        .Around(World, multiblock, multiblock.LayoutAngle)
        .Raise();
      bool carried = _pack?.TookStanding(pos) ?? false;
      foreach (var (at, raised) in rig.Raised)
      {
        _laid.Add((at.X, at.Y, at.Z));
        _raised[at.Copy()] = (
          rig.Cells.First(c => c.Pos.Equals(at)).Wanted,
          raised
        );
        if (!carried)
          DrawBlock(where, raised, at, Describe(pos));
      }
      foreach (var (at, _) in rig.UnfinishedParts())
        if (!at.Equals(pos))
          CompleteConstruction(World.GetBlockEntity(at)!, at, where);
      HashSet<long> own = _listeners.GetValueOrDefault(pos) ?? [];
      for (int i = 0; i < 2 && !multiblock.StructureComplete; i++)
        World.AdvanceBlockEntityTime(3000, own);
      if (!multiblock.StructureComplete)
        throw Fail(
          where,
          $"{block.Code} at {Describe(pos)} did not complete: {rig.Missing} cells unsatisfied.{rig.MissingReport}"
        );
      completed = true;
    }
    else if (CompleteConstruction(be, pos, where, to, materials))
      completed = true;
    if (!completed)
      throw Fail(
        where,
        $"{block.Code} at {Describe(pos)} is neither a multiblock nor a construction, so it has nothing to complete."
      );
  }

  #endregion

  #region Steps

  private BlockPos At(SetupStep step, string key) =>
    SetupPosition
      .Parse(step.Body[key], new SetupJson.Where(_file.Name, step.Path).In(key))
      .Resolve(View);

  private int _refusalMark;

  // Calls the substitutes every tick reads through record while a setup runs; no step reads that record.
  private const int CallsKept = 1_000;

  private void RunSteps()
  {
    World.KeepCalls(CallsKept);
    RunSteps(Model.Steps);
  }

  private void JoinLines()
  {
    if (_joined)
      return;
    SetupMechanical.Join(World);
    _joined = true;
  }

  private void RunSteps(IEnumerable<SetupStep> steps)
  {
    foreach (SetupStep step in steps)
    {
      if (step.Kind is "place" or "complete" or "fill" or "run")
        _joined = false;
      else
        JoinLines();
      if (step.Kind != "expect")
        _refusalMark = Refused().Count();
      foreach (var (code, count) in step.Draws)
        Draw(step.Path, code, count);
      try
      {
        Dispatch(step);
      }
      // The harness's own failures name their step already.
      catch (Exception e)
        when (e.TargetSite?.DeclaringType?.Assembly
          != typeof(SetupScene).Assembly
        )
      {
        throw new InvalidOperationException(
          $"{_file.Name}: {step.Path}: {e.GetType().Name}: {e.Message}",
          e
        );
      }
      foreach (var (code, count) in step.Gives)
        _pack?.Give(code, count);
      GiveSpawns();
      Observer?.Invoke(this);
    }
  }

  private void Dispatch(SetupStep step)
  {
    switch (step.Kind)
    {
      case "place":
        PlaceStep(step);
        break;
      case "complete":
        Complete(
          PositionOf((string)step.Body["of"]!),
          step.Path,
          step.Body["to"],
          step.Body["materials"]
        );
        break;
      case "fill":
        FillStep(step);
        break;
      case "dig":
        DigStep(step);
        break;
      case "run":
        RunStep(step);
        break;
      case "insert":
        InsertStep(step);
        break;
      case "set":
        SetStep(step);
        break;
      case "call":
        CallStep(step);
        break;
      case "power":
        PowerStep(step);
        break;
      case "break":
        BreakStep(step);
        break;
      case "interact":
        InteractStep(step);
        break;
      case "use":
        UseStep(step);
        break;
      case "window":
        WindowStep(step);
        break;
      case "ignite":
        IgniteStep(step);
        break;
      case "craft":
        CraftStep(step);
        break;
      case "expect":
        ExpectStep(step);
        break;
      case "wait":
        WaitStep(step);
        break;
      case "advance":
        AdvanceStep(step);
        break;
      case "fillInventory":
        FillInventoryStep(step);
        break;
      case "select":
        SelectStep(step);
        break;
      case "stand":
        StandStep(step);
        break;
      case "repeat":
        RepeatStep(step);
        break;
      case "assemble":
        AssembleStep(step);
        break;
      case "takeoff":
        TakeOffStep(step);
        break;
      case "cap":
        CapStep(step);
        break;
      case "fit":
        FitStep(step);
        break;
      case "pickup":
        PickUpStep(step);
        break;
    }
  }

  private void PlaceStep(SetupStep step)
  {
    Block block = Resolve((string)step.Body["code"]!, step.Path);
    BlockPos at = At(step, "at");
    Block placed = block;
    if (HandAssemblySpec.Of(block) is { } spec)
    {
      PutByHand(
        block,
        at,
        step.Path,
        AssemblyPick.OfPlace(
          spec,
          block,
          (string?)step.Body["arms"],
          (string?)step.Body["turn"]
        ),
        FaceOf(step, (string?)step.Body["face"])
      );
      placed = World.GetBlock(at);
    }
    else
      Put(block, at, step.Path);
    if (step.Id != null)
      Record(step.Id, at, placed);
    if ((string?)step.Body["complete"] == "all")
      Complete(at, step.Path);
    RaisePlacedInBeltPath(at);
  }

  private void RaisePlacedInBeltPath(BlockPos at)
  {
    if (BeltPaths.Of(World.Api)?.OwnerAt(at) == null)
      return;
    World.Api.Event.DidPlaceBlock += Raise.Event<BlockPlacedDelegate>(
      Player.ServerPlayer!,
      0,
      new BlockSelection { Position = at.Copy() },
      null
    );
  }

  private void FillStep(SetupStep step)
  {
    Block block = Resolve((string)step.Body["code"]!, step.Path);
    BlockPos from = At(step, "from");
    BlockPos to = At(step, "to");
    var cells = new List<BlockPos>();
    var put = new List<BlockPos>();
    for (int x = Math.Min(from.X, to.X); x <= Math.Max(from.X, to.X); x++)
    for (int y = Math.Min(from.Y, to.Y); y <= Math.Max(from.Y, to.Y); y++)
    for (int z = Math.Min(from.Z, to.Z); z <= Math.Max(from.Z, to.Z); z++)
    {
      var cell = new BlockPos(x, y, z);
      cells.Add(cell);
      if (World.GetBlock(cell).Code?.Equals(block.Code) != true)
      {
        Put(block, cell, step.Path, draws: false);
        put.Add(cell);
      }
    }
    DrawMetal(step.Path, put);
    if (step.Id != null)
      _placed[step.Id] = new SetupPlacement(cells[0], cells);
  }

  private void DigStep(SetupStep step)
  {
    bool one = step.Body["at"] != null;
    BlockPos from = At(step, one ? "at" : "from");
    BlockPos to = one ? from : At(step, "to");
    List<BlockPos> cells = SetupDig.Cells(
      Model,
      from,
      to,
      new SetupJson.Where(_file.Name, $"{step.Path} (dig)")
    );
    SetupDig.Dig(View, cells);
    foreach (BlockPos cell in cells)
      _laid.Remove((cell.X, cell.Y, cell.Z));
    if (step.Id != null)
      _placed[step.Id] = new SetupPlacement(cells[0], cells);
  }

  #endregion
}
#endif
