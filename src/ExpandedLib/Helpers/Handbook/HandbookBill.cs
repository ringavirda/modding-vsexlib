#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Helpers;

/// <summary>The Bill section of a product's handbook page: the whole bill of one of it, a line for
/// each thing the work takes, under the department that does it.</summary>
internal static class HandbookBill
{
  /// <summary>The department heading lines and the bill lines of one of
  /// <paramref name="collectible"/>, in <see cref="BillDepartment"/> order. Null for a
  /// collectible whose bill holds no work and no machine product: a <c>game:</c> code, a gathered
  /// one, or one made by no known edge.</summary>
  public static HandbookSection? Section(
    IWorldAccessor world,
    CollectibleObject collectible
  )
  {
    if (collectible.Code.Domain == GlobalConstants.DefaultDomain)
      return null;
    string code = collectible.Code.ToString();
    IReadOnlyList<BillLine> bill = Bill.Expand(world, code, 1);
    if (!bill.Any(l => l.Kind is BillLineKind.Work or BillLineKind.MadeBy))
      return null;

    var lines = new List<HandbookPart[]>();
    foreach (BillTextLine line in BillText.Lines(world, bill))
      if (line.Line == null)
        lines.Add([new TextPart(line.Text)]);
      else if (line.Stacks.Count > 0)
        lines.Add([new StackPart([.. line.Stacks], line.Text)]);
    return new HandbookSection(ExlibLang.HandbookBill, [.. lines]);
  }

  /// <summary>The codes of the bill lines and stations <see cref="Section"/> leaves out of
  /// <paramref name="collectible"/>'s page because they match no collectible; empty when the page has
  /// no bill.</summary>
  internal static IReadOnlyList<string> Dropped(
    IWorldAccessor world,
    CollectibleObject collectible
  )
  {
    IReadOnlyList<BillLine> bill = Bill.Expand(
      world,
      collectible.Code.ToString(),
      1
    );
    if (!bill.Any(l => l.Kind is BillLineKind.Work or BillLineKind.MadeBy))
      return [];
    var dropped = new List<string>();
    foreach (BillLine line in bill)
      if (BillText.Stacks(world, line.Code).Length == 0)
        dropped.Add(line.Code);
      else if (
        line.Kind is BillLineKind.Work or BillLineKind.MadeBy
        && line.Text.Length > 0
        && line.Text != GridBillSource.HandStation
        && BillSources.BlockOf(line.Text).Contains(':')
        && BillText.Stacks(world, BillSources.BlockOf(line.Text)).Length == 0
      )
        dropped.Add(line.Text);
    return dropped;
  }
}
#endif
