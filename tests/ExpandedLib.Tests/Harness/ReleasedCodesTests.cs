using System.Collections.Generic;
using ExpandedLib.Migrations;
using ExpandedLib.Testing;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="ReleasedCodes.Missing"/> and <see cref="ReleasedCodes.CoveredBy"/> on planted
/// histories and migrations.
/// </summary>
public class ReleasedCodesTests {
  private static (AssetLocation, AssetLocation) Pair(string from, string to) =>
    (new AssetLocation(from), new AssetLocation(to));

  private sealed class MoveMigration : IBlockCodeMigration {
    public string Name => "released move";

    public IEnumerable<(
      AssetLocation oldCode,
      AssetLocation newCode
    )> GetRemaps(ICoreServerAPI api) =>
      [Pair("planted:moved", "planted:target")];
  }

  private sealed class StateMigration
    : IBlockCodeMigration,
      IBlockEntityMigration {
    public string Name => "released state move";

    public IEnumerable<(
      AssetLocation oldCode,
      AssetLocation newCode
    )> GetRemaps(ICoreServerAPI api) =>
      [Pair("planted:stateful", "planted:target")];

    public void MigrateBlockEntity(
      AssetLocation oldCode,
      AssetLocation newCode,
      ITreeAttribute? oldState,
      BlockEntity newBlockEntity,
      IWorldAccessor world
    ) { }
  }

  private sealed class MoveItemMigration : IItemCodeMigration {
    public string Name => "released item move";

    public IEnumerable<(
      AssetLocation oldCode,
      AssetLocation newCode
    )> GetRemaps(ICoreServerAPI api) =>
      [Pair("planted:moveditem", "planted:targetitem")];
  }

  private sealed class PurgeMigration : IBlockRemoval {
    public string Name => "released purge";

    public IEnumerable<AssetLocation> GetRemovals(ICoreServerAPI api) =>
      [new AssetLocation("planted:purged")];
  }

  private static ReleasedCodes.Snapshot Held(
    string[]? blocks = null,
    string[]? items = null,
    string[]? entities = null,
    Dictionary<string, IReadOnlyList<string>>? blockEntities = null,
    string[]? behaviours = null,
    Dictionary<string, IReadOnlyList<string>>? treeKeys = null
  ) =>
    new(
      blocks ?? [],
      items ?? [],
      entities ?? [],
      blockEntities ?? [],
      behaviours ?? [],
      treeKeys ?? []
    );

  private static ReleasedCodes.Covered Moves(
    string[]? blocks = null,
    string[]? stateful = null,
    string[]? items = null
  ) =>
    new(
      new HashSet<string>(blocks ?? []),
      new HashSet<string>(stateful ?? []),
      new HashSet<string>(items ?? [])
    );

  [Fact]
  public void Every_released_kind_the_tree_lacks_is_reported() {
    var released = Held(
      blocks: ["a:kept", "a:gone"],
      items: ["a:keptitem", "a:goneitem"],
      entities: ["a:keptentity", "a:goneentity"],
      blockEntities: new() {
        ["a.Kept"] = ["a:kept"],
        ["a.Gone"] = ["a:gone"],
      },
      behaviours: ["a.KeptBehaviour", "a.GoneBehaviour"],
      treeKeys: new() {
        ["a.Kept"] = ["held:int", "lost:float"],
        ["a.Gone"] = ["any:int"],
      }
    );
    var current = Held(
      blocks: ["a:kept"],
      items: ["a:keptitem"],
      entities: ["a:keptentity"],
      blockEntities: new() { ["a.Kept"] = [] },
      behaviours: ["a.KeptBehaviour"],
      treeKeys: new() { ["a.Kept"] = ["held:int"] }
    );

    Assert.Equal(
      [
        "block a:gone",
        "item a:goneitem",
        "entity a:goneentity",
        "behaviour a.GoneBehaviour",
        "tree key a.Kept lost:float",
        "block entity a.Gone",
      ],
      ReleasedCodes.Missing(released, current, Moves(), [])
    );
  }

  [Fact]
  public void A_moved_block_or_item_is_not_reported() {
    var released = Held(
      blocks: ["a:moved", "a:gone"],
      items: ["a:moveditem", "a:goneitem"]
    );

    Assert.Equal(
      ["block a:gone", "item a:goneitem"],
      ReleasedCodes.Missing(
        released,
        Held(),
        Moves(blocks: ["a:moved"], items: ["a:moveditem"]),
        []
      )
    );
  }

  [Fact]
  public void A_withheld_wildcard_hides_codes_and_their_class() {
    var released = Held(
      blocks: ["a:later-one", "a:gone"],
      items: ["a:later-item"],
      blockEntities: new() { ["a.Later"] = ["a:later-one"] }
    );

    Assert.Equal(
      ["block a:gone"],
      ReleasedCodes.Missing(released, Held(), Moves(), ["a:later-*"])
    );
  }

  [Fact]
  public void A_class_key_is_covered_only_when_every_declaring_code_is() {
    var released = Held(
      blockEntities: new() {
        ["a.All"] = ["a:stateful", "a:later"],
        ["a.Half"] = ["a:stateful", "a:moved"],
        ["a.Keys"] = ["a:stateful", "a:moved"],
      },
      treeKeys: new() {
        ["a.All"] = ["lost:int"],
        ["a.Keys"] = ["lost:int"],
      }
    );
    var current = Held(blockEntities: new() { ["a.Keys"] = [] });

    Assert.Equal(
      ["block entity a.Half", "tree key a.Keys lost:int"],
      ReleasedCodes.Missing(
        released,
        current,
        Moves(blocks: ["a:stateful", "a:moved"], stateful: ["a:stateful"]),
        ["a:later"]
      )
    );
  }

  [Fact]
  public void Each_migration_kind_covers_its_codes_and_a_purge_covers_none() {
    using var world = new TestWorld();
    world.Register(TestBlocks.Configure(new Block(), "planted:target", 1));
    world.Register(TestBlocks.Configure(new Block(), "planted:purged", 2));
    world.RegisterItem("planted:targetitem");
    var released = Held(
      blocks:
      [
        "planted:moved",
        "planted:stateful",
        "planted:purged",
        "planted:lost",
        "planted:target",
      ],
      items: ["planted:moveditem", "planted:lostitem"]
    );

    ReleasedCodes.Covered covered = ReleasedCodes.CoveredBy(released, world);

    Assert.Equal(
      ["planted:moved", "planted:stateful"],
      new SortedSet<string>(covered.Blocks)
    );
    Assert.Equal(["planted:stateful"], covered.Stateful);
    Assert.Equal(["planted:moveditem"], covered.Items);
  }
}
