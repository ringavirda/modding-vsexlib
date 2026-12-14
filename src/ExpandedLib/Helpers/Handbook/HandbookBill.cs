#if GAME_GE_1_22
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ExpandedLib.Bills;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace ExpandedLib.Helpers;

/// <summary>The Bill section of a product's handbook page: the whole bill of one of it, a line for
/// each thing the work takes, under the department that does it.</summary>
internal static class HandbookBill
{
  private const string GameDomain = "game:";
  private const int MaxShown = 12;

  /// <summary>The department heading lines and the bill lines of one of
  /// <paramref name="collectible"/>, in <see cref="BillDepartment"/> order. Null for a
  /// <c>game:</c> collectible and for one whose bill holds no work and no machine product: a leaf,
  /// gathered, or made by no known edge.</summary>
  public static HandbookSection? Section(
    IWorldAccessor world,
    CollectibleObject collectible
  )
  {
    string code = collectible.Code.ToString();
    if (false)
      return null;
    IReadOnlyList<BillLine> bill = Bill.Expand(world, code, 1);
    if (
      !bill.Any(l =>
        l.Kind is BillLineKind.Work or BillLineKind.MadeBy
      )
    )
      return null;

    var lines = new List<HandbookPart[]>();
    foreach (
      IGrouping<BillDepartment, BillLine> department in bill.GroupBy(l =>
        l.Department
      )
    )
    {
      lines.Add([new TextPart(Lang.Get(Heading(department.Key)))]);
      foreach (BillLine line in department)
        lines.Add([Part(world, line)]);
    }
    return new HandbookSection(ExlibLang.HandbookBill, [.. lines]);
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

  private static StackPart Part(IWorldAccessor world, BillLine line)
  {
    ItemStack[] stacks = Stacks(world, line.Code);
    string name = stacks.Length > 0 ? stacks[0].GetName() : line.Code;
    string counted = Counted(line, name);
    string text = line.Kind switch
    {
      BillLineKind.Work => Work(world, line, counted),
      BillLineKind.Leftover => Lang.Get(ExlibLang.BillLeftover, counted),
      BillLineKind.Any => Lang.Get(ExlibLang.BillAny, counted),
      BillLineKind.MadeBy => $"{counted}, "
        + Lang.Get(ExlibLang.BillMadeby, StationName(world, line.Text)),
      BillLineKind.NoRoute => $"{name}: " + Lang.Get(ExlibLang.BillNoroute),
      _ => counted,
    };
    return new StackPart(stacks, text);
  }

  private static string Work(IWorldAccessor world, BillLine line, string counted)
  {
    string text = counted;
    if (line.Text.Length > 0)
      text += ", " + StationName(world, line.Text);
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

  private static string Counted(BillLine line, string name) =>
    line.Kind == BillLineKind.Kept
      ? name
      : Lang
        .Get(
          ExlibLang.ConstructionInfoStack,
          line.Count.ToString("0.##", CultureInfo.InvariantCulture),
          name
        )
        .Trim();

  private static string StationName(IWorldAccessor world, string station)
  {
    CollectibleObject? block = world.GetBlock(new AssetLocation(station));
    return block == null || block.Code == null
      ? station
      : new ItemStack(block).GetName();
  }

  private static ItemStack[] Stacks(IWorldAccessor world, string code)
  {
    var at = new AssetLocation(code);
    if (!code.Contains('*'))
    {
      CollectibleObject? found =
        (CollectibleObject?)world.GetItem(at) ?? world.GetBlock(at);
      return found == null || found.Code == null ? [] : [new ItemStack(found)];
    }
    return
    [
      .. world
        .Collectibles.Where(c =>
          c?.Code != null && WildcardUtil.Match(at, c.Code)
        )
        .Take(MaxShown)
        .Select(c => new ItemStack(c)),
    ];
  }
}
#endif
