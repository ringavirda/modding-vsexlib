using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ExpandedLib.Migrations;
using ExpandedLib.Registries;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Testing;

/// <summary>
/// Every block code that has ever shipped, read from the release artifacts in <c>dist/Releases/</c>
/// rather than from the live registry. This is the migration contract: a code in this list must
/// still reach a live block after migration; a code absent from it never shipped and needs no
/// migrator.
/// <para>
/// Three mods have shipped: <c>exlib</c>, <c>ppex</c> (now iiex) and <c>smex</c>; no iiex, siex or
/// hpex build has been released. Rows accumulate and are never pruned - a variant grammar can change
/// between releases and both spellings are in player worlds. The rows themselves live in each mod's
/// own test <c>ModuleInit</c>, registered through <see cref="ReleasedHistory"/>; this type is the
/// old entry point they still read through.
/// </para>
/// <para>
/// A mod that commits its released history as a file instead writes a <see cref="Snapshot"/> with
/// <see cref="Derive"/> and checks the tree against it with <see cref="Current"/>,
/// <see cref="CoveredBy"/> and <see cref="Missing"/>.
/// </para>
/// </summary>
public static class ReleasedCodes {
  /// <summary>One shipped blocktype: where it lived, its base code, and every concrete code it
  /// expanded to.</summary>
  public sealed record Shipped(
    string Domain,
    string AssetPath,
    string BaseCode,
    string[] Codes
  );

  /// <summary>A block-entity class string a released blocktype declared, and the blocktypes that
  /// declared it.</summary>
  public sealed record ShippedEntityClass(
    string Domain,
    string Class,
    string[] AssetPaths
  );

  /// <summary>ppex, every release up to and including 0.6.8 - 19 blocktypes, 292 concrete codes.</summary>
  public static IReadOnlyList<Shipped> Ppex =>
    ReleasedHistory.For("iiex")?.Shipped ?? [];

  /// <summary>smex, every release up to and including 0.9.8 - 35 blocktypes, 351 concrete codes.</summary>
  public static IReadOnlyList<Shipped> Smex =>
    ReleasedHistory.For("siex")?.Shipped ?? [];

  /// <summary>exlib 0.7.0 - no blocktype JSON, but the filler every mega-block footprint writes
  /// into released worlds carries the same migration contract as a placed block.</summary>
  public static IReadOnlyList<Shipped> Exlib =>
    ReleasedHistory.For("exlib")?.Shipped ?? [];

  /// <summary>Every block-entity class string a released blocktype declared, with the blocktypes
  /// that declared it.</summary>
  public static IReadOnlyList<ShippedEntityClass> EntityClasses =>
    [.. ReleasedHistory.AllEntityClasses];

  /// <summary>Every shipped blocktype across all three released mods.</summary>
  public static IEnumerable<Shipped> All => ReleasedHistory.AllShipped;

  /// <summary>Every concrete code that has ever been placed in a released world.</summary>
  public static IEnumerable<string> AllCodes => All.SelectMany(s => s.Codes);

  /// <summary>What one release put into player worlds, or what the tree holds of it now. Every list
  /// is ordinally sorted.</summary>
  /// <param name="Blocks">Domain-qualified block codes, one per variant.</param>
  /// <param name="Items">Domain-qualified item codes, one per variant.</param>
  /// <param name="Entities">Domain-qualified entity codes, one per variant.</param>
  /// <param name="BlockEntities">Saved block-entity class key to the block codes declaring
  /// it.</param>
  /// <param name="Behaviours">Registry keys of block-entity, block, collectible and entity
  /// behaviours.</param>
  /// <param name="TreeKeys">Saved block-entity class key to the tree keys it writes, as
  /// <see cref="TreeKeys.Of"/> spells them.</param>
  public sealed record Snapshot(
    IReadOnlyList<string> Blocks,
    IReadOnlyList<string> Items,
    IReadOnlyList<string> Entities,
    IReadOnlyDictionary<string, IReadOnlyList<string>> BlockEntities,
    IReadOnlyList<string> Behaviours,
    IReadOnlyDictionary<string, IReadOnlyList<string>> TreeKeys
  );

