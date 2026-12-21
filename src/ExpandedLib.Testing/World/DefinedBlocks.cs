using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ExpandedLib.Definitions;
using ExpandedLib.Registries;
using ExpandedLib.Structures;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.Common;
using Vintagestory.ServerMods.NoObf;
#if GAME_GE_1_22
using Vintagestory.API.Datastructures;
using Vintagestory.Common.Datastructures;
#endif

namespace ExpandedLib.Testing;

/// <summary>
/// Code-first definitions stood up as the blocks the game registers from them: a real class
/// registry, each variant's JSON resolved the way the object loader resolves it, and the block built
/// by vanilla's own <see cref="BlockType.CreateBlock"/>.
/// </summary>
public sealed partial class TestWorld {
  /// <summary>Block ids <see cref="DefineBlock"/> and <see cref="LoadAssets"/> hand out, clear of
  /// the ids fixtures and <see cref="StructureRig"/> use.</summary>
  private const int FirstDefinedId = 40000;

  private ClassRegistry? _classes;
  private int _nextDefinedId = FirstDefinedId;

  /// <summary>The tag registries this world binds to when it defines items, in place of ones of
  /// its own; null for its own.</summary>
  internal SharedTagRegistries? SharedTags { get; set; }

  /// <summary>Principals <see cref="StructureBreaks"/> has placed in this world, each 32 blocks
  /// along X from the last.</summary>
  internal int BreakSites { get; set; }

  /// <summary>Every block entity in the store, loaded chunk or not.</summary>
  internal IEnumerable<KeyValuePair<BlockPos, BlockEntity>> BlockEntities =>
    _blockEntities;

  /// <summary>The cells of the structure fillers whose entity names <paramref name="principal"/>,
  /// in the order they were first indexed.</summary>
  internal BlockPos[] FillersOf(BlockPos principal) =>
    _blockEntities.FillersOf(
      principal,
      at => GetBlock(at) is BlockStructureFiller
    );

  /// <summary>The <see cref="FillersOf"/> calls made so far.</summary>
  internal int FillersReads => _blockEntities.Reads;

  /// <summary>The entries <see cref="FillersOf"/> has walked across all its calls.</summary>
  internal long FillersVisited => _blockEntities.Visited;

  /// <summary>The fillers queued for indexing across all <see cref="FillersOf"/> calls.</summary>
  internal long FillersQueued => _blockEntities.Queued;

  /// <summary>Unloads every block entity and clears every cell within <paramref name="reach"/>
  /// blocks of <paramref name="at"/> along X and Z, at any height, and forgets the calls every
  /// substitute recorded (<see cref="ForgetCalls"/>), so a site a case is done with no longer weighs
  /// on the world.</summary>
  /// <remarks>An entity is dropped as <see cref="Unload"/> drops it, not removed: nothing drops and
  /// no removal hook runs.</remarks>
  internal void Free(BlockPos at, int reach) {
    bool Within(BlockPos p) =>
      Math.Abs(p.X - at.X) <= reach && Math.Abs(p.Z - at.Z) <= reach;
    foreach (
      BlockPos pos in _blockEntities.Select(e => e.Key).Where(Within).ToList()
    )
      Unload(pos);
    foreach (BlockPos pos in _blocks.Keys.Where(Within).ToList())
      _blocks.Remove(pos);
    foreach (BlockPos pos in _fluids.Keys.Where(Within).ToList())
      _fluids.Remove(pos);
    ForgetCalls();
  }

  /// <summary>Every cell of the solid layer, loaded chunk or not.</summary>
  internal IEnumerable<KeyValuePair<BlockPos, Block>> SolidBlocks => _blocks;

  /// <summary>Every cell of the fluid layer, loaded chunk or not.</summary>
  internal IEnumerable<KeyValuePair<BlockPos, Block>> FluidBlocks => _fluids;

