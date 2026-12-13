#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using ExpandedLib.Blocks;
using ExpandedLib.Checks;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Structures;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Testing;

/// <summary>A placed block entity's drawing turns with its facing: in every state the law sets, a variant facing
/// east, south or west draws what its north variant draws in that state, turned about the cell's vertical centre
/// line by the facing's angle (<see cref="ExOrientation.AngleFromSide"/>), as the game's chunk tesselator keeps it
/// (<see cref="DrawnCell"/>).</summary>
/// <remarks>The drawings are compared as sets of vertex positions, each on a grid of 1/1024 block; texture
/// coordinates are not compared.</remarks>
public static class FacingLaw
{
  internal const string Name = "facing";

  /// <summary>A state the law sets on a placed, built block entity before it draws it.</summary>
  /// <param name="Name">What the state is, as a finding names it.</param>
  /// <param name="Set">Sets the state on the server entity standing in the world given; the law stands the
  /// client twin it draws afterwards.</param>
  public sealed record State(string Name, Action<TestWorld, BlockEntity> Set);

  /// <summary>Stands a world holding every variant of <paramref name="defs"/>' blocks and items, beside the
  /// vanilla blocktypes and itemtypes the hand laws load, and runs
  /// <see cref="Run(TestWorld, string, System.Func{Block, IEnumerable{State}}?)"/> over it.</summary>
  /// <param name="domain">The domain whose blocks are judged; other domains' definitions stand beside them.</param>
  /// <param name="defs">Block and item definitions; others, and exlib's filler, are skipped.</param>
  /// <param name="assemblies">Where the definitions' classes live, exlib's included.</param>
  /// <param name="prepare">Registers on the world the network types, mod systems and items the blocks need,
  /// before any is defined.</param>
  /// <param name="states">The states each block's entity is drawn in beside placed and each paid construction
  /// stage; null or an empty sequence for none.</param>
  /// <returns>As the overload over a world, with <see cref="BlockLaws.Law.Elapsed"/> set.</returns>
  /// <exception cref="InvalidOperationException">No game install resolves, or a block's entity or behaviour
  /// throws while its signals are read.</exception>
  public static BlockLaws.Law Run(
    string domain,
    IEnumerable<IExDef> defs,
    IReadOnlyList<Assembly> assemblies,
    Action<TestWorld>? prepare,
    System.Func<Block, IEnumerable<State>>? states
  )
  {
    IExDef[] given = [.. defs];
    using TestWorld world = BlockLaws.Stand(
      given.OfType<ExBlockDef>(),
      assemblies,
      prepare,
      given.OfType<ExItemDef>()
    );
    var clock = System.Diagnostics.Stopwatch.StartNew();
    return Run(world, domain, states) with { Elapsed = clock.Elapsed };
  }

  /// <summary>Draws each variant of <paramref name="domain"/>'s blocks whose entity overrides <c>OnTesselation</c>
  /// and whose facing group names east, south or west, and its north variant, each on a solid stand-in: placed, at
  /// each paid construction stage, and in each of <paramref name="states"/> once built.</summary>
  /// <remarks>Turns <see cref="TestWorld.ClientTesselates"/> and <see cref="TestWorld.SpawnInitializesBeforeRegistering"/>
  /// on. The facing group is the first orientation group, then <c>side</c>, <c>orientation</c> and
  /// <c>horizontalorientation</c>, whose value is a horizontal face by letter or name. A step that throws or logs a
  /// warning or an error is a finding and its state is not compared, nor is one the north variant draws nothing in.</remarks>
  /// <param name="world">A world holding every variant of the blocks judged and of the blocks and items their
  /// states name, able to read the blocks' shapes.</param>
  /// <param name="domain">The domain whose blocks are drawn.</param>
  /// <param name="states">The states each block's entity is drawn in beside placed and each paid construction
  /// stage, asked once per variant; null for none.</param>
  /// <returns>The law's blocktypes, states compared and findings, each keyed by the variant's code.</returns>
  /// <exception cref="InvalidOperationException">No game install resolves.</exception>
  public static BlockLaws.Law Run(
    TestWorld world,
    string domain,
    System.Func<Block, IEnumerable<State>>? states = null
  )
  {
    world.ClientTesselates = true;
    world.SpawnInitializesBeforeRegistering = true;
    Block solid = BlockLaws.Solid(world);
    var sites = new BlockLaws.Sites();
    var findings = new List<string>();
    var seen = new HashSet<string>();
    var norths = new Dictionary<int, Drawn[]>();
    void Report(string line)
    {
      if (seen.Add(line))
        findings.Add(line);
    }

    int blocks = 0,
      cases = 0;
    foreach (
      IGrouping<string, Block> type in BlockLaws.Blocktypes(world, domain)
    )
    {
      bool compared = false;
      foreach (Block block in type)
      {
        if (
          block is BlockStructureFiller
          || InteractionLaw.Unplaceable(block)
          || !Tesselated(block.DrawType)
          || Facing(block) is not (string group, string token)
        )
          continue;
        int angle = ExOrientation.AngleFromSide(token);
        if (
          angle == 0
          || world.World.GetBlock(
            NorthOf(block, group, token.Length == 1 ? "n" : "north")
          )
            is not { } north
        )
          continue;
        State[] set = [.. states?.Invoke(block) ?? []];
        if (!norths.TryGetValue(north.Id, out Drawn[]? theirs))
          norths[north.Id] = theirs = Draw(
            world,
            north,
            set,
            sites,
            solid,
            Report
          );
        if (theirs.Length == 0)
          continue;
        foreach (Drawn mine in Draw(world, block, set, sites, solid, Report))
        {
          if (
            mine.Vertices == null
            || theirs.FirstOrDefault(t => t.State == mine.State)
              is not { Vertices: { Length: > 0 } turned }
          )
            continue;
          compared = true;
          cases++;
          if (Judge(mine.Vertices, Turned(turned, angle)) is { } why)
            Report(
              $"{block.Code} {mine.State} does not turn with its facing: {why} where {north.Code} turned "
                + $"{angle} degrees draws {Describe(Turned(turned, angle))}"
            );
        }
      }
      if (compared)
        blocks++;
    }
    return new BlockLaws.Law(Name, blocks, cases, findings);
  }