  /// <summary>The released block and item codes a registered migration rewrites.</summary>
  /// <param name="Blocks">Block codes an <see cref="IBlockCodeMigration"/> moves onto a registered
  /// block.</param>
  /// <param name="Stateful">Those of <paramref name="Blocks"/> whose migration is also an
  /// <see cref="IBlockEntityMigration"/>.</param>
  /// <param name="Items">Item codes an <see cref="IItemCodeMigration"/> moves onto a registered
  /// item.</param>
  public sealed record Covered(
    IReadOnlySet<string> Blocks,
    IReadOnlySet<string> Stateful,
    IReadOnlySet<string> Items
  );

  /// <summary>Reads what a release of <paramref name="mods"/> puts into a world.</summary>
  /// <param name="shipped">A world loaded with <see cref="TestWorld.LoadAsShipped"/>.</param>
  /// <param name="vanilla">A world loaded with no listed mod; a <c>game:</c> code it lacks counts as
  /// released by the mods.</param>
  /// <param name="mods">The assemblies whose registered types are released, each declaring
  /// <c>[assembly: ExDomain]</c>; the <c>entities</c> assets of those domains are read.</param>
  /// <param name="treeKeyFolder">The folder of tree-key goldens, one <c>ClassName.txt</c> per block
  /// entity; a class without one has no tree keys here.</param>
  public static Snapshot Derive(
    TestWorld shipped,
    TestWorld vanilla,
    IReadOnlyList<Assembly> mods,
    string treeKeyFolder
  ) {
    HashSet<string> domains = Domains(mods);
    Dictionary<string, string> behaviourKeys = BehaviourKeys(mods)
      .ToDictionary(b => b.Type.FullName!, b => b.Key);
    HashSet<string> known = [.. behaviourKeys.Values];
    var entities = new SortedDictionary<string, SortedSet<string>>(
      StringComparer.Ordinal
    );
    var behaviours = new SortedSet<string>(StringComparer.Ordinal);
    var trees = new SortedDictionary<string, IReadOnlyList<string>>(
      StringComparer.Ordinal
    );

    foreach (CollectibleObject held in Collectibles(shipped)) {
      foreach (CollectibleBehavior behaviour in held.CollectibleBehaviors ?? [])
        if (
          behaviourKeys.TryGetValue(
            behaviour.GetType().FullName!,
            out string? key
          )
        )
          behaviours.Add(key);
      if (held is not Block block)
        continue;
      foreach (BlockEntityBehaviorType declared in block.BlockEntityBehaviors ?? [])
        if (known.Contains(declared.Name))
          behaviours.Add(declared.Name);
      // Filler cells name the behaviours they host in the principal's attributes.
      if (block.Attributes?.Token is JContainer attributes)
        foreach (JValue value in attributes.DescendantsAndSelf().OfType<JValue>())
          if (value.Value is string named && known.Contains(named))
            behaviours.Add(named);
      if (
        block.EntityClass is not { } declaredClass
        || shipped.Api.ClassRegistry.GetBlockEntity(declaredClass)
          is not { } type
        || !mods.Any(m => m.GetName().Name == type.Assembly.GetName().Name)
      )
        continue;
      string saved = EntityRegistry.KeyFor(string.Empty, type);
      if (!entities.TryGetValue(saved, out SortedSet<string>? codes)) {
        entities[saved] = codes = new SortedSet<string>(StringComparer.Ordinal);
        string golden = Path.Combine(treeKeyFolder, type.Name + ".txt");
        if (File.Exists(golden))
          trees[saved] = File.ReadAllLines(golden);
      }
      codes.Add(block.Code.ToString());
    }

    return new Snapshot(
      Owned(Blocks(shipped), Blocks(vanilla), domains),
      Owned(Items(shipped), Items(vanilla), domains),
      EntityCodes(domains),
      entities.ToDictionary(
        e => e.Key,
        e => (IReadOnlyList<string>)[.. e.Value]
      ),
      [.. behaviours],
      trees
    );
  }

