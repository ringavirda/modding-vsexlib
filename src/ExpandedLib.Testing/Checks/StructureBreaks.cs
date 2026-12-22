#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ExpandedLib.Blocks;
using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using ExpandedLib.Machines;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace ExpandedLib.Testing;

/// <summary>Stands up every block that reserves filler cells or carries construction stages, from a
/// mod's code-first definitions or from the JSON blocks <see cref="TestWorld.LoadAssets"/> loaded,
/// and breaks it as a survival player, through the engine's break and removal hooks
/// (<see cref="TestWorld.BreakRunsBlockHooks"/>, <see cref="TestWorld.RunsRemovalHooks"/>).</summary>
/// <remarks>A structure with construction stages is paid stage by stage through its own
/// interaction, <see cref="ExRightClickConstruction"/>, in each <see cref="Payment"/>, and
/// broken from every cell that has a selection box at each stage, partly built or complete, and a
/// stage at which no cell has one fails; one without is broken from every cell. A break passes when
/// nothing throws, no cell of the structure is left standing, and the drops are the block's: what its block behaviours and its resolved <c>drops</c> yield, as the
/// game's own <see cref="Block.GetDrops"/> combines them (its <c>drops</c> alone when its class
/// overrides that method), plus stage 0's materials and what every paid stage took, at the
/// configured salvage ratio.</remarks>
public static class StructureBreaks
{
  /// <summary>How a player pays a construction stage.</summary>
  public enum Payment
  {
    /// <summary>A survival player, from the hotbar.</summary>
    Survival,

    /// <summary>A creative player holding Ctrl, whom the game charges nothing and records as
    /// having paid <c>wood</c> oak and <c>metal</c> iron.</summary>
    CreativeWithCtrl,

    /// <summary>A creative player without Ctrl, who pays from the hotbar as in survival.</summary>
    Creative,
  }

  /// <summary>What a run covered, every break that failed, one line each, and what each break
  /// spawned.</summary>
  /// <param name="Blocks">Definitions or blocktypes stood up.</param>
  /// <param name="Variants">Concrete block variants stood up across them.</param>
  /// <param name="Breaks">Breaks performed, one per structure broken from one cell.</param>
  /// <param name="Failures">Every failed break, one line each.</param>
  /// <param name="Spawned">Every break that ran, in run order, with the stacks it spawned.</param>
  public sealed record Result(
    int Blocks,
    int Variants,
    int Breaks,
    IReadOnlyList<string> Failures,
    IReadOnlyList<Spawn> Spawned
  );

  /// <summary>The stacks one break spawned into the world through <c>SpawnItemEntity</c>, whatever
  /// spawned them: the block's drops, its block entity's contents, or its construction
  /// refund.</summary>
  /// <param name="Code">The variant broken.</param>
  /// <param name="Stage">The construction stage it was built to; null for a structure without
  /// stages.</param>
  /// <param name="Cell">The cell it was broken from: -1 the principal, else the index of a filler
  /// cell, ordered by X, then Y, then Z.</param>
  /// <param name="Stacks">Every stack spawned from the break on, those of a break that threw
  /// included.</param>
  /// <param name="Paid">How its stages were paid; null for a structure without stages or one built
  /// to stage 0.</param>
  public sealed record Spawn(
    string Code,
    int? Stage,
    int Cell,
    IReadOnlyList<ItemStack> Stacks,
    Payment? Paid
  );

  private static readonly BlockPos At = new(64, 64, 64);

  /// <summary>Blocks along X between the principals a run over one world places.</summary>
  private const int Stride = 32;

  /// <summary>Breaks each definition in <paramref name="defs"/> that declares <c>fillerOffsets</c> (plain or by type)
  /// or an <c>ExRightClickConstructable</c> behaviour, in every variant it registers.</summary>
  /// <remarks>Each variant is stood up in a world of its own, every break at a site of its own, so variants may be
  /// broken side by side; the result lists them in the order the serial run would. When the environment variable <see
  /// cref="MatrixVariable"/> names a file, the run writes it as a table of each definition's variants, filler cells,
  /// stages, breaks and seconds, replacing the file at the process's first run.</remarks>
  /// <param name="assemblies">The assemblies whose registered classes the definitions name, exlib's own included;
  /// exlib's structure filler is taken from them.</param>
  /// <param name="prepare">Runs on each fresh world before the structure is placed, to register the network types and
  /// mod systems its block entities need; it may run on several threads at once when <paramref
  /// name="maxDegreeOfParallelism"/> is above 1.</param>
  /// <param name="maxDegreeOfParallelism">The most variants broken at once; 1 breaks them one after the other on the
  /// calling thread. Values below 1 count as 1.</param>
  /// <param name="sample">Which definitions and breaks are covered, and which stages of a definition it breaks in part
  /// (<see cref="BreakSample.Parts"/>); all of them when null.</param>
  public static Result Run(
    IEnumerable<ExBlockDef> defs,
    IReadOnlyList<Assembly> assemblies,
    Action<TestWorld>? prepare = null,
    int maxDegreeOfParallelism = 1,
    BreakSample? sample = null
  )
  {
    sample ??= BreakSample.Whole;
    ExBlockDef fillerDef = ExDefinitions
      .DefinitionsOf(typeof(BlockStructureFiller), "exlib")
      .Single();
    var variants =
      new List<(
        ExBlockDef Def,
        DefinitionCodes.Registered Variant,
        bool DeclaresStages,
        Coverage Coverage
      )>();
    int blocks = 0;

    foreach (
      ExBlockDef def in defs.Where(d =>
        InScope(d) && sample.Takes($"{d.Domain}:{d.Code}")
      )
    )
    {
      blocks++;
      bool declaresStages = RccProperties(def.ToJson()) != null;
      bool first = true;
      foreach (
        DefinitionCodes.Registered variant in DefinitionCodes.Expand(def)
      )
      {
        variants.Add((def, variant, declaresStages, sample.CoverageOf(first)));
        first = false;
      }
    }

    var tags = new SharedTagRegistries();
    tags.Bind();
    TestWorld Stand()
    {
      var world = new TestWorld { SharedTags = tags };
      world.RegisterClasses([.. assemblies]);
      world.RegisterClass("Animatable", typeof(BEBehaviorAnimatable));
      world.RegisterClass(
        "BlockEntityInteract",
        typeof(BlockBehaviorBlockEntityInteract)
      );
      var power = new MechanicalPowerMod();
      world.Mods.Register(power);
      power.Start(world.Api);
      prepare?.Invoke(world);
      world.DefineBlock(fillerDef, DefinitionCodes.Expand(fillerDef).Single());
      return world;
    }

    var tallies = new Tally[variants.Count];
    var rows = new MatrixRow[variants.Count];
    try
    {
      Parallel.For(
        0,
        variants.Count,
        new ParallelOptions
        {
          MaxDegreeOfParallelism = Math.Max(1, maxDegreeOfParallelism),
        },
        at =>
        {
          (
            ExBlockDef def,
            DefinitionCodes.Registered variant,
            bool stages,
            Coverage coverage
          ) = variants[at];
          var tally = new Tally();
          var watch = Stopwatch.StartNew();
          using TestWorld world = Stand();
          Block? block = null;
          Shape shape = BreakVariant(
            variant.Code,
            stages,
            built => sample.TakesStage(def, built),
            () =>
              new Site(
                world,
                new BlockPos(At.X + Stride * world.BreakSites++, At.Y, At.Z),
                () => block ??= world.DefineBlock(def, variant)
              ),
            tally,
            coverage
          );
          tallies[at] = tally;
          rows[at] = new MatrixRow(
            $"{def.Domain}:{def.Code}",
            variant.Code,
            shape.Cells,
            shape.Stages,
            tally.Breaks,
            watch.Elapsed.TotalSeconds
          );
        }
      );
    }
    catch (AggregateException e)
    {
      ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();
    }
    if (
      Environment.GetEnvironmentVariable(MatrixVariable) is { Length: > 0 } path
    )
      WriteMatrix(path, rows);

    var merged = new Tally();
    foreach (Tally tally in tallies)
    {
      merged.Breaks += tally.Breaks;
      merged.Failures.AddRange(tally.Failures);
      merged.Spawned.AddRange(tally.Spawned);
    }
    return new Result(
      blocks,
      variants.Count,
      merged.Breaks,
      merged.Failures,
      merged.Spawned
    );
  }