  /// <summary>One state's drawing: the vertex positions of every mesh the cell keeps, in blocks, cell-local;
  /// null when the state or its draw threw or logged.</summary>
  private sealed record Drawn(string State, Vec3d[]? Vertices);

  /// <summary>The drawings of <paramref name="block"/> in every state, or none when its entity does not override
  /// <c>OnTesselation</c> or the block does not stand.</summary>
  private static Drawn[] Draw(
    TestWorld world,
    Block block,
    State[] states,
    BlockLaws.Sites sites,
    Block solid,
    Action<string> report
  )
  {
    BlockLaws.EntityCase? Stand(string state)
    {
      var faults = new List<string>();
      BlockLaws.EntityCase? step = InteractionLaw.StandUp(
        world,
        block,
        sites.Next(),
        solid,
        null,
        faults
      );
      foreach (string fault in faults)
        report(fault.Replace(" placed ", $" {state} placed "));
      return step;
    }

    int logged = world.Log.Entries.Count;
    BlockLaws.EntityCase? placed = Stand("placed");
    if (placed?.Entity is not { } entity || DrawLaw.Overrider(entity) == null)
    {
      foreach (
        (EnumLogType type, string message) in world
          .Log.Entries.Skip(logged)
          .ToList()
      )
        world.Log.Expect(type, message);
      return [];
    }
    int stages = entity.GetBehavior<ExRightClickConstructable>()
      is { } construction
      ? construction.Construction.Stages.Length - 1
      : 0;
    var drawn = new List<Drawn>
    {
      Guard(world, block, "placed", report, () => placed, logged),
    };
    for (int stage = 1; stage <= stages; stage++)
    {
      int paid = stage;
      string name = $"stage {paid}";
      drawn.Add(
        Guard(
          world,
          block,
          name,
          report,
          () => Pay(world, block, Stand(name), paid)
        )
      );
    }
    foreach (State state in states)
      drawn.Add(
        Guard(
          world,
          block,
          state.Name,
          report,
          () =>
          {
            BlockLaws.EntityCase? step = Pay(
              world,
              block,
              Stand(state.Name),
              stages
            );
            if (step?.Entity is { } built)
              state.Set(world, built);
            return step;
          }
        )
      );
    return [.. drawn];
  }

  /// <summary>Pays <paramref name="stages"/> construction stages on the entity <paramref name="step"/> stands.</summary>
  /// <returns><paramref name="step"/>.</returns>
  private static BlockLaws.EntityCase? Pay(
    TestWorld world,
    Block block,
    BlockLaws.EntityCase? step,
    int stages
  )
  {
    if (
      stages > 0
      && step?.Entity?.GetBehavior<ExRightClickConstructable>()
        is { } construction
    )
      StructureBreaks.Pay(
        world,
        step.At,
        block,
        construction,
        stages,
        StructureBreaks.Payment.CreativeWithCtrl,
        []
      );
    return step;
  }