  /// <summary>Registers every <see cref="RegisterAttribute"/>-decorated block, block entity, item
  /// and behaviour class in <paramref name="assemblies"/> under the key the game registers it by, in
  /// a real class registry; classes of other kinds are skipped.</summary>
  /// <remarks>A world holding that registry answers <see cref="Api"/>'s and <see cref="World"/>'s
  /// <c>ClassRegistry</c> from it, and creates a block entity the accessor spawns without a
  /// <see cref="RegisterBlockEntityFactory"/> factory from it, with its declared behaviours, as the
  /// engine does, building a behaviour named in <see cref="RegisterBlockEntityBehaviorFactory"/>
  /// from its factory.
  /// <para>The (key, type) list an assembly registers is scanned once per assembly and domain
  /// and kept for the life of the process, so every later world registers from it in the same
  /// order; a domain recorded since the last call (<see cref="EntityRegistry.RegisterAll"/>)
  /// keys a fresh scan.</para></remarks>
  /// <returns>This world.</returns>
  public TestWorld RegisterClasses(params Assembly[] assemblies) {
    foreach (Assembly asm in assemblies)
      foreach (
        (string key, Type type) in RegistrableClasses.GetOrAdd(
          (asm, EntityRegistry.DomainOf(asm, asm.GetName().Name ?? "")),
          ScanRegistrable
        )
      )
        RegisterClass(key, type);
    return this;
  }

  private static readonly ConcurrentDictionary<
    (Assembly Asm, string Domain),
    IReadOnlyList<(string Key, Type Type)>
  > RegistrableClasses = new();

  private static IReadOnlyList<(string Key, Type Type)> ScanRegistrable(
    (Assembly Asm, string Domain) id
  ) {
    (Assembly asm, string domain) = id;
    var found = new List<(string, Type)>();
    foreach (Type type in ReflectionScan.GetCandidateTypes(asm))
      if (
        IsRegistrable(type)
        && type.GetCustomAttributes().OfType<RegisterAttribute>().Any()
      )
        found.Add((EntityRegistry.KeyFor(domain, type), type));
    return found;
  }

  /// <summary>Registers the classes the install's vanilla mod systems register, in this world's
  /// real class registry, as the game does before any mod loads.</summary>
  /// <returns>The full names of the vanilla systems whose <c>Start</c> threw.</returns>
  /// <exception cref="InvalidOperationException">No game install resolves.</exception>
  internal IReadOnlyList<string> RegisterVanillaClasses() =>
    StartVanillaMods(
      VsAssemblyResolver.InstallPath
        ?? throw new InvalidOperationException(
          "No game install found - set the game's env var or provision .game/<slug>."
        ),
      Classes()
    );

  /// <summary>Registers <paramref name="type"/> under <paramref name="key"/> in this world's real
  /// class registry by its base type (block, block entity, item, or a behaviour of either); the
  /// way to add a vanilla class (<c>"Animatable"</c>) a definition names.</summary>
  /// <exception cref="ArgumentException"><paramref name="type"/> is none of the six.</exception>
  /// <returns>This world.</returns>
  public TestWorld RegisterClass(string key, Type type) {
    ClassRegistry classes = Classes();
    if (typeof(Block).IsAssignableFrom(type))
      classes.RegisterBlockClass(key, type);
    else if (typeof(BlockEntity).IsAssignableFrom(type))
      classes.RegisterBlockEntityType(key, type);
    else if (typeof(BlockBehavior).IsAssignableFrom(type))
      classes.RegisterBlockBehaviorClass(key, type);
    else if (typeof(BlockEntityBehavior).IsAssignableFrom(type))
      classes.RegisterBlockEntityBehaviorClass(key, type);
    else if (typeof(Item).IsAssignableFrom(type))
      classes.RegisterItemClass(key, type);
    else if (typeof(CollectibleBehavior).IsAssignableFrom(type))
      classes.RegisterCollectibleBehaviorClass(key, type);
    else
      throw new ArgumentException(
        $"{type.FullName} is not a block, block entity, item or behaviour class.",
        nameof(type)
      );
    return this;
  }

  /// <summary>The block the game registers for <paramref name="variant"/> of
  /// <paramref name="def"/>, registered in this world.</summary>
  /// <remarks>Its <c>*ByType</c> keys and <c>{group}</c> placeholders are resolved for that variant,
  /// the block is built through <see cref="BlockType.CreateBlock"/> against the classes
  /// <see cref="RegisterClasses"/> put in this world, given a fresh id (from 40000) and this world's
  /// api, its <c>drops</c> are resolved against this world's registries, and its
  /// <see cref="Block.OnLoaded"/> is run.</remarks>
  /// <param name="variant">One of <see cref="DefinitionCodes.Expand"/>'s results for
  /// <paramref name="def"/>.</param>
  /// <exception cref="InvalidOperationException"><see cref="RegisterClasses"/> has not run.</exception>
  /// <exception cref="LayoutException">The block's layout fails its load check.</exception>
  public Block DefineBlock(ExBlockDef def, DefinitionCodes.Registered variant) {
    Block block = Build(def, variant);
    Finish(block);
    return block;
  }

