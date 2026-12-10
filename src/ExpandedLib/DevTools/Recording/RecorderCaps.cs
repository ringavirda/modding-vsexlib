#if GAME_GE_1_22
using System;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.DevTools;

/// <summary>The limits on what one recording writes of the world's changes: per entry, per recording, and the
/// counts of what the limits left out.</summary>
internal sealed class RecorderCaps
{
  /// <summary>Block entities the tree sampler tracks at once.</summary>
  public const int TrackedTrees = 256;

  /// <summary>Path changes one tracked block entity may write in a recording, so a block entity that changes
  /// constantly cannot spend the total of the others.</summary>
  public const int TreeShare = 1000;

  /// <summary>One kind's rows: how many an entry and the recording may hold, and how many were written and
  /// left out so far.</summary>
  internal sealed class Budget(int entry, int total)
  {
    /// <summary>Rows written so far in the recording.</summary>
    public int Written { get; private set; }

    /// <summary>Rows found and not written, entry caps and the total included.</summary>
    public int Dropped { get; private set; }

    /// <summary>Whether the recording's total is spent; the kind writes nothing more.</summary>
    public bool Spent => Written >= total;

    /// <summary>Counts <paramref name="rows"/> rows found and not written.</summary>
    public void Drop(int rows) => Dropped += rows;

    /// <summary>Settles <paramref name="found"/> rows for one entry.</summary>
    /// <returns><c>Write</c>, how many of them the entry holds (none once <see cref="Spent"/>);
    /// <c>Left</c>, how many it leaves out; <c>Reached</c>, whether this entry spent the total.</returns>
    public (int Write, int Left, bool Reached) Take(int found)
    {
      if (Spent)
      {
        Dropped += found;
        return (0, 0, false);
      }
      int write = Math.Min(found, Math.Min(entry, total - Written));
      Written += write;
      Dropped += found - write;
      return (write, found - write, Spent);
    }
  }

  /// <summary>Cell rows of the <c>blocks</c> entries.</summary>
  public Budget Blocks { get; } = new(256, 20000);

  /// <summary>Cell rows of the <c>nearby</c> entries.</summary>
  public Budget Nearby { get; } = new(64, 5000);

  /// <summary>Path changes of the <c>tree</c> entries.</summary>
  public Budget Trees { get; } = new(64, 10000);

  /// <summary>Rows of the <c>items</c> entries.</summary>
  public Budget Items { get; } = new(64, 5000);

  /// <summary>Rows of the <c>networks</c> entries.</summary>
  public Budget Networks { get; } = new(32, 5000);

  /// <summary>Block entities past <see cref="TrackedTrees"/> that were not tracked.</summary>
  public int UntrackedTrees { get; set; }

  /// <summary>What the limits left out, for the stop entry.</summary>
  /// <returns>Null when nothing was left out.</returns>
  public JObject? Truncated()
  {
    if (
      Blocks.Dropped
        + Nearby.Dropped
        + Trees.Dropped
        + Items.Dropped
        + Networks.Dropped
        + UntrackedTrees
      == 0
    )
      return null;
    return new JObject
    {
      ["blocks"] = Blocks.Dropped,
      ["nearby"] = Nearby.Dropped,
      ["tree"] = Trees.Dropped,
      ["items"] = Items.Dropped,
      ["networks"] = Networks.Dropped,
      ["trackedTrees"] = UntrackedTrees,
    };
  }
}
#endif