  /// <summary>What the tree holds of <paramref name="released"/>: every code it registers, the
  /// released class keys its class registry still loads, every behaviour key it registers and the
  /// tree keys each loadable class writes now. A loadable class lists no codes.</summary>
  /// <param name="released">The history whose class keys and tree keys are looked up.</param>
  /// <param name="loaded">A world loaded with <see cref="TestWorld.LoadAsShipped"/>.</param>
  /// <param name="mods">As <see cref="Derive"/> takes them.</param>
  /// <param name="treeKeys">The keys a block entity of the given type writes now.</param>
  public static Snapshot Current(
    Snapshot released,
    TestWorld loaded,
    IReadOnlyList<Assembly> mods,
    System.Func<Type, IReadOnlyList<string>> treeKeys
  ) {
    var entities = new Dictionary<string, IReadOnlyList<string>>();
    var trees = new Dictionary<string, IReadOnlyList<string>>();
    foreach (string key in released.BlockEntities.Keys) {
      if (loaded.Api.ClassRegistry.GetBlockEntity(key) is not { } type)
        continue;
      entities[key] = [];
      if (released.TreeKeys.ContainsKey(key))
        trees[key] = treeKeys(type);
    }
    return new Snapshot(
      Blocks(loaded),
      Items(loaded),
      EntityCodes(Domains(mods)),
      entities,
      [.. BehaviourKeys(mods).Select(b => b.Key).Order(StringComparer.Ordinal)],
      trees
    );
  }

  /// <summary>Runs the game's own remap table over <paramref name="loaded"/>, with a placeholder
  /// registered for every released code it no longer holds. The placeholders stay in the
  /// world.</summary>
  /// <param name="released">The history whose codes are looked up.</param>
  /// <param name="loaded">A world loaded with <see cref="TestWorld.LoadAsShipped"/>, its registries
  /// still as that load left them.</param>
  /// <returns>The released codes some migration in a loaded assembly rewrites.</returns>
  public static Covered CoveredBy(Snapshot released, TestWorld loaded) {
    HashSet<string> blocks = [.. Blocks(loaded)];
    HashSet<string> items = [.. Items(loaded)];
    string[] goneBlocks = [.. released.Blocks.Where(c => !blocks.Contains(c))];
    string[] goneItems = [.. released.Items.Where(c => !items.Contains(c))];
    int id = 1 + loaded.World.Blocks.Max(b => b?.Id ?? 0);
    foreach (string code in goneBlocks)
      loaded.Register(TestBlocks.Configure(new Block(), code, id++));
    foreach (string code in goneItems)
      loaded.RegisterItem(code);

    var system = new BlockMigrationModSystem();
    ReflectionHelpers.SetField(system, "_sapi", loaded.Api);
    ReflectionHelpers.SetField(
      system,
      "<Mod>k__BackingField",
      loaded.Mods.GetMod("exlib")!
    );
    system.BuildRemapTable();

    var moved = new HashSet<string>(StringComparer.Ordinal);
    var stateful = new HashSet<string>(StringComparer.Ordinal);
    foreach (var (code, entry) in system._remap) {
      if (entry.NewBlock == null)
        continue;
      moved.Add(code.ToString());
      if (entry.BlockEntityMigration != null)
        stateful.Add(code.ToString());
    }
    return new Covered(
      moved,
      stateful,
      system._itemRemap.Keys.Select(c => c.ToString()).ToHashSet()
    );
  }

  /// <summary>Every released code and save key that <paramref name="current"/> neither holds, nor a
  /// migration covers, nor <paramref name="withheld"/> names; each as one line naming its kind.
  /// </summary>
  /// <remarks>A class key or tree key of a block entity is covered when every released code declaring
  /// the class is in <see cref="Covered.Stateful"/> or withheld. Behaviour keys are covered by
  /// nothing.</remarks>
  /// <param name="released">The committed history.</param>
  /// <param name="current">What the tree holds, from <see cref="Current"/>.</param>
  /// <param name="covered">From <see cref="CoveredBy"/>.</param>
  /// <param name="withheld">Domain-qualified code wildcards the release leaves unregistered.</param>
  public static IReadOnlyList<string> Missing(
    Snapshot released,
    Snapshot current,
    Covered covered,
    IReadOnlyCollection<string> withheld
  ) {
    bool Withheld(string code) =>
      withheld.Any(w => WildcardUtil.Match(w, code));
    var missing = new List<string>();

    void Codes(
      string kind,
      IReadOnlyList<string> before,
      IReadOnlyList<string> now,
      IReadOnlySet<string>? moved
    ) {
      HashSet<string> held = [.. now];
      missing.AddRange(
        before
          .Where(c =>
            !held.Contains(c)
            && moved?.Contains(c) != true
            && !Withheld(c)
          )
          .Select(c => $"{kind} {c}")
      );
    }

    Codes("block", released.Blocks, current.Blocks, covered.Blocks);
    Codes("item", released.Items, current.Items, covered.Items);
    Codes("entity", released.Entities, current.Entities, null);
    Codes("behaviour", released.Behaviours, current.Behaviours, null);

    foreach (var (key, declaring) in released.BlockEntities) {
      if (declaring.All(c => covered.Stateful.Contains(c) || Withheld(c)))
        continue;
      if (!current.BlockEntities.ContainsKey(key)) {
        missing.Add($"block entity {key}");
        continue;
      }
      if (!released.TreeKeys.TryGetValue(key, out var written))
        continue;
      HashSet<string> now = [.. current.TreeKeys.GetValueOrDefault(key, [])];
      missing.AddRange(
        written.Where(k => !now.Contains(k)).Select(k => $"tree key {key} {k}")
      );
    }
    return missing;
  }

