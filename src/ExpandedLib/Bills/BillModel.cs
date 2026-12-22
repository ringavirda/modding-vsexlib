#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Catalogues;
using Vintagestory.API.Common;

namespace ExpandedLib.Bills;

/// <summary>The department a line of a bill belongs to, in the order the work happens. Stores and
/// Kept close the bill.</summary>
public enum BillDepartment
{
  Erecting,
  Bench,
  MachineShop,
  Mill,
  Smithy,
  Bloomery,
  Puddling,
  Foundry,
  Cupola,
  BlastFurnace,
  Stores,
  Kept,
}

/// <summary>Whether a craft spends an input or only uses it.</summary>
public enum BillUse
{
  /// <summary>Used up by each craft.</summary>
  Consumed,

  /// <summary>A pattern, tool, diagram, fixture or machine: listed once whatever the batch.</summary>
  Kept,
}

/// <summary>What a line of a bill says.</summary>
public enum BillLineKind
{
  /// <summary>Crafts, pours or jobs of a code made by an edge.</summary>
  Work,

  /// <summary>A leaf taken from stores.</summary>
  Store,

  /// <summary>An input used and kept, counted once.</summary>
  Kept,

  /// <summary>A byproduct a batch yields besides its code.</summary>
  Byproduct,

  /// <summary>A wildcard leaf: any code the pattern matches.</summary>
  Any,

  /// <summary>A code only a machine's declared product makes.</summary>
  MadeBy,

  /// <summary>A code no edge makes, or a code met again on its own path.</summary>
  NoRoute,
}

/// <summary>One thing an edge takes or yields.</summary>
/// <param name="Code">A collectible code, possibly a wildcard, or the code of a molten metal.</param>
/// <param name="Quantity">Items; litres for a liquid; units for a molten code. Above 0, or the
/// input is skipped.</param>
/// <param name="Use">Whether a craft spends it.</param>
/// <param name="Ingredient">The recipe ingredient it was read from, or null.</param>
/// <param name="Placed">Whether it is a block the structure stands on in its own cell, which a product of
/// the same code ordered beside the structure is counted in.</param>
public sealed record BillInput(
  string Code,
  double Quantity,
  BillUse Use = BillUse.Consumed,
  CraftingRecipeIngredient? Ingredient = null,
  bool Placed = false
);

/// <summary>One way to make a code.</summary>
/// <param name="Output">The code made.</param>
/// <param name="Yield">What one craft makes; 0 or less reads as 1.</param>
/// <param name="Department">Where the work is done. An edge in <see cref="BillDepartment.Stores"/>
/// is a machine's declared product: its code is a leaf reading <see cref="BillLineKind.MadeBy"/>.</param>
/// <param name="Inputs">What one craft takes.</param>
/// <param name="Byproducts">What one craft also yields, listed as byproducts.</param>
/// <param name="Station">The block or machine name the work is done at; for a declared product, the
/// declaring source's own text.</param>
/// <param name="Source">The reader's name for the edge, e.g. <c>grid</c>.</param>
/// <param name="Seconds">Seconds one craft takes at rated speed; 0 when unknown.</param>
/// <param name="Grid">The grid recipe behind the edge, or null.</param>
/// <param name="Sequence">The craft sequence of the grid recipe, or null.</param>
/// <param name="Describe">The notes of a Work line of this edge for a given number of crafts, or null
/// when the line reads as its code, station and seconds alone.</param>
/// <param name="Job">The id of the job behind the edge in the shared job format, or null.</param>
public sealed record BillEdge(
  string Output,
  int Yield,
  BillDepartment Department,
  IReadOnlyList<BillInput> Inputs,
  IReadOnlyList<BillInput> Byproducts,
  string Station,
  string Source,
  double Seconds = 0,
  GridRecipe? Grid = null,
  CraftSequence? Sequence = null,
  System.Func<int, IReadOnlyList<BillNote>>? Describe = null,
  string? Job = null
)
{
  /// <summary>What tells this way from the others of its <see cref="Output"/> in a saved
  /// <see cref="BillChoice"/>: the station and the codes it takes, sorted, without their quantities. A job's
  /// station stands without its domain, as saved choices hold it.</summary>
  public string Way =>
    (Job == null ? Station : Station[(Station.IndexOf(':') + 1)..])
    + "|"
    + string.Join(
      ",",
      Inputs
        .Select(i => i.Code)
        .Distinct()
        .OrderBy(c => c, System.StringComparer.Ordinal)
    );
}

/// <summary>A phrase a line carries beyond its code and count, formatted when the page is drawn.</summary>
/// <param name="Key">The lang key of the phrase.</param>
/// <param name="Figures">The numbers the phrase takes as its first arguments; the line's station name
/// follows them.</param>
public sealed record BillNote(string Key, IReadOnlyList<double> Figures);

/// <summary>A reader of one kind of edge.</summary>
public interface IBillSource
{
  /// <summary>Every edge the loaded world offers, quantities as loaded.</summary>
  IEnumerable<BillEdge> Edges(IWorldAccessor world);
}

/// <summary>What melting a molten code costs.</summary>
/// <param name="Lines">The lines of the melt, in the Cupola department or another.</param>
/// <param name="Stores">The leaves the melt takes from stores, summed into the bill's Stores.</param>
public sealed record BillMeltResult(
  IReadOnlyList<BillLine> Lines,
  IReadOnlyList<BillInput> Stores
);