  /// <summary>Stands a case through <paramref name="stand"/> and draws it; a throw, or a warning, error or fatal
  /// logged since <paramref name="logged"/> entries, is a finding and leaves the drawing null.</summary>
  /// <param name="logged">The log entries written before the case began; the current count for -1.</param>
  private static Drawn Guard(
    TestWorld world,
    Block block,
    string state,
    Action<string> report,
    Func<BlockLaws.EntityCase?> stand,
    int logged = -1
  )
  {
    if (logged < 0)
      logged = world.Log.Entries.Count;
    Vec3d[]? vertices = null;
    try
    {
      if (stand() is { } step)
        vertices =
        [
          .. DrawnCell
            .Of(world, step.At)
            .Meshes.SelectMany(m => Positions(m.Mesh)),
        ];
    }
    catch (Exception e)
    {
      report($"{block.Code} {state} threw {BlockLaws.Describe(e)}");
    }
    foreach (
      (EnumLogType type, string message) in world
        .Log.Entries.Skip(logged)
        .ToList()
    )
    {
      world.Log.Expect(type, message);
      if (type is EnumLogType.Warning or EnumLogType.Error or EnumLogType.Fatal)
      {
        report($"{block.Code} {state} logged {type}: {message}");
        vertices = null;
      }
    }
    return new Drawn(state, vertices);
  }

  private static readonly string[] FacingGroups =
  [
    "side",
    "orientation",
    "horizontalorientation",
  ];

  private static readonly string[] Faces =
  [
    "n",
    "e",
    "s",
    "w",
    "north",
    "east",
    "south",
    "west",
  ];

  /// <summary>The block's facing group and its value, or null when no group names a horizontal face.</summary>
  private static (string Group, string Token)? Facing(Block block)
  {
    foreach (
      string group in BlockSignals
        .OrientationGroups(block)
        .Concat(FacingGroups)
        .Distinct()
    )
      if (block.Variant?[group] is { } token && Faces.Contains(token))
        return (group, token);
    return null;
  }

  /// <summary>The code of <paramref name="block"/> with its <paramref name="group"/> part set to
  /// <paramref name="north"/>; unlike <c>CodeWithVariant</c>, right for a code whose base holds a dash.</summary>
  private static AssetLocation NorthOf(
    Block block,
    string group,
    string north
  ) =>
    new(
      block.Code.Domain,
      string.Join(
        "-",
        block
          .Variant.Select(part => part.Key == group ? north : part.Value)
          .Prepend(block.CodeWithoutParts(block.Variant.Count))
      )
    );

  private static bool Tesselated(EnumDrawType type) =>
    type
      is EnumDrawType.JSON
        or EnumDrawType.JSONAndWater
        or EnumDrawType.JSONAndSnowLayer;

  private static IEnumerable<Vec3d> Positions(MeshData mesh)
  {
    for (int i = 0; i < mesh.VerticesCount; i++)
      yield return new Vec3d(
        mesh.xyz[i * 3],
        mesh.xyz[i * 3 + 1],
        mesh.xyz[i * 3 + 2]
      );
  }

  /// <summary><paramref name="vertices"/> turned <paramref name="angle"/> degrees about the vertical line through
  /// the cell's centre, the way the game turns a block shape by its <c>rotateY</c>.</summary>
  internal static Vec3d[] Turned(Vec3d[] vertices, int angle)
  {
    double rad = angle * GameMath.DEG2RAD;
    double cos = Math.Round(Math.Cos(rad)),
      sin = Math.Round(Math.Sin(rad));
    return
    [
      .. vertices.Select(v => new Vec3d(
        0.5 + (v.X - 0.5) * cos + (v.Z - 0.5) * sin,
        v.Y,
        0.5 - (v.X - 0.5) * sin + (v.Z - 0.5) * cos
      )),
    ];
  }

  /// <summary>How <paramref name="mine"/> differs from <paramref name="expected"/>, or null when both hold the same
  /// positions as many times each on a grid of 1/1024 block.</summary>
  private static string? Judge(Vec3d[] mine, Vec3d[] expected)
  {
    if (mine.Length != expected.Length)
      return $"it draws {mine.Length} vertices, {Describe(mine)},";
    return Grid(mine).SequenceEqual(Grid(expected))
      ? null
      : $"it draws {Describe(mine)}";
  }

  private static IEnumerable<(long, long, long)> Grid(Vec3d[] vertices) =>
    vertices
      .Select(v =>
        (
          (long)Math.Round(v.X * 1024),
          (long)Math.Round(v.Y * 1024),
          (long)Math.Round(v.Z * 1024)
        )
      )
      .Order();

  private static string Describe(Vec3d[] vertices)
  {
    if (vertices.Length == 0)
      return "nothing";
    return $"{Number(vertices.Min(v => v.X))}..{Number(vertices.Max(v => v.X))} "
      + $"{Number(vertices.Min(v => v.Y))}..{Number(vertices.Max(v => v.Y))} "
      + $"{Number(vertices.Min(v => v.Z))}..{Number(vertices.Max(v => v.Z))}";
  }

  private static string Number(double value) =>
    value.ToString("0.##", CultureInfo.InvariantCulture);
}
#endif