  /// <summary>Every variant of every definition in <paramref name="defs"/>, built and registered
  /// as <see cref="DefineBlock"/> builds one, their <c>drops</c> resolved and their
  /// <see cref="Block.OnLoaded"/> run only once all are registered, the order the engine
  /// keeps.</summary>
  /// <exception cref="InvalidOperationException"><see cref="RegisterClasses"/> has not
  /// run.</exception>
  internal IReadOnlyList<Block> DefineBlocks(IEnumerable<ExBlockDef> defs) {
    Block[] blocks =
    [
      .. defs.SelectMany(def =>
        DefinitionCodes.Expand(def).Select(variant => Build(def, variant))
      ),
    ];
    foreach (Block block in blocks)
      Finish(block);
    return blocks;
  }

  /// <summary>Every variant of every definition in <paramref name="defs"/>, built as the game builds
  /// an item from its itemtype through <see cref="ItemType.CreateItem"/> against the classes
  /// <see cref="RegisterClasses"/> put in this world, each given a fresh id and this world's api and
  /// registered; their <see cref="CollectibleObject.OnLoaded"/> runs once all are registered.</summary>
  /// <exception cref="InvalidOperationException"><see cref="RegisterClasses"/> has not
  /// run.</exception>
  internal IReadOnlyList<Item> DefineItems(IEnumerable<ExItemDef> defs) {
#if GAME_GE_1_22
    BindTags();
#endif
    Item[] items =
    [
      .. defs.SelectMany(def =>
        DefinitionCodes.Expand(def).Select(variant => BuildItem(def, variant))
      ),
    ];
    foreach (Item item in items)
      GameStatics.Load(item, Api);
    return items;
  }

#if GAME_GE_1_22
  private bool _tagsBound;

  /// <summary>Gives <see cref="Api"/> collectible and entity tag registries and binds the tag
  /// readers' process-wide statics to them, as <see cref="LoadAssets"/> does; once per
  /// world.</summary>
  private void BindTags()
  {
    if (_tagsBound)
      return;
    var coreApi = (ICoreAPI)Api;
    if (SharedTags is { } shared)
    {
      coreApi.CollectibleTagRegistry.Returns(shared.Collectible);
      coreApi.EntityTagRegistry.Returns(shared.Entity);
      shared.Bind();
      _tagsBound = true;
      return;
    }
    var collectibleTags = new ConcurrentTagRegistry(Log, "collectible");
    var entityTags = new ConcurrentTagRegistryFast(Log, "entity");
    coreApi.CollectibleTagRegistry.Returns(collectibleTags);
    coreApi.EntityTagRegistry.Returns(entityTags);
    GenericComplexConditionConverter.StaticInit(collectibleTags, entityTags);
    CollectibleTagSetConverter.StaticInit(collectibleTags);
    EntityTagSetConverter.StaticInit(entityTags);
    _tagsBound = true;
  }
#endif

  private Item BuildItem(ExItemDef def, DefinitionCodes.Registered variant) {
    if (_classes == null)
      throw new InvalidOperationException(
        "DefineItems builds through the class registry; call RegisterClasses first."
      );

    var code = new AssetLocation(variant.Code);
    var variants = Variants(variant);
    var json = def.ToJson();
    json.Remove("variantgroups");
    SolveByType.Invoke(null, [json, code.Path, variants]);

    var type = new ItemType();
    JsonUtil.PopulateObject(
      type,
      json,
      JsonUtil.CreateSerializerForDomain(code.Domain)
    );
    type.Code = code;
    type.Variant = variants;

    Item item = type.CreateItem(Api);
    item.ItemId = _nextItemId++;
    ReflectionHelpers.SetField(item, "api", Api);
    Register(item);
    return item;
  }

  private static Vintagestory.API.Datastructures.OrderedDictionary<
    string,
    string
  > Variants(DefinitionCodes.Registered variant) {
    var variants = new Vintagestory.API.Datastructures.OrderedDictionary<
      string,
      string
    >();
    foreach (var (key, value) in variant.Variants)
      variants[key] = value;
    return variants;
  }