/// <summary>Turns the molten units a bill's Foundry asks for into the work that makes them.</summary>
public interface IBillMelt
{
  /// <summary>The melt of <paramref name="units"/> of <paramref name="moltenCode"/>, called once
  /// per expansion with every Foundry line's units summed.</summary>
  /// <param name="world">The world the bill is read in.</param>
  /// <param name="moltenCode">The molten code the bill needs.</param>
  /// <param name="units">The units of every parent's need, summed.</param>
  /// <param name="pours">The units one craft of each parent edge takes, one entry for each edge that
  /// names the code; never empty.</param>
  BillMeltResult Melt(
    IWorldAccessor world,
    string moltenCode,
    double units,
    IReadOnlyList<double> pours
  );
}

/// <summary>One product of a bill.</summary>
/// <param name="Code">A full collectible code.</param>
/// <param name="Count">How many to make; 1 or more.</param>
public sealed record BillHead(string Code, int Count);

/// <summary>What a bill takes in place of a default, wherever it meets <paramref name="Of"/>.</summary>
/// <param name="Of">A full code, to choose the way it is made; or a pattern of <see cref="BillLine.Accepts"/>,
/// to choose the item that answers it.</param>
/// <param name="Take">The <see cref="BillEdge.Way"/> of one of <see cref="Bill.Routes"/> for a code; one of
/// <see cref="Bill.Items"/> for a pattern; empty for the default.</param>
public sealed record BillChoice(string Of, string Take);

/// <summary>One of the sources a bill line may be switched between.</summary>
/// <param name="Text">The way in the player's language when it makes the line's own item, else the name of
/// the other item.</param>
/// <param name="Current">Whether the line is made so now.</param>
/// <param name="Choices">The choices that switch to it, those back to a default with an empty
/// <see cref="BillChoice.Take"/>.</param>
public sealed record BillOption(
  string Text,
  bool Current,
  IReadOnlyList<BillChoice> Choices
);

/// <summary>One line of an expanded bill.</summary>
/// <param name="Department">The department it is listed under.</param>
/// <param name="Kind">What it says.</param>
/// <param name="Code">The collectible code, or the pattern of an Any line.</param>
/// <param name="Count">Crafts for Work; items, litres or units for the rest.</param>
/// <param name="Text">The station of a Work line, the declaring block of a MadeBy line; else empty.</param>
/// <param name="Notes">The phrases the line reads with, or null; a Work line with notes reads them, not its count.</param>
/// <param name="Pieces">What a Work line's crafts make of the code, surplus included; 0 for the
/// rest.</param>
/// <param name="Seconds">Seconds a Work line's crafts take at rated speed; 0 when unknown and for the rest.</param>
/// <param name="For">The lines this line is for, each with what it adds to this line's need; null for a
/// line nothing else needs.</param>
/// <param name="Accepts">The patterns the line answers, as the recipes and structures name them; null for a
/// line asked for by its exact code alone.</param>
/// <param name="Needed">What the bill needs of a Work line's code, at most <paramref name="Pieces"/>; else 0.</param>
public sealed record BillLine(
  BillDepartment Department,
  BillLineKind Kind,
  string Code,
  double Count,
  string Text,
  IReadOnlyList<BillNote>? Notes = null,
  double Pieces = 0,
  double Seconds = 0,
  IReadOnlyList<BillFor>? For = null,
  IReadOnlyList<string>? Accepts = null,
  double Needed = 0
);

/// <summary>One line's need of another: the parent is the line of <paramref name="Kind"/> and
/// <paramref name="Code"/> in <paramref name="Department"/>.</summary>
/// <param name="Department">The department of the parent line.</param>
/// <param name="Kind">The kind of the parent line.</param>
/// <param name="Code">The code of the parent line.</param>
/// <param name="Count">What the parent adds to the child's need, in the child line's own unit: items, litres or
/// units for a made or stored line, crafts for a kept one.</param>
/// <param name="Crafts">The parent's own count that takes <paramref name="Count"/>, set only when the child line
/// is counted in units, so that a reader can say "units for crafts"; 0 otherwise.</param>
public sealed record BillFor(
  BillDepartment Department,
  BillLineKind Kind,
  string Code,
  double Count,
  double Crafts = 0
)
{
  /// <summary>The links of <paramref name="parts"/> in order of first appearance, those of one parent
  /// summed.</summary>
  internal static IReadOnlyList<BillFor>? Join(
    params IEnumerable<BillFor>?[] parts
  )
  {
    var sums =
      new Dictionary<(BillDepartment, BillLineKind, string), BillFor>();
    foreach (BillFor link in parts.Where(p => p != null).SelectMany(p => p!))
    {
      (BillDepartment, BillLineKind, string) key = (
        link.Department,
        link.Kind,
        link.Code
      );
      sums[key] = sums.TryGetValue(key, out BillFor? known)
        ? known with
        {
          Count = known.Count + link.Count,
          Crafts = known.Crafts + link.Crafts,
        }
        : link;
    }
    return sums.Count == 0 ? null : [.. sums.Values];
  }
}

/// <summary>One of the ways to make a code, in the player's language.</summary>
/// <param name="Take">The <see cref="BillEdge.Way"/> a <see cref="BillChoice"/> takes it by.</param>
/// <param name="Place">The machine, bench or flask the work is done at.</param>
/// <param name="Material">What it takes that the other ways of the same place do not, and the
/// diagrams any one of which it keeps; empty when the place alone tells it from the others.</param>
public sealed record BillWay(string Take, string Place, string Material)
{
  /// <summary>The place, then the material when there is one.</summary>
  public string Text => Material.Length == 0 ? Place : $"{Place}, {Material}";
}
#endif
