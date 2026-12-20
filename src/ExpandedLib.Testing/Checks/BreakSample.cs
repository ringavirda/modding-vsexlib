#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Definitions;

namespace ExpandedLib.Testing;

/// <summary>Which blocks and which breaks a <see cref="StructureBreaks"/> run covers.</summary>
/// <remarks>The whole matrix breaks every variant of a block type from every cell at every stage in
/// every payment. The reduced sample breaks the type's first variant from every cell at every stage
/// paid in survival, and from its principal at every stage in the other two payments; every other
/// variant is broken once from its principal unpaid and once from its principal fully paid in
/// survival.</remarks>
/// <param name="Full">Whether the whole matrix is broken.</param>
/// <param name="Blocks">The block types covered, each as <c>domain:code</c> or the bare code;
/// every block type when null.</param>
public sealed record BreakSample(bool Full, IReadOnlySet<string>? Blocks)
{
  /// <summary>Variable that, set to <c>1</c>, makes <see cref="FromEnvironment"/> take the whole
  /// matrix.</summary>
  [CheckHelper("names the variable FromEnvironment reads for the whole matrix")]
  public const string FullVariable = "EXLIB_BREAK_FULL";

  /// <summary>Variable listing, comma-separated, the only block types <see cref="FromEnvironment"/>
  /// covers.</summary>
  [CheckHelper("names the variable FromEnvironment reads for its block types")]
  public const string BlocksVariable = "EXLIB_BREAK_BLOCKS";

  /// <summary>Every break of every block type.</summary>
  [CheckHelper("names the sample a break run takes when handed none")]
  public static BreakSample Whole { get; } = new(true, null);

  /// <summary>The reduced sample of every block type.</summary>
  [CheckHelper("names the sample a run is handed for the reduced matrix")]
  public static BreakSample Reduced { get; } = new(false, null);

  /// <summary>Whether the sample covers only some block types.</summary>
  public bool Filtered => Blocks != null;

  /// <summary>The sample the environment asks for: the whole matrix when
  /// <see cref="FullVariable"/> is <c>1</c>, else the reduced one, limited to the block types
  /// <see cref="BlocksVariable"/> lists when it is set and not empty.</summary>
  [CheckHelper("reads the sample BreakLaw hands a break run")]
  public static BreakSample FromEnvironment() =>
    Parse(
      Environment.GetEnvironmentVariable(FullVariable),
      Environment.GetEnvironmentVariable(BlocksVariable)
    );

  internal static BreakSample Parse(string? full, string? blocks)
  {
    HashSet<string> listed =
    [
      .. (blocks ?? "").Split(
        ',',
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
      ),
    ];
    return new BreakSample(full == "1", listed.Count == 0 ? null : listed);
  }

  /// <summary>Whether the block type <paramref name="type"/>, as <c>domain:code</c>, is
  /// covered.</summary>
  public bool Takes(string type) =>
    Blocks == null
    || Blocks.Contains(type)
    || Blocks.Contains(type[(type.IndexOf(':') + 1)..]);

  /// <summary>The definitions broken in part, each with the part of its stages a code-first run breaks: the
  /// stages whose index modulo <c>Of</c> is <c>Part</c>; every other definition is broken at every stage. Null
  /// breaks every definition whole.</summary>
  /// <remarks>The parts <c>0</c> to <c>Of - 1</c> of one definition, each run in a sample of its own, break each
  /// of its cases once between them. A run over the blocks a world loaded breaks them whole.</remarks>
  public IReadOnlyDictionary<
    ExBlockDef,
    (int Part, int Of)
  >? Parts { get; init; }

  /// <summary>This sample with <paramref name="def"/> broken only at its stages whose index modulo
  /// <paramref name="of"/> is <paramref name="part"/>, replacing a part given it before.</summary>
  /// <param name="def">The definition broken in part.</param>
  /// <param name="part">Which part, from 0 to <paramref name="of"/> - 1.</param>
  /// <param name="of">How many parts its stages are dealt into, above <paramref name="part"/>.</param>
  /// <returns>A new sample; this one is unchanged.</returns>
  /// <exception cref="ArgumentNullException"><paramref name="def"/> is null.</exception>
  /// <exception cref="ArgumentOutOfRangeException"><paramref name="part"/> is outside 0 to
  /// <paramref name="of"/> - 1.</exception>
  public BreakSample WithPart(ExBlockDef def, int part, int of)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(part);
    ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(part, of);
    var parts = new Dictionary<ExBlockDef, (int Part, int Of)>(
      Parts ?? new Dictionary<ExBlockDef, (int Part, int Of)>()
    )
    {
      [def] = (part, of),
    };
    return this with { Parts = parts };
  }

  /// <summary>Whether a run breaks <paramref name="def"/> at the stage <paramref name="built"/>; true for
  /// every stage when <paramref name="def"/> is not broken in part.</summary>
  internal bool TakesStage(ExBlockDef def, int built) =>
    Parts == null
    || !Parts.TryGetValue(def, out (int Part, int Of) part)
    || built % part.Of == part.Part;

  internal StructureBreaks.Coverage CoverageOf(bool firstVariant) =>
    Full ? StructureBreaks.Coverage.Full
    : firstVariant ? StructureBreaks.Coverage.Cells
    : StructureBreaks.Coverage.Principal;
}
#endif