  /// <summary>Reads a history <see cref="Write"/> wrote.</summary>
  /// <exception cref="InvalidOperationException">The file holds no history.</exception>
  public static Snapshot Read(string file) =>
    JsonConvert.DeserializeObject<Snapshot>(File.ReadAllText(file))
    ?? throw new InvalidOperationException($"no released history in {file}");

  /// <summary>Writes <paramref name="snapshot"/> to <paramref name="file"/> as indented JSON,
  /// creating its folder.</summary>
  public static void Write(Snapshot snapshot, string file) {
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(
      file,
      JsonConvert
        .SerializeObject(snapshot, Formatting.Indented)
        .ReplaceLineEndings("\n") + "\n"
    );
  }

  private static IEnumerable<CollectibleObject> Collectibles(TestWorld world) =>
    world
      .World.Blocks.Where(b => b is { Id: not 0, Code: not null })
      .Cast<CollectibleObject>()
      .Concat(world.World.Items.Where(i => i?.Code != null));

  private static IReadOnlyList<string> Blocks(TestWorld world) =>
    Sorted(
      Collectibles(world).OfType<Block>().Select(b => b.Code.ToString())
    );

  private static IReadOnlyList<string> Items(TestWorld world) =>
    Sorted(Collectibles(world).OfType<Item>().Select(i => i.Code.ToString()));

  private static IReadOnlyList<string> Sorted(IEnumerable<string> codes) =>
    [.. codes.Distinct().Order(StringComparer.Ordinal)];

  private static IReadOnlyList<string> Owned(
    IReadOnlyList<string> shipped,
    IReadOnlyList<string> vanilla,
    HashSet<string> domains
  ) {
    HashSet<string> without = [.. vanilla];
    return
    [
      .. shipped.Where(c =>
        domains.Contains(c[..c.IndexOf(':')]) || !without.Contains(c)
      ),
    ];
  }

  private static HashSet<string> Domains(IReadOnlyList<Assembly> mods) =>
    [
      .. mods.Select(m =>
        m.GetCustomAttribute<ExDomainAttribute>()?.Domain
        ?? throw new InvalidOperationException(
          $"{m.GetName().Name} declares no [assembly: ExDomain]"
        )
      ),
    ];

  private static IEnumerable<(Type Type, string Key)> BehaviourKeys(
    IReadOnlyList<Assembly> mods
  ) =>
    ReflectionScan
      .GetCandidateTypes([.. mods])
      .Where(t =>
        t.GetCustomAttributes()
          .Any(a =>
            a
              is BlockEntityBehaviorRegisterAttribute
                or BlockBehaviorRegisterAttribute
                or CollectibleBehaviorRegisterAttribute
                or EntityBehaviorRegisterAttribute
          )
      )
      .Select(t => (t, EntityRegistry.KeyFor(string.Empty, t)));

  private static IReadOnlyList<string> EntityCodes(HashSet<string> domains) {
    var codes = new List<string>();
    foreach (string domain in domains) {
      string entities = Path.Combine(RepoPaths.Assets(domain), "entities");
      if (!Directory.Exists(entities))
        continue;
      foreach (
        string file in Directory.EnumerateFiles(
          entities,
          "*.json",
          SearchOption.AllDirectories
        )
      ) {
        JObject json = JObject.Parse(File.ReadAllText(file));
        codes.AddRange(
          DefinitionCodes
            .Expand(json, domain, (string)json["code"]!)
            .Select(r => r.Code)
        );
      }
    }
    return Sorted(codes);
  }
}