  // Builds the variant's block through the class registry and registers it under a fresh id.
  private Block Build(ExBlockDef def, DefinitionCodes.Registered variant) {
    if (_classes == null)
      throw new InvalidOperationException(
        "DefineBlock builds through the class registry; call RegisterClasses first."
      );

    var code = new AssetLocation(variant.Code);
    var variants = Variants(variant);

    var json = (JObject)def.ToJson().DeepClone();
    json.Remove("variantgroups");
    SolveByType.Invoke(null, [json, code.Path, variants]);

    var type = new BlockType();
    JsonUtil.PopulateObject(
      type,
      json,
      JsonUtil.CreateSerializerForDomain(code.Domain)
    );
    type.Code = code;
    type.Variant = variants;

    Block block = type.CreateBlock(Api);
    block.BlockId = _nextDefinedId++;
    Register(block);
    return block;
  }

  // Resolves the block's drops against this world's registries and runs its OnLoaded.
  private void Finish(Block block) {
    foreach (BlockDropItemStack drop in block.Drops ?? [])
      drop.Resolve(World, "DefineBlock", block.Code);
    // The engine assigns the api when it registers the block; OnLoaded does not.
    ReflectionHelpers.SetField(block, "api", Api);
    GameStatics.Load(block, Api);
    if (BlockLayouts.FailureOf(block) is { } failure)
      throw failure;
  }

  private static bool IsRegistrable(Type type) =>
    typeof(Block).IsAssignableFrom(type)
    || typeof(BlockEntity).IsAssignableFrom(type)
    || typeof(BlockBehavior).IsAssignableFrom(type)
    || typeof(BlockEntityBehavior).IsAssignableFrom(type)
    || typeof(Item).IsAssignableFrom(type)
    || typeof(CollectibleBehavior).IsAssignableFrom(type);

  /// <summary>Vanilla's per-variant resolver of <c>*ByType</c> keys and <c>{group}</c>
  /// placeholders, the one the object loader runs on every variant.</summary>
  internal static readonly MethodInfo SolveByType =
    typeof(RegistryObjectType).GetMethod(
      "solveByType",
      BindingFlags.Static | BindingFlags.NonPublic
    )
    ?? throw new InvalidOperationException(
      "VSEssentials declares no RegistryObjectType.solveByType."
    );

  /// <summary>The real class registry, created and wired into <see cref="Api"/> on first use.</summary>
  private ClassRegistry Classes() {
    if (_classes != null)
      return _classes;
    _classes = new ClassRegistry();
    IClassRegistryAPI registry = BehaviorFactoryCallHandler.Over(
      this,
      new ClassRegistryAPI(World, _classes),
      _behaviorFactories
    );
    Api.ClassRegistry.Returns(registry);
    ((ICoreAPI)Api).ClassRegistry.Returns(registry);
    World.ClassRegistry.Returns(registry);
    return _classes;
  }

  /// <summary>Logs a Warning when <paramref name="block"/> names an <c>EntityClass</c> and
  /// <paramref name="be"/>'s type is registered under another; silent without a class registry,
  /// without an <c>EntityClass</c>, or for a type the registry does not hold.</summary>
  private void WarnOnEntityClassMismatch(Block block, BlockEntity be) {
    if (_classes == null || block.EntityClass == null)
      return;
    string? registered = Api.ClassRegistry.GetBlockEntityClass(be.GetType());
    if (registered == null || registered == block.EntityClass)
      return;
    Log.Warning(
      $"{block.Code} names entity class '{block.EntityClass}', but the {be.GetType().Name} placed on it is registered as '{registered}'."
    );
  }

  /// <summary>A block entity of <paramref name="classname"/> with the behaviours
  /// <paramref name="block"/> declares, from the real class registry; null when none is set or it
  /// holds no such class.</summary>
  private BlockEntity? CreateRegisteredBlockEntity(
    string classname,
    Block block
  ) {
    if (_classes == null || Api.ClassRegistry.GetBlockEntity(classname) == null)
      return null;
    BlockEntity be = Api.ClassRegistry.CreateBlockEntity(classname);
    be.CreateBehaviors(block, World);
    return be;
  }
}
