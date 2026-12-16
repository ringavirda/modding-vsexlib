#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace ExpandedLib.Bills;

/// <summary>One line of a bill as it is read: the items it shows and its text in the player's
/// language.</summary>
/// <param name="Department">The department the line is listed under.</param>
/// <param name="Line">The bill line; null for a department's heading.</param>
/// <param name="Stacks">The items the line's code names, up to twelve for a wildcard; empty for a
/// heading and for a code that matches no collectible.</param>
/// <param name="Text">The heading, the line's text, or for a code matching no collectible its code
/// and the no-route phrase.</param>
public sealed record BillTextLine(
  BillDepartment Department,
  BillLine? Line,
  IReadOnlyList<ItemStack> Stacks,
  string Text
);

/// <summary>The words of a bill: the text of each line as the handbook's Bill section prints it,
/// stations, seconds and notes included.</summary>
public static class BillText
{
  private const int MaxShown = 12;

  private static readonly HashSet<string> Unmatched = new(
    StringComparer.Ordinal
  );

  /// <summary>The heading and the lines of each department of <paramref name="bill"/>, in the
  /// order given, with the Any lines that print as the same collectible summed into the first of
  /// them. A code that matches no collectible is logged once and comes back with no stacks.</summary>
  /// <param name="world">The world whose collectibles and lang are read.</param>
  /// <param name="bill">An expanded bill, its lines grouped by department as
  /// <see cref="Bill.Expand(IWorldAccessor, string, int)"/> returns them.</param>
  /// <returns>One heading, then that department's lines, for each department present; empty for an
  /// empty bill.</returns>
  public static IReadOnlyList<BillTextLine> Lines(
    IWorldAccessor world,
    IReadOnlyList<BillLine> bill
  )
  {
    var lines = new List<BillTextLine>();
    foreach (
      IGrouping<BillDepartment, BillLine> department in bill.GroupBy(l =>
        l.Department
      )
    )
    {
      lines.Add(
        new BillTextLine(
          department.Key,
          null,
          [],
          Lang.Get(Heading(department.Key))
        )
      );
      foreach (BillLine line in MergeAny(world, department))
        lines.Add(Part(world, line));
    }
    return lines;
  }

  /// <summary>The lines of one department with the Any lines that print as the same collectible
  /// summed into the first of them.</summary>
  private static List<BillLine> MergeAny(
    IWorldAccessor world,
    IEnumerable<BillLine> department
  )
  {
    var merged = new List<BillLine>();
    var firstOf = new Dictionary<string, int>(StringComparer.Ordinal);
    foreach (BillLine line in department)
    {
      ItemStack[] stacks =
        line.Kind == BillLineKind.Any ? Stacks(world, line.Code) : [];
      if (stacks.Length == 0)
        merged.Add(line);
      else if (
        firstOf.TryGetValue(stacks[0].Collectible.Code.ToString(), out int at)
      )
        merged[at] = merged[at] with { Count = merged[at].Count + line.Count };
      else
      {
        firstOf[stacks[0].Collectible.Code.ToString()] = merged.Count;
        merged.Add(line);
      }
    }
    return merged;
  }

  private static string Heading(BillDepartment department) =>
    department switch
    {
      BillDepartment.Erecting => ExlibLang.BillDeptErecting,
      BillDepartment.Bench => ExlibLang.BillDeptBench,
      BillDepartment.MachineShop => ExlibLang.BillDeptMachineshop,
      BillDepartment.Mill => ExlibLang.BillDeptMill,
      BillDepartment.Smithy => ExlibLang.BillDeptSmithy,
      BillDepartment.Foundry => ExlibLang.BillDeptFoundry,
      BillDepartment.Cupola => ExlibLang.BillDeptCupola,
      BillDepartment.Stores => ExlibLang.BillDeptStores,
      _ => ExlibLang.BillDeptKept,
    };

  private static BillTextLine Part(IWorldAccessor world, BillLine line)
  {
    ItemStack[] stacks = Stacks(world, line.Code);
    if (stacks.Length == 0)
    {
      LogUnmatched(world, line.Code);
      return new BillTextLine(
        line.Department,
        line,
        [],
        $"{line.Code}: " + Lang.Get(ExlibLang.BillNoroute)
      );
    }
    string name = stacks[0].GetName();
    string counted = Counted(line, name);
    string text = line.Kind switch
    {
      BillLineKind.Work when line.Notes is { Count: > 0 } => Noted(
        world,
        line,
        name
      ),
      BillLineKind.Work => Work(world, line, counted),
      BillLineKind.Leftover => Lang.Get(ExlibLang.BillLeftover, counted),
      BillLineKind.Any => Lang.Get(ExlibLang.BillAny, counted),
      BillLineKind.MadeBy => MadeBy(world, line, counted),
      BillLineKind.NoRoute => $"{name}: " + Lang.Get(ExlibLang.BillNoroute),
      _ => counted,
    };
    return new BillTextLine(line.Department, line, stacks, text);
  }

