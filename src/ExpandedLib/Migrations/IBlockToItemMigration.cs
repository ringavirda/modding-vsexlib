using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace ExpandedLib.Migrations;

/// <summary>
/// Declares blocks of an older version of a mod whose held stacks become items. Implementations need a public
/// parameterless constructor; <see cref="BlockMigrationModSystem"/> discovers every one. Placed instances are not
/// touched: declare them in an <see cref="IBlockCodeMigration"/>, whose remap the held stacks then do not take.
/// </summary>
public interface IBlockToItemMigration {
  /// <summary>Short human-readable name, used only for log output.</summary>
  string Name { get; }

  /// <summary>
  /// <c>(oldBlock, newItem, itemsPerBlock)</c>: full, domain-qualified codes, each new code a registered item, and
  /// the number of items, 1 or more, one block of the old code is worth. Pairs whose old block is absent in this
  /// world are skipped.
  /// </summary>
  IEnumerable<(
    AssetLocation oldBlock,
    AssetLocation newItem,
    int itemsPerBlock
  )> GetRemaps(ICoreServerAPI api);
}