  /// <summary>Breaks each block of <paramref name="world"/> whose attributes carry
  /// <c>fillerOffsets</c> or whose entity behaviours include <c>ExRightClickConstructable</c>, one
  /// variant per block, each at its own principal 32 blocks along X from the last, a later run on
  /// the same world continuing past the earlier run's.</summary>
  /// <remarks>Registers and starts a <see cref="MechanicalPowerMod"/> when the world holds none;
  /// gives each block it breaks, and each <see cref="BlockStructureFiller"/>, the world's api, its
  /// resolved <c>drops</c> and one <see cref="Block.OnLoaded"/>; registers a stand-in for every drop
  /// and material the world lacks; clears <see cref="TestWorld.Drops"/> before each break and keeps
  /// what a break leaves. A block that cannot be stood up or broken is a failure line.</remarks>
  /// <param name="world">A world <see cref="TestWorld.LoadAssets"/> loaded, holding the network
  /// types and mod systems the block entities need.</param>
  /// <param name="include">Which in-scope blocks to break; all of them when null.</param>
  /// <param name="sample">Which blocks and breaks are covered; every break of every block when
  /// null. A block type's first variant in code order is its first.</param>
  /// <returns>The blocktypes (codes less their variant parts) and the variants covered.</returns>
  /// <exception cref="Exception">What a filler's <see cref="Block.OnLoaded"/> throws.</exception>
  public static Result Run(
    TestWorld world,
    System.Func<Block, bool>? include = null,
    BreakSample? sample = null
  )
  {
    sample ??= BreakSample.Whole;
    if (world.Mods.GetModSystem<MechanicalPowerMod>() == null)
    {
      var power = new MechanicalPowerMod();
      world.Mods.Register(power);
      power.Start(world.Api);
    }
    foreach (Block filler in world.World.Blocks.OfType<BlockStructureFiller>())
      Ready(world, filler);

    List<Block> scoped =
    [
      .. world
        .World.Blocks.Where(b =>
          InScope(b) && (include?.Invoke(b) ?? true) && sample.Takes(TypeOf(b))
        )
        .OrderBy(b => b.Code.ToString(), StringComparer.Ordinal),
    ];
    var tally = new Tally();
    var seen = new HashSet<string>();
    foreach (Block block in scoped)
    {
      bool ready = false;
      BreakVariant(
        block.Code.ToString(),
        HasConstruction(block),
        _ => true,
        () =>
          new Site(
            world,
            new BlockPos(At.X + Stride * world.BreakSites++, At.Y, At.Z),
            () =>
            {
              if (!ready)
                Ready(world, block);
              ready = true;
              return block;
            }
          ),
        tally,
        sample.CoverageOf(seen.Add(TypeOf(block)))
      );
    }
    int blocks = scoped.Select(TypeOf).Distinct().Count();
    return new Result(
      blocks,
      scoped.Count,
      tally.Breaks,
      tally.Failures,
      tally.Spawned
    );
  }

  /// <summary>The most breaks a code-first <see cref="Run(IEnumerable{ExBlockDef}, IReadOnlyList{Assembly}, Action{TestWorld}?, int, BreakSample?)"/>
  /// under <paramref name="sample"/> counts for <paramref name="def"/>, read from the definition alone: every
  /// variant at every stage it declares and the sample takes, each with the most filler cells any of its
  /// <c>fillerOffsets</c> lists.</summary>
  /// <remarks>A run counts fewer where a stage stands with fewer cells or a cell has no selection box.</remarks>
  /// <param name="def">The definition.</param>
  /// <param name="sample">Which breaks are covered; every break when null.</param>
  /// <returns>0 when <paramref name="def"/> is not in scope (<see cref="InScope(ExBlockDef)"/>) or the sample
  /// does not take its type.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="def"/> is null.</exception>
  [CheckHelper(
    "the breaks a definition asks for, which PartsFor holds a part to; Run reports the failures"
  )]
  public static int CaseBound(ExBlockDef def, BreakSample? sample = null)
  {
    ArgumentNullException.ThrowIfNull(def);
    sample ??= BreakSample.Whole;
    if (!InScope(def) || !sample.Takes($"{def.Domain}:{def.Code}"))
      return 0;
    JObject json = DefinitionLayouts.Resolved(def);
    int cells = MostFillerCells(json);
    int top = Math.Max(StagesDeclared(json), 1);
    int bound = 0;
    int variants = DefinitionCodes.Expand(def).Count();
    for (int at = 0; at < variants; at++)
    {
      Coverage coverage = sample.CoverageOf(at == 0);
      for (int built = 0; built < top; built++)
        if (sample.TakesStage(def, built))
          foreach (
            (Payment? _, bool principalOnly) in PaymentsAt(coverage, built, top)
          )
            bound += principalOnly ? 1 : cells + 1;
    }
    return bound;
  }