  private static string Work(
    IWorldAccessor world,
    BillLine line,
    string counted
  )
  {
    string text = counted;
    if (line.Text.Length > 0 && StationName(world, line.Text) is { } station)
      text += ", " + station;
    double seconds = Bill.Seconds(world, line.Code);
    if (seconds > 0)
      text +=
        ", "
        + Lang.Get(
          ExlibLang.BillSeconds,
          seconds.ToString("0.#", CultureInfo.InvariantCulture)
        );
    return text;
  }

  private static string Noted(IWorldAccessor world, BillLine line, string name)
  {
    string station =
      line.Text.Length > 0 ? StationName(world, line.Text) ?? "" : "";
    return name
      + string.Concat(
        line.Notes!.Select(note =>
          ", "
          + Lang.Get(
            note.Key,
            [
              .. note.Figures.Select(f =>
                f.ToString("0.##", CultureInfo.InvariantCulture)
              ),
              station,
            ]
          )
        )
      );
  }

  private static string Counted(BillLine line, string name) =>
    line.Kind == BillLineKind.Kept
      ? name
      : Lang.Get(
          ExlibLang.ConstructionInfoStack,
          line.Count.ToString("0.##", CultureInfo.InvariantCulture),
          name
        )
        .Trim();

  private static string MadeBy(
    IWorldAccessor world,
    BillLine line,
    string counted
  ) =>
    line.Text.Length > 0 && StationName(world, line.Text) is { } station
      ? $"{counted}, " + Lang.Get(ExlibLang.BillMadeby, station)
      : counted;

  /// <summary>The name of the first block <paramref name="station"/> (a code, a wildcard or a key
  /// of <see cref="BillSources.RegisterStation"/>) matches; "by hand" for the hand station; the text
  /// itself when it has no domain; "Anvil" and "Clay forming" for the sites of smithing and clay
  /// recipes; null, logged once, when a code matches none.</summary>
  private static string? StationName(IWorldAccessor world, string station)
  {
    if (station == GridBillSource.HandStation)
      return Lang.Get(ExlibLang.BillHand);
    if (station == GridBillSource.AnvilStation)
      return Lang.Get(ExlibLang.BillAnvil);
    if (station == GridBillSource.ClayStation)
      return Lang.Get(ExlibLang.BillClayforming);
    string block = BillSources.BlockOf(station);
    if (!block.Contains(':'))
      return block;
    ItemStack[] stacks = Stacks(world, block);
    if (stacks.Length > 0)
      return stacks[0].GetName();
    LogUnmatched(world, station);
    return null;
  }

  private static void LogUnmatched(IWorldAccessor world, string code)
  {
    bool first;
    lock (Unmatched)
      first = Unmatched.Add(code);
    if (first)
      world.Logger.Warning("Bill text: '{0}' matches no collectible.", code);
  }

  internal static ItemStack[] Stacks(IWorldAccessor world, string code)
  {
    if (!code.Contains('*') && !code.Contains("@("))
    {
      var at = new AssetLocation(code);
      CollectibleObject? found =
        (CollectibleObject?)world.GetItem(at) ?? world.GetBlock(at);
      return found == null || found.Code == null ? [] : [new ItemStack(found)];
    }
    System.Func<AssetLocation, bool> matches = Matcher(code);
    return
    [
      .. world
        .Collectibles.Where(c => c?.Code != null && matches(c.Code))
        .Take(MaxShown)
        .Select(c => new ItemStack(c)),
    ];
  }

  /// <summary>The test a code written as a wildcard (<c>domain:path-*</c>) or as the game's
  /// regular expression form (<c>domain:@(path-a|path-b)</c>, or <c>@(domain:a|domain:b)</c>
  /// for the whole code) applies to a collectible's code.</summary>
  private static System.Func<AssetLocation, bool> Matcher(string code)
  {
    int at = code.IndexOf("@(", StringComparison.Ordinal);
    if (at < 0)
    {
      var wildcard = new AssetLocation(code);
      return c => WildcardUtil.Match(wildcard, c);
    }
    var expression = new Regex("^" + code[(at + 1)..] + "$");
    if (at == 0)
      return c => expression.IsMatch(c.ToString());
    string domain = code[..(at - 1)];
    return c =>
      (domain == "*" || c.Domain == domain) && expression.IsMatch(c.Path);
  }
}
#endif