  /// <summary>The fewest parts (<see cref="BreakSample.WithPart"/>) <paramref name="def"/>'s stages deal
  /// into under <paramref name="sample"/> with no part's <see cref="CaseBound"/> above
  /// <paramref name="cap"/>.</summary>
  /// <param name="def">The definition.</param>
  /// <param name="sample">Which breaks are covered; a part it already gives <paramref name="def"/> is
  /// replaced.</param>
  /// <param name="cap">The most cases a part may hold, 1 or more.</param>
  /// <returns>1 when the whole definition fits; its stage count, one stage a part, when one stage alone
  /// passes <paramref name="cap"/>.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="def"/> or <paramref name="sample"/> is
  /// null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="cap"/> is below 1.</exception>
  [CheckHelper(
    "the parts a definition is broken in under a cap; Run reports the failures"
  )]
  public static int PartsFor(ExBlockDef def, BreakSample sample, int cap)
  {
    ArgumentNullException.ThrowIfNull(def);
    ArgumentNullException.ThrowIfNull(sample);
    ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1);
    int top = Math.Max(StagesDeclared(def.ToJson()), 1);
    for (int of = 1; of < top; of++)
      if (
        Enumerable
          .Range(0, of)
          .All(part => CaseBound(def, sample.WithPart(def, part, of)) <= cap)
      )
        return of;
    return top;
  }

  private static int MostFillerCells(JObject json) =>
    new[] { json["attributes"]?["fillerOffsets"] }
      .Concat(
        (json["attributesByType"] as JObject)
          ?.Properties()
          .Select(p => p.Value["fillerOffsets"])
          ?? []
      )
      .Select(offsets => (offsets as JArray)?.Count ?? 0)
      .Max();

  private static int StagesDeclared(JObject json) =>
    (RccProperties(json)?["stages"] as JArray)?.Count ?? 0;

  private static string TypeOf(Block block) =>
    $"{block.Code.Domain}:{block.CodeWithoutParts(block.Variant.Count)}";

  /// <summary>Whether <paramref name="def"/> reserves filler cells or carries construction
  /// stages.</summary>
  public static bool InScope(ExBlockDef def)
  {
    JObject json = DefinitionLayouts.Resolved(def);
    bool fillers =
      json["attributes"]?["fillerOffsets"] != null
      || (json["attributesByType"] as JObject)
        ?.Properties()
        .Any(p => p.Value["fillerOffsets"] != null) == true;
    return fillers || RccProperties(json) != null;
  }

  private static bool InScope(Block block) =>
    BlockLayouts.FillerOffsets(block)?.Exists == true || HasConstruction(block);

  private static bool HasConstruction(Block block) =>
    block.BlockEntityBehaviors?.Any(b => b.Name == "ExRightClickConstructable")
    == true;

  private static JToken? RccProperties(JToken json) =>
    (json["entityBehaviors"] as JArray)
      ?.FirstOrDefault(b => (string?)b["name"] == "ExRightClickConstructable")
      ?["properties"];

  /// <summary>Gives <paramref name="block"/> <paramref name="world"/>'s api, resolves its
  /// <c>drops</c> there, registering a stand-in for each it does not hold, and runs its
  /// <see cref="Block.OnLoaded"/>, as the engine does once the object loader is done.</summary>
  internal static void Ready(TestWorld world, Block block)
  {
    ReflectionHelpers.SetField(block, "api", world.Api);
    foreach (BlockDropItemStack drop in block.Drops ?? [])
    {
      Resolvable(world, drop.Code.ToString(), drop.Type);
      drop.Resolve(world.World, "StructureBreaks", block.Code);
    }
    GameStatics.Load(block, world.Api);
  }

  /// <summary>Where one break stands its structure up: the world, the principal's position, and the
  /// block to place there.</summary>
  private sealed record Site(
    TestWorld World,
    BlockPos At,
    System.Func<Block> Block
  );

  /// <summary>Variable naming the file a run writes its break matrix to.</summary>
  [CheckHelper("names the file variable a run writes its matrix to")]
  public const string MatrixVariable = "EXLIB_BREAK_MATRIX";

  /// <summary>How much of one variant's breaks a run covers.</summary>
  internal enum Coverage
  {
    /// <summary>Every cell at every stage in every payment.</summary>
    Full,

    /// <summary>Every cell at every stage paid in survival, the other payments from the principal.</summary>
    Cells,

    /// <summary>The principal unpaid and the principal fully paid in survival.</summary>
    Principal,
  }

  private readonly record struct Shape(int Stages, int Cells);

  private sealed record MatrixRow(
    string Type,
    string Variant,
    int Cells,
    int Stages,
    int Cases,
    double Seconds
  );

  private static bool _matrixStarted;
  private static readonly object MatrixLock = new();

  private static void WriteMatrix(string path, MatrixRow[] rows)
  {
    var lines = new List<string>();
    lock (MatrixLock)
    {
      if (!_matrixStarted)
        lines.Add("type\tvariants\tcells\tstages\tcases\tseconds");
      foreach (IGrouping<string, MatrixRow> type in rows.GroupBy(r => r.Type))
        lines.Add(
          string.Join(
            "\t",
            type.Key,
            type.Count(),
            string.Join("/", type.Select(r => r.Cells).Distinct().Order()),
            string.Join("/", type.Select(r => r.Stages).Distinct().Order()),
            type.Sum(r => r.Cases),
            type.Sum(r => r.Seconds).ToString("F1")
          )
        );
      lines.Add(
        string.Join(
          "\t",
          "total",
          rows.Length,
          "",
          "",
          rows.Sum(r => r.Cases),
          rows.Sum(r => r.Seconds).ToString("F1")
        )
      );
      if (_matrixStarted)
        File.AppendAllLines(path, lines);
      else
        File.WriteAllLines(path, lines);
      _matrixStarted = true;
    }
  }

  private sealed class Tally
  {
    public List<string> Failures { get; } = [];
    public List<Spawn> Spawned { get; } = [];
    public int Breaks { get; set; }
  }

  /// <summary>Breaks the variant <paramref name="code"/> as <paramref name="coverage"/> asks at each
  /// stage <paramref name="takesStage"/> takes, each stage past 0 paid in a <see cref="Payment"/>, the stage count taken from the structure
  /// stood up at the first <paramref name="stand"/> site and each break at a fresh one, whose own
  /// filler count bounds the cells broken at its stage and payment.</summary>
  /// <returns>The stage count and the most filler cells a structure stood up with.</returns>
  private static Shape BreakVariant(
    string code,
    bool declaresStages,
    System.Func<int, bool> takesStage,
    System.Func<Site> stand,
    Tally tally,
    Coverage coverage
  )
  {
    int stages = StageCount(stand(), code, declaresStages, tally.Failures);
    if (stages < 0)
      return default;
    int top = Math.Max(stages, 1);
    int mostCells = 0;
    for (int built = 0; built < top; built++)
    {
      if (!takesStage(built))
        continue;
      foreach (
        (Payment? payment, bool principalOnly) in PaymentsAt(
          coverage,
          built,
          top
        )
      )
      {
        int cells = 0;
        for (int cell = -1; cell < cells; cell++)
        {
          string? failure = BreakOnce(
            stand(),
            code,
            stages == 0 ? null : built,
            payment,
            cell,
            principalOnly,
            tally.Spawned,
            out bool unstood,
            out int fillerCount,
            out bool unselectable
          );
          if (cell < 0)
          {
            cells = principalOnly ? 0 : fillerCount;
            mostCells = Math.Max(mostCells, fillerCount);
          }
          if (!unselectable)
            tally.Breaks++;
          if (failure != null)
            tally.Failures.Add(failure);
          if (unstood)
            break;
        }
      }
    }
    return new Shape(stages, mostCells);
  }

  /// <summary>The payments <paramref name="coverage"/> breaks stage <paramref name="built"/> of
  /// <paramref name="top"/> in, null for stage 0, each with whether only the principal is broken; none
  /// when it skips the stage.</summary>
  private static IEnumerable<(Payment? Payment, bool PrincipalOnly)> PaymentsAt(
    Coverage coverage,
    int built,
    int top
  )
  {
    if (coverage == Coverage.Principal && built != 0 && built != top - 1)
      yield break;
    Payment?[] payments =
      built == 0 ? [null]
      : coverage == Coverage.Principal ? [Payment.Survival]
      : [.. Enum.GetValues<Payment>()];
    foreach (Payment? payment in payments)
      yield return (
        payment,
        coverage == Coverage.Principal
          || (
            coverage == Coverage.Cells
            && payment is not (null or Payment.Survival)
          )
      );
  }

  /// <summary>The number of construction stages the variant at <paramref name="site"/> stands up
  /// with (0 when it declares none), or -1 after recording why it could not be stood up.</summary>
  private static int StageCount(
    Site site,
    string code,
    bool declaresStages,
    List<string> failures
  )
  {
    try
    {
      Block block = site.Block();
      Place(site.World, site.At, block);
      if (Construction(site.World, site.At) is { } behavior)
        return Rcc(behavior).Stages.Length;
      if (!declaresStages)
        return 0;
      failures.Add(
        $"{code} declares construction stages but stands up without them"
      );
      return -1;
    }
    catch (Exception e)
    {
      failures.Add($"{code} could not be stood up: {Describe(e)}");
      return -1;
    }
  }

  private static BlockPos[] FillersAt(TestWorld world, BlockPos at) =>
    [
      .. world
        .FillersOf(at)
        .OrderBy(p => p.X)
        .ThenBy(p => p.Y)
        .ThenBy(p => p.Z),
    ];

  private static void Place(TestWorld world, BlockPos at, Block block)
  {
    world.Place(at, block);
    block.OnBlockPlaced(world.World, at, new ItemStack(block));
  }

  private static ExRightClickConstructable? Construction(
    TestWorld world,
    BlockPos at
  ) => world.GetBlockEntity(at)?.GetBehavior<ExRightClickConstructable>();

  private static ExRightClickConstruction Rcc(
    ExRightClickConstructable behavior
  ) => (ExRightClickConstruction)ReflectionHelpers.GetField(behavior, "rcc")!;

  /// <summary>Stands the variant <paramref name="code"/> up at <paramref name="site"/>, which no earlier break used, pays it to
  /// stage <paramref name="built"/> (null for a structure without stages) in
  /// <paramref name="payment"/>, breaks it from <paramref name="cell"/> (-1 the principal, else a
  /// filler cell's index) and adds what the break spawned to <paramref name="spawned"/>.</summary>
  /// <param name="principalOnly">The run visits no filler cell, so a principal with no selection box at
  /// the stage is replaced by the first filler cell that has one.</param>
  /// <param name="noMoreCells">Set when the structure could not be stood up, so no later cell can be
  /// broken.</param>
  /// <param name="fillerCount">The filler cells the structure stood up with, 0 when it could not be
  /// stood up.</param>
  /// <returns>Why the break failed, or null when it passed.</returns>
  private static string? BreakOnce(
    Site site,
    string code,
    int? built,
    Payment? payment,
    int cell,
    bool principalOnly,
    List<Spawn> spawned,
    out bool noMoreCells,
    out int fillerCount,
    out bool unselectable
  )
  {
    try
    {
      return BreakAs(
        site,
        code,
        built,
        payment,
        cell,
        principalOnly,
        spawned,
        out noMoreCells,
        out fillerCount,
        out unselectable
      );
    }
    finally
    {
      site.World.ForgetCalls();
      site.World.ForgetMadeUpValues();
    }
  }

  private static string? BreakAs(
    Site site,
    string code,
    int? built,
    Payment? payment,
    int cell,
    bool principalOnly,
    List<Spawn> spawned,
    out bool noMoreCells,
    out int fillerCount,
    out bool unselectable
  )
  {
    noMoreCells = false;
    fillerCount = 0;
    unselectable = false;
    TestWorld world = site.World;
    BlockPos at = site.At;
    string where = cell < 0 ? "the principal" : $"filler cell {cell}";
    string stage =
      (built is { } k0 ? $" at stage {k0}" : "")
      + (payment is { } how ? " " + Describe(how) : "");
    Block block;
    BlockPos[] fillers;
    var expected = new Dictionary<string, (float Low, float High)>();
    TestPlayer player = world.Player();
    player.GameMode = EnumGameMode.Survival;
    try
    {
      block = site.Block();
      Place(world, at, block);
      fillers = FillersAt(world, at);
      fillerCount = fillers.Length;
      if (built is { } k && Construction(world, at) is { } behavior)
        Pay(
          world,
          at,
          block,
          behavior,
          k,
          payment ?? Payment.Survival,
          expected
        );
      AddOwnDrops(world, at, block, player.Player, expected);
    }
    catch (Exception e)
    {
      noMoreCells = true;
      return $"{code}{stage} could not be stood up: {Describe(e)}";
    }

    bool Selects(BlockPos p) =>
      world.GetBlock(p).GetSelectionBoxes(world.Accessor, p) is { Length: > 0 };
    BlockPos target = cell < 0 ? at : fillers[cell];
    if (cell < 0 && principalOnly && !Selects(at))
      target = fillers.FirstOrDefault(Selects) ?? at;
    if (cell < 0 && !fillers.Prepend(at).Any(Selects))
      return $"{code}{stage} has no cell with a selection box to break from";
    if (!Selects(target))
    {
      unselectable = true;
      return default;
    }
    world.Drops.Clear();
    try
    {
      world.Accessor.BreakBlock(target, player.Player);
    }
    catch (Exception e)
    {
      return $"{code}{stage} broken from {where} threw {Describe(e)}";
    }
    finally
    {
      spawned.Add(new Spawn(code, built, cell, [.. world.Drops], payment));
    }

    var standing = fillers
      .Prepend(at)
      .Where(p => world.GetBlock(p).Id != 0)
      .ToList();
    if (standing.Count > 0)
      return $"{code}{stage} broken from {where} left "
        + string.Join(
          ", ",
          standing.Select(p => $"{p} ({world.GetBlock(p).Code})")
        );

    return DropMismatch(world.Drops, expected) is { } mismatch
      ? $"{code}{stage} broken from {where} {mismatch}"
      : null;
  }

  /// <summary>Adds to <paramref name="expected"/> what <paramref name="block"/> at
  /// <paramref name="pos"/> drops by the rule of the game's own <see cref="Block.GetDrops"/>, or
  /// its resolved <c>drops</c> alone when its class overrides that method.</summary>
  /// <remarks>The game's rule: each block behaviour's drops in order, and after them the resolved
  /// <c>drops</c> (the block itself when the definition names none) unless a behaviour prevented
  /// the default; a behaviour that prevents what follows leaves only its own. Runs each
  /// behaviour's <see cref="BlockBehavior.GetDrops"/> in the test world as
  /// <paramref name="player"/> breaking it, and takes its stacks at the size that one call
  /// returns.</remarks>
  private static void AddOwnDrops(
    TestWorld world,
    BlockPos pos,
    Block block,
    IPlayer player,
    Dictionary<string, (float Low, float High)> expected
  )
  {
    var fromBehaviors = new List<ItemStack>();
    bool preventDefault = false;
    float multiplier = 1f;
    BlockBehavior[] behaviors = TakesTheGamesDrops(block)
      ? block.BlockBehaviors ?? []
      : [];
    foreach (BlockBehavior behavior in behaviors)
    {
      EnumHandling handled = EnumHandling.PassThrough;
      ItemStack[]? stacks = behavior.GetDrops(
        world.World,
        pos,
        player,
        ref multiplier,
        ref handled
      );
      if (handled == EnumHandling.PreventSubsequent)
      {
        fromBehaviors = [.. stacks ?? []];
        preventDefault = true;
        break;
      }
      fromBehaviors.AddRange(stacks ?? []);
      preventDefault |= handled == EnumHandling.PreventDefault;
    }

    foreach (ItemStack stack in fromBehaviors)
      Expect(
        expected,
        stack.Collectible.Code.ToString(),
        stack.StackSize,
        stack.StackSize
      );
    if (preventDefault)
      return;
    foreach (BlockDropItemStack drop in block.Drops ?? [])
      if (drop.Code != null)
        Expect(
          expected,
          drop.Code.ToString(),
          (drop.Quantity.avg - drop.Quantity.var) * multiplier,
          (drop.Quantity.avg + drop.Quantity.var) * multiplier
        );
  }

  /// <summary>Whether <paramref name="block"/>'s class keeps the game's own
  /// <see cref="Block.GetDrops"/>.</summary>
  private static bool TakesTheGamesDrops(Block block) =>
    block
      .GetType()
      .GetMethod(
        nameof(Block.GetDrops),
        [
          typeof(IWorldAccessor),
          typeof(BlockPos),
          typeof(IPlayer),
          typeof(float),
        ]
      )
      ?.DeclaringType == typeof(Block);

  /// <summary>One ingredient as a stage offers it: its code with the stored keys filled and, for a
  /// wildcard, the allowed variant this stage pays it in.</summary>
  /// <param name="Pattern">The code with the stored keys filled, its wildcard kept.</param>
  /// <param name="Code">The code paid.</param>
  /// <param name="Key">The variant group the ingredient reads, or null.</param>
  /// <param name="Store">The key the ingredient stores the variant under, or null.</param>
  /// <param name="Variant">The variant paid for the wildcard, or null for an exact code.</param>
  /// <param name="Allowed">The ingredient's allowed variants; empty for an exact code.</param>
  private sealed record Offer(
    string Pattern,
    string Code,
    EnumItemClass Type,
    int Quantity,
    string? Key,
    string? Store,
    string? Variant,
    string[] Allowed
  )
  {
    public string In(string variant) => Pattern.Replace("*", variant);
  }

  /// <summary>Pays <paramref name="behavior"/>'s stages 1 to <paramref name="built"/> through its
  /// own interaction as a player paying in <paramref name="payment"/>, and adds to
  /// <paramref name="expected"/> what breaking it refunds: stage 0's materials and what each stage
  /// took, at the salvage ratio, once a stage is paid.</summary>
  /// <remarks>A wildcard ingredient is paid in its next allowed variant, one wildcard stage after
  /// another; one that names none, which the game matches against any code, in the next variant of
  /// it the world holds. An any-of ingredient is paid in the next code it matches, its whole
  /// alternatives registered first. Before paying a stage from the hotbar, a key the stage stores
  /// is offered in two variants, and the stage must refuse it. What a stage paid with Ctrl held
  /// took is what the game records: its codes with the stored keys filled.</remarks>
  /// <exception cref="InvalidOperationException">A wildcard ingredient names no allowed variant, or
  /// an any-of ingredient no whole code, and the world holds none of it, a stage is not paid, or a
  /// stage takes a stored key in two variants.</exception>
  /// <param name="click">Clicks to pay a stage in place of the behaviour's own interaction, given the stage and
  /// the payer, with the stage's materials on the hotbar and its tools in hand; null clicks the behaviour.</param>
  internal static void Pay(
    TestWorld world,
    BlockPos at,
    Block block,
    ExRightClickConstructable behavior,
    int built,
    Payment payment,
    Dictionary<string, (float Low, float High)> expected,
    Action<int, TestPlayer>? click = null
  )
  {
    ExRightClickConstruction rcc = Rcc(behavior);
    TestPlayer payer = world.Player("payer");
    payer.GameMode =
      payment == Payment.Survival
        ? EnumGameMode.Survival
        : EnumGameMode.Creative;
    payer.CtrlHeld = payment == Payment.CreativeWithCtrl;
    var paid = new List<(string Code, EnumItemClass Type, int Quantity)>();
    int turn = 0;
    for (int i = 1; i <= built; i++)
    {
      Offer[] offers = Offers(
        world,
        rcc.Stages[i],
        i,
        rcc.StoredWildCards,
        turn
      );
      foreach (Offer offer in offers)
        Resolvable(world, offer.Code, offer.Type, offer.Key, offer.Variant);
      var stores = new Dictionary<string, string>(rcc.StoredWildCards);
      foreach (Offer offer in offers.Where(o => o.Key != null))
        if (payment == Payment.CreativeWithCtrl)
        {
          stores["wood"] = "oak";
          stores["metal"] = "iron";
        }
        else
          stores[offer.Store!] = offer.Variant!;
      if (i + 1 < rcc.Stages.Length)
        foreach (
          ExConstructionIngredient next in rcc.Stages[i + 1].RequireStacks ?? []
        )
          if (
            Filled(next.Code.ToString(), stores) is var code
            && !code.Contains('*')
            && !code.Contains('{')
            && !code.StartsWith("@(", StringComparison.Ordinal)
          )
            Resolvable(world, code, next.Type);

      if (payment != Payment.CreativeWithCtrl)
        OfferMixed(world, behavior, rcc, payer, offers, i, at);

      Fill(payer.Hotbar, offers.Select(o => (o.Code, o.Type, o.Quantity)));
      int[] before = [.. payer.Hotbar.Select(s => s.StackSize)];
      Interact(world, behavior, payer, at, click);
      if (rcc.CurrentCompletedStage != i)
        throw new InvalidOperationException(
          $"stage {i} was not paid {Describe(payment)}"
        );
      for (int j = 0; j < offers.Length; j++)
      {
        int taken =
          before[j + FirstOffered] - payer.Hotbar[j + FirstOffered].StackSize;
        if (CraftWalk.AnyOf(offers[j].Pattern) != null)
        {
          if (
            offers[j].Store is { } stored
            && rcc.StoredWildCards.TryGetValue(stored, out string? kept)
          )
            paid.Add(
              (
                kept,
                offers[j].Type,
                payment == Payment.CreativeWithCtrl ? offers[j].Quantity : taken
              )
            );
        }
        else
          paid.Add(
            payment == Payment.CreativeWithCtrl
              ? (
                offers[j].Store is { } key
                && rcc.StoredWildCards.TryGetValue(key, out string? seeded)
                  ? offers[j].In(seeded)
                  : offers[j].Pattern,
                offers[j].Type,
                offers[j].Quantity
              )
              : (offers[j].Code, offers[j].Type, taken)
          );
      }
      Fill(payer.Hotbar, []);
      if (offers.Any(o => o.Variant != null))
        turn++;
    }

    float ratio =
      ExRccSettings.BrokenDropsRatio(block.Code.Domain)
      ?? block
        .BlockEntityBehaviors.First(b => b.Name == "ExRightClickConstructable")
        .properties["brokenDropsRatio"]
        .AsFloat(1f);
    foreach (ExConstructionIngredient ing in rcc.Stages[0].RequireStacks ?? [])
    {
      string code = Filled(ing.Code.ToString(), rcc.StoredWildCards);
      if (CraftWalk.AnyOf(code) != null)
      {
        if (
          ing.StoredKey is { } anyKey
          && rcc.StoredWildCards.TryGetValue(anyKey, out string? anyValue)
        )
          paid.Insert(0, (anyValue, ing.Type, ing.Quantity));
        continue;
      }
      if (
        ing.StoredKey is { } key
        && rcc.StoredWildCards.TryGetValue(key, out string? value)
      )
        code = code.Replace("*", value);
      paid.Insert(0, (code, ing.Type, ing.Quantity));
    }
    foreach ((string code, EnumItemClass type, _) in paid)
      if (!code.Contains('*') && !code.Contains('{'))
        Resolvable(world, code, type);
    for (int i = 1; i <= built; i++)
      foreach (
        ExConstructionIngredient given in rcc.Stages[i].ReturnStacks ?? []
      )
      {
        string code = Filled(given.Code.ToString(), rcc.StoredWildCards);
        int left = given.Quantity;
        for (int p = 0; p < paid.Count && left > 0; p++)
        {
          if (paid[p].Code != code)
            continue;
          int take = Math.Min(left, paid[p].Quantity);
          paid[p] = (code, paid[p].Type, paid[p].Quantity - take);
          left -= take;
        }
      }
    paid.RemoveAll(p => p.Quantity <= 0);
    if (built >= 1)
      foreach ((string code, _, int quantity) in paid)
        if (behavior.IsBrokenDropLost(code))
          Expect(
            expected,
            code,
            MathF.Floor(quantity * ratio),
            MathF.Ceiling(quantity * ratio)
          );
        else
          Expect(expected, code, quantity, quantity);
  }

  /// <summary>What stage <paramref name="index"/> offers, its stored keys filled from
  /// <paramref name="stored"/> and each wildcard paid in the allowed variant, or when it names
  /// none the variant <paramref name="world"/> holds (<see cref="Held"/>),
  /// <paramref name="turn"/> steps on; an any-of in the next code it matches there, its whole
  /// alternatives registered first (<see cref="Resolvable"/>).</summary>
  /// <exception cref="InvalidOperationException">A wildcard ingredient names no allowed variant
  /// and <paramref name="world"/> holds none of it, or an any-of ingredient names no whole code and
  /// <paramref name="world"/> holds none of it.</exception>
  private static Offer[] Offers(
    TestWorld world,
    ExConstructionStage stage,
    int index,
    IReadOnlyDictionary<string, string> stored,
    int turn
  ) =>
    [
      .. (stage.RequireStacks ?? []).Select(ing =>
      {
        string pattern = Filled(ing.Code.ToString(), stored);
        if (CraftWalk.AnyOf(pattern) is { } whole)
        {
          foreach (string alternative in BlockLaws.WholeAlternatives(pattern))
            Resolvable(world, alternative, ing.Type);
          string[] held = HeldAnyOf(world, whole, ing);
          if (held.Length == 0)
            throw new InvalidOperationException(
              $"stage {index} asks for {ing.Code} and the world holds none of it"
            );
          string chosen = held[turn % held.Length];
          return new Offer(
            pattern,
            chosen,
            ing.Type,
            ing.Quantity,
            null,
            ing.StoreAs,
            chosen,
            []
          );
        }
        if (!pattern.Contains('*'))
          return new Offer(
            pattern,
            pattern,
            ing.Type,
            ing.Quantity,
            ing.StoreWildCard,
            ing.StoredKey,
            null,
            []
          );
        string[] allowed =
          ing.AllowedVariants is { Length: > 0 } a ? a
          : Held(world, pattern, ing) is { Length: > 0 } h ? h
          : throw new InvalidOperationException(
            ing.StoreWildCard is { } key
              ? $"stage {index} stores wildcard '{key}' for {ing.Code} but names no allowed variant, and the world holds none"
              : $"stage {index} asks for {ing.Code} but names no allowed variant, and the world holds none"
          );
        string variant = allowed[turn % allowed.Length];
        return new Offer(
          pattern,
          pattern.Replace("*", variant),
          ing.Type,
          ing.Quantity,
          ing.StoreWildCard,
          ing.StoredKey,
          variant,
          allowed
        );
      }),
    ];

  /// <summary>The codes <paramref name="whole"/> matches among the items or blocks, as
  /// <paramref name="ingredient"/> asks, that <paramref name="world"/> holds, in ordinal order.</summary>
  private static string[] HeldAnyOf(
    TestWorld world,
    Regex whole,
    ExConstructionIngredient ingredient
  ) =>
    [
      .. (
        ingredient.Type == EnumItemClass.Item
          ? world.World.Items.Cast<CollectibleObject>()
          : world.World.Blocks
      )
        .Where(c => c?.Code != null && whole.IsMatch(c.Code.ToString()))
        .Select(c => c.Code.ToString())
        .Distinct()
        .Order(StringComparer.Ordinal),
    ];

  /// <summary>The values <paramref name="pattern"/>'s wildcard takes over the items or blocks, as
  /// <paramref name="ingredient"/> asks, that <paramref name="world"/> holds, less its skipped
  /// variants, in ordinal order; empty when none matches.</summary>
  private static string[] Held(
    TestWorld world,
    string pattern,
    ExConstructionIngredient ingredient
  )
  {
    var wildcard = new AssetLocation(pattern);
    IEnumerable<CollectibleObject> held =
      ingredient.Type == EnumItemClass.Item
        ? world.World.Items
        : world.World.Blocks;
    return
    [
      .. held.Where(c =>
          c?.Code != null
          && WildcardUtil.Match(wildcard, c.Code, null)
          && !(
            ingredient.SkipVariants != null
            && WildcardUtil.Match(wildcard, c.Code, ingredient.SkipVariants)
          )
        )
        .Select(c => WildcardUtil.GetWildcardValue(wildcard, c.Code))
        .OfType<string>()
        .Distinct()
        .Order(StringComparer.Ordinal),
    ];
  }

  /// <summary>Offers stage <paramref name="index"/> the first key it stores in two variants: one
  /// storing ingredient in another allowed variant than the rest, or a lone storing ingredient of
  /// two or more split one unit to the other variant; nothing when no key allows it.</summary>
  /// <exception cref="InvalidOperationException">The stage took the mixed payment.</exception>
  private static void OfferMixed(
    TestWorld world,
    ExRightClickConstructable behavior,
    ExRightClickConstruction rcc,
    TestPlayer payer,
    Offer[] offers,
    int index,
    BlockPos at
  )
  {
    foreach (
      IGrouping<string, Offer> storing in offers
        .Where(o => o.Store != null && o.Allowed.Distinct().Count() >= 2)
        .GroupBy(o => o.Store!)
    )
    {
      Offer first = storing.First();
      string other = first.Allowed.First(v => v != first.Variant);
      bool several = storing.Skip(1).Any(o => o.Variant != other);
      if (!several && first.Quantity < 2)
        continue;
      Resolvable(world, first.In(other), first.Type, first.Key, other);
      var stacks = new List<(string, EnumItemClass, int)>();
      foreach (Offer offer in offers)
        if (!ReferenceEquals(offer, first))
          stacks.Add((offer.Code, offer.Type, offer.Quantity));
        else if (several)
          stacks.Add((offer.In(other), offer.Type, offer.Quantity));
        else
        {
          stacks.Add((offer.In(other), offer.Type, 1));
          stacks.Add((offer.Code, offer.Type, offer.Quantity - 1));
        }
      Fill(payer.Hotbar, stacks);
      Interact(world, behavior, payer, at);
      Fill(payer.Hotbar, []);
      if (rcc.CurrentCompletedStage >= index)
        throw new InvalidOperationException(
          $"stage {index} took '{storing.Key}' in two variants, {other} and {first.Variant}"
        );
      return;
    }
  }

  private static string Filled(
    string code,
    IReadOnlyDictionary<string, string> stored
  )
  {
    foreach ((string key, string value) in stored)
      code = code.Replace("{" + key + "}", value);
    return code;
  }

  private const int FirstOffered = 1;

  /// <summary>Empties <paramref name="hotbar"/> and puts each of <paramref name="stacks"/> in the
  /// next slot from <see cref="FirstOffered"/>, in order, leaving the active slot for a tool.</summary>
  /// <exception cref="InvalidOperationException">More stacks than slots.</exception>
  private static void Fill(
    InventoryGeneric hotbar,
    IEnumerable<(string Code, EnumItemClass Type, int Quantity)> stacks
  )
  {
    foreach (ItemSlot slot in hotbar)
      slot.Itemstack = null;
    int next = FirstOffered;
    foreach ((string code, EnumItemClass type, int quantity) in stacks)
    {
      if (next >= hotbar.Count)
        throw new InvalidOperationException(
          $"a stage asks for more than the {hotbar.Count - FirstOffered} hotbar slots past the hand"
        );
      var location = new AssetLocation(code);
      hotbar[next++].Itemstack =
        type == EnumItemClass.Item
          ? new ItemStack(hotbar.Api.World.GetItem(location), quantity)
          : new ItemStack(hotbar.Api.World.GetBlock(location), quantity);
    }
  }

  private static void Interact(
    TestWorld world,
    ExRightClickConstructable behavior,
    TestPlayer payer,
    BlockPos at,
    Action<int, TestPlayer>? click = null
  )
  {
    ExRightClickConstruction rcc = Rcc(behavior);
    var selection = new BlockSelection { Position = at.Copy() };
    EnumHandling handling = EnumHandling.PassThrough;
    int stage = rcc.CurrentCompletedStage + 1;
    void Click()
    {
      if (click != null)
        click(stage, payer);
      else
        behavior.OnBlockInteractStart(
          world.World,
          payer.Player,
          selection,
          ref handling
        );
    }
    if (rcc.Stages[stage].Tool is not { } pattern)
    {
      Click();
      return;
    }
    try
    {
      ItemStack tool = ToolFor(world, pattern, stage);
      payer.Hold(tool);
      if (OffHandFor(world, rcc.Stages[stage], stage, tool) is { } offHand)
        payer.HoldOffHand(offHand);
      Click();
    }
    finally
    {
      payer.Hold(null);
      payer.HoldOffHand(null);
    }
  }

  private static ItemStack? OffHandFor(
    TestWorld world,
    ExConstructionStage stage,
    int index,
    ItemStack tool
  ) =>
    stage.OffHandTool is { } pattern ? ToolFor(world, pattern, index)
    : tool.Collectible.Tool == EnumTool.Chisel
      ? world
        .World.Collectibles.Where(c => c?.Tool == EnumTool.Hammer)
        .Select(c => new ItemStack(c))
        .FirstOrDefault()
        ?? throw new InvalidOperationException(
          "a chisel stage takes a hammer in the off hand and the world holds none"
        )
    : null;

  private static ItemStack ToolFor(
    TestWorld world,
    string pattern,
    int stage
  ) =>
    world
      .World.Collectibles.Where(c =>
        c?.Code != null && WildcardUtil.Match(pattern, c.Code.ToString())
      )
      .Select(c => new ItemStack(c))
      .FirstOrDefault()
    ?? throw new InvalidOperationException(
      $"stage {stage} takes the tool '{pattern}' and the world holds none"
    );

  private static string Describe(Payment payment) =>
    payment switch
    {
      Payment.Survival => "paid in survival",
      Payment.CreativeWithCtrl => "paid in creative with Ctrl held",
      _ => "paid in creative",
    };

  /// <summary>Registers <paramref name="code"/> in <paramref name="world"/> as an item or a block
  /// when nothing there answers to it yet, and gives it <paramref name="variant"/> under
  /// <paramref name="key"/> when it names none there.</summary>
  private static void Resolvable(
    TestWorld world,
    string code,
    EnumItemClass type,
    string? key = null,
    string? variant = null
  )
  {
    var location = new AssetLocation(code);
    CollectibleObject collectible;
    if (type == EnumItemClass.Item)
      collectible = world.GetItem(location) ?? world.RegisterItem(code);
    else if (world.World.GetBlock(location) is { } known)
      collectible = known;
    else
    {
      Block standIn = TestBlocks.Configure(
        new Block(),
        code,
        Interlocked.Increment(ref _nextMaterialId)
      );
      ReflectionHelpers.SetField(standIn, "api", world.Api);
      world.Register(standIn);
      collectible = standIn;
    }
    if (key != null && variant != null && collectible.Variant[key] == null)
      collectible.VariantStrict[key] = variant;
  }

  private static int _nextMaterialId = 60000;

  private static void Expect(
    Dictionary<string, (float Low, float High)> expected,
    string code,
    float low,
    float high
  )
  {
    expected.TryGetValue(code, out var have);
    expected[code] = (have.Low + low, have.High + high);
  }

  /// <summary>How <paramref name="drops"/> differ from <paramref name="expected"/> per code, or
  /// null when every code's total falls inside its expected range.</summary>
  private static string? DropMismatch(
    IEnumerable<ItemStack> drops,
    Dictionary<string, (float Low, float High)> expected
  )
  {
    var actual = drops
      .GroupBy(s => s.Collectible?.Code?.ToString() ?? "?")
      .ToDictionary(g => g.Key, g => g.Sum(s => s.StackSize));
    var wrong = expected
      .Keys.Union(actual.Keys)
      .OrderBy(c => c)
      .Select(code =>
      {
        int got = actual.GetValueOrDefault(code);
        var (low, high) = expected.GetValueOrDefault(code);
        return got >= low && got <= high
          ? null
          : $"{code} x{got} (expected: {low}..{high})";
      })
      .OfType<string>()
      .ToList();
    return wrong.Count == 0 ? null : "dropped " + string.Join(", ", wrong);
  }

  private static string Describe(Exception e)
  {
    string? frame = e
      .StackTrace?.Split('\n')
      .Select(l => l.Trim())
      .FirstOrDefault();
    return $"{e.GetType().Name}: {e.Message} ({frame})";
  }
}
#endif
