using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Definitions;

/// <summary>Process-wide registry of code-first block, item and recipe definitions, keyed by
/// asset location so a re-register replaces rather than duplicates. Emptied when a world starts
/// loading (<see cref="ExWorldState"/>).</summary>
public static class ExDefinitions {
  private static readonly ExKeyedRegistry<ExBlockDef> _blocks = new(d =>
    d.Location.ToString()
  ) {
    Quiet = true,
  };

  private static readonly ExKeyedRegistry<ExItemDef> _items = new(d =>
    d.Location.ToString()
  ) {
    Quiet = true,
  };

  private static readonly ExKeyedRegistry<ExRecipeDef> _recipes = new(d =>
    d.Location.ToString()
  ) {
    Quiet = true,
  };

  // Location -> the assembly whose provider last registered it.
  private static readonly Dictionary<string, Assembly> _blockProviders = new(
    StringComparer.Ordinal
  );
  private static readonly Dictionary<string, Assembly> _itemProviders = new(
    StringComparer.Ordinal
  );
  private static readonly Dictionary<string, Assembly> _recipeProviders = new(
    StringComparer.Ordinal
  );

  // Types, never instances: a contributor is instantiated fresh by RunContributors.
  private static readonly List<Type> _contributors = [];

  // Instances, in discovery order; each is applied once to every item def object.
  private static readonly List<IExItemDefDecorator> _decorators = [];
  private static readonly List<IExBlockDefDecorator> _blockDecorators = [];

  // The location of every block, item and recipe def actually injected, recorded by RecordInjected.
  private static readonly HashSet<string> _injected = new(
    StringComparer.Ordinal
  );

  /// <summary>Whether an injection pass has run in this process. Reset by <see cref="Clear"/>.</summary>
  internal static bool InjectionRan { get; private set; }

  /// <summary>Log sink for exlib's own definition diagnostics. Null before startup.</summary>
  public static ILogger? Logger { get; set; }

  /// <summary>Registers (or replaces) a code-first block definition.</summary>
  public static void RegisterBlock(ExBlockDef def) =>
    RegisterBlock(def, Assembly.GetCallingAssembly());

  internal static void RegisterBlock(ExBlockDef def, Assembly providerAssembly) {
    DecorateBlock(def);
    TrackProvider(_blockProviders, def.Location.ToString(), providerAssembly);
    _blocks.Register(def);
    ExReleases.Touch();
  }

  /// <summary>Registers (or replaces) a code-first item definition.</summary>
  public static void RegisterItem(ExItemDef def) =>
    RegisterItem(def, Assembly.GetCallingAssembly());

  internal static void RegisterItem(ExItemDef def, Assembly providerAssembly) {
    Decorate(def);
    TrackProvider(_itemProviders, def.Location.ToString(), providerAssembly);
    _items.Register(def);
    ExReleases.Touch();
  }

  /// <summary>Registers (or replaces) a code-first recipe file.</summary>
  public static void RegisterRecipe(ExRecipeDef def) =>
    RegisterRecipe(def, Assembly.GetCallingAssembly());

  internal static void RegisterRecipe(
    ExRecipeDef def,
    Assembly providerAssembly
  ) {
    TrackProvider(_recipeProviders, def.Location.ToString(), providerAssembly);
    _recipes.Register(def);
  }

  // Records which assembly registered `location` this time, and warns when that differs from last time.
  private static void TrackProvider(
    Dictionary<string, Assembly> providers,
    string location,
    Assembly providerAssembly
  ) {
    if (
      providers.TryGetValue(location, out Assembly? prior)
      && prior != providerAssembly
    )
      Logger?.Warning(
        "[exlib] {0} re-registered by {1} (was {2})",
        location,
        providerAssembly.GetName().Name,
        prior.GetName().Name
      );
    providers[location] = providerAssembly;
  }

  /// <summary>Every registered block definition the domain ships, which leaves out the withheld
  /// ones (<see cref="Withheld"/>).</summary>
  public static IReadOnlyCollection<ExBlockDef> Blocks => ShippedView().Blocks;

  /// <summary>Every registered item definition the domain ships, which leaves out the withheld
  /// ones (<see cref="Withheld"/>).</summary>
  public static IReadOnlyCollection<ExItemDef> Items => ShippedView().Items;

  /// <summary>Every registered block and item definition whose release its domain does not ship
  /// (<see cref="ExReleases"/>). A def with only some variants withheld is not listed; see
  /// <see cref="ExReleases.WithheldCodes"/>.</summary>
  public static IReadOnlyCollection<IExDef> Withheld => ShippedView().Withheld;

  internal sealed record ReleaseView(
    List<ExBlockDef> Blocks,
    List<ExItemDef> Items,
    List<IExDef> Withheld,
    HashSet<string> Codes,
    HashSet<string> OpenBases
  );

  private static readonly object _viewGate = new();
  private static ReleaseView? _view;
  private static int _viewVersion = -1;

  // The shipped and withheld split of every registered def, rebuilt once per ExReleases.Version.
  internal static ReleaseView ShippedView() {
    lock (_viewGate) {
      int version = ExReleases.Version;
      if (_view != null && _viewVersion == version)
        return _view;
      var view = new ReleaseView(
        [],
        [],
        [],
        new HashSet<string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal)
      );
      foreach (ExBlockDef def in _blocks.Values)
        if (
          Classify(
            def.Domain,
            def.Code,
            def.ReleaseName,
            def.VariantReleases,
            def.ExpandedCodes,
            view.Codes
          )
        ) {
          view.Withheld.Add(def);
          if (!def.ExpandedCodes().Any())
            view.OpenBases.Add(def.Domain + ":" + def.Code);
        } else
          view.Blocks.Add(def);
      foreach (ExItemDef def in _items.Values)
        if (
          Classify(
            def.Domain,
            def.Code,
            def.ReleaseName,
            def.VariantReleases,
            def.ExpandedCodes,
            view.Codes
          )
        ) {
          view.Withheld.Add(def);
          if (!def.ExpandedCodes().Any())
            view.OpenBases.Add(def.Domain + ":" + def.Code);
        } else
          view.Items.Add(def);
      _view = view;
      _viewVersion = version;
      return view;
    }
  }

  // Whether the whole def is withheld; adds every withheld code of the def to `codes`.
  private static bool Classify(
    string domain,
    string code,
    string? release,
    IReadOnlyList<ExVariantRelease> variants,
    Func<IEnumerable<string>> expanded,
    HashSet<string> codes
  ) {
    string owner = domain + ":" + code;
    if (release != null && ExReleases.IsWithheld(domain, release, owner)) {
      foreach (string c in expanded())
        codes.Add(c);
      return true;
    }
    foreach (ExVariantRelease v in variants) {
      if (!ExReleases.IsWithheld(domain, v.Release, owner))
        continue;
      foreach (string c in expanded())
        if (
          v.Wildcards.Any(w =>
            ExReleases.Matches(w, domain, c[(domain.Length + 1)..])
          )
        )
          codes.Add(c);
    }
    return false;
  }

  /// <summary>Every registered recipe file.</summary>
  public static IReadOnlyCollection<ExRecipeDef> Recipes => _recipes.Values;

  /// <summary>Every discovered <see cref="IExDefinitionContributor"/> type, in discovery order.</summary>
  public static IReadOnlyList<Type> Contributors => _contributors.AsReadOnly();

  /// <summary>Drops every registered definition and discovered contributor, and the record of the
  /// last injection. Run when a world starts loading, and by tests to isolate the registry.</summary>
  public static void Clear() {
    _blocks.Clear();
    _items.Clear();
    _recipes.Clear();
    _blockProviders.Clear();
    _itemProviders.Clear();
    _recipeProviders.Clear();
    _contributors.Clear();
    _decorators.Clear();
    _blockDecorators.Clear();
    _injected.Clear();
    InjectionRan = false;
    ClearRecipeDrops();
    ExReleases.Touch();
  }

  /// <summary>Records that injection ran and which locations it covered.</summary>
  internal static void RecordInjected(IEnumerable<AssetLocation> locations) {
    InjectionRan = true;
    foreach (AssetLocation location in locations)
      _injected.Add(location.ToString());
  }

  /// <summary>Whether <paramref name="location"/> was covered by the recorded injection pass.</summary>
  internal static bool WasInjected(AssetLocation location) =>
    _injected.Contains(location.ToString());

  /// <summary>Builds a <c>type -&gt; orientation states</c> map from a class's code-first defs.</summary>
  public static Dictionary<string, string[]> OrientationMap(
    IEnumerable<ExBlockDef> defs
  ) {
    var map = new Dictionary<string, string[]>();
    foreach (ExBlockDef d in defs) {
      string[] orientations = d.VariantStates("orientation");
      foreach (string type in d.VariantStates("type"))
        map[type] = orientations;
    }
    return map;
  }

  /// <summary>Scans <paramref name="asm"/> for <see cref="IExBlockDefProvider"/> classes and
  /// registers each one's co-located definition.</summary>
  /// <returns>How many were registered.</returns>
  public static int DiscoverAndRegister(string domain, Assembly asm) =>
    Discover<ExBlockDef>(
      domain,
      asm,
      typeof(IExBlockDefProvider),
      def => RegisterBlock(def, asm)
    );

  /// <summary>Item-side sibling of <see cref="DiscoverAndRegister"/>.</summary>
  /// <returns>How many were registered.</returns>
  public static int DiscoverAndRegisterItems(string domain, Assembly asm) =>
    Discover<ExItemDef>(
      domain,
      asm,
      typeof(IExItemDefProvider),
      def => RegisterItem(def, asm)
    );

  /// <summary>Recipe-side sibling of <see cref="DiscoverAndRegister"/>.</summary>
  /// <returns>How many were registered.</returns>
  public static int DiscoverAndRegisterRecipes(string domain, Assembly asm) =>
    Discover<ExRecipeDef>(
      domain,
      asm,
      typeof(IExRecipeDefProvider),
      def => RegisterRecipe(def, asm)
    );

  /// <summary>Scans <paramref name="asm"/> for concrete <see cref="IExDefinitionContributor"/>
  /// types with a parameterless constructor and records each once. One without a parameterless
  /// constructor is logged as a warning and skipped.</summary>
  [EditorBrowsable(EditorBrowsableState.Never)]
  public static void DiscoverContributors(Assembly asm) {
    foreach (Type type in ReflectionScan.GetCandidateTypes(asm)) {
      if (!typeof(IExDefinitionContributor).IsAssignableFrom(type))
        continue;
      if (type.GetConstructor(Type.EmptyTypes) == null) {
        Logger?.Warning(
          "[exlib] {0} implements IExDefinitionContributor but has no parameterless constructor; skipped.",
          type.FullName
        );
        continue;
      }
      if (!_contributors.Contains(type))
        _contributors.Add(type);
    }
  }

  /// <summary>Scans <paramref name="asm"/> for concrete <see cref="IExItemDefDecorator"/> and
  /// <see cref="IExBlockDefDecorator"/> types with a parameterless constructor and keeps one instance
  /// of each. A def already registered is decorated by each new decorator at once; one registered
  /// later is decorated as it registers.</summary>
  [EditorBrowsable(EditorBrowsableState.Never)]
  public static void DiscoverDecorators(Assembly asm) {
    foreach (IExItemDefDecorator decorator in DecoratorsIn(asm)) {
      if (_decorators.Exists(d => d.GetType() == decorator.GetType()))
        continue;
      _decorators.Add(decorator);
      foreach (ExItemDef def in _items.Values)
        decorator.Decorate(def);
    }
    foreach (IExBlockDefDecorator decorator in BlockDecoratorsIn(asm)) {
      if (_blockDecorators.Exists(d => d.GetType() == decorator.GetType()))
        continue;
      _blockDecorators.Add(decorator);
      foreach (ExBlockDef def in _blocks.Values)
        decorator.Decorate(def);
    }
  }

  // A fresh instance of every concrete block decorator of asm that has a parameterless constructor.
  internal static IEnumerable<IExBlockDefDecorator> BlockDecoratorsIn(
    Assembly asm
  ) {
    foreach (Type type in ReflectionScan.GetCandidateTypes(asm))
      if (
        typeof(IExBlockDefDecorator).IsAssignableFrom(type)
        && !type.IsInterface
        && !type.IsAbstract
        && type.GetConstructor(Type.EmptyTypes) != null
      )
        yield return (IExBlockDefDecorator)Activator.CreateInstance(type)!;
  }

  private static void DecorateBlock(ExBlockDef def) {
    foreach (IExBlockDefDecorator decorator in _blockDecorators)
      decorator.Decorate(def);
  }

  // A fresh instance of every concrete decorator of asm that has a parameterless constructor.
  internal static IEnumerable<IExItemDefDecorator> DecoratorsIn(Assembly asm) {
    foreach (Type type in ReflectionScan.GetCandidateTypes(asm))
      if (
        typeof(IExItemDefDecorator).IsAssignableFrom(type)
        && !type.IsInterface
        && !type.IsAbstract
        && type.GetConstructor(Type.EmptyTypes) != null
      )
        yield return (IExItemDefDecorator)Activator.CreateInstance(type)!;
  }

  // Runs every discovered decorator over def, the one point every registered item def passes.
  private static void Decorate(ExItemDef def) {
    foreach (IExItemDefDecorator decorator in _decorators)
      decorator.Decorate(def);
  }

  /// <summary>Decorates <paramref name="defs"/>' item and block defs with the registered decorators and any of
  /// <paramref name="asm"/> not yet registered, for a def set built without registering.</summary>
  internal static void DecorateCollected(IEnumerable<IExDef> defs, Assembly asm) {
    var all = new List<IExItemDefDecorator>(_decorators);
    foreach (IExItemDefDecorator extra in DecoratorsIn(asm))
      if (!all.Exists(d => d.GetType() == extra.GetType()))
        all.Add(extra);
    foreach (ExItemDef def in defs.OfType<ExItemDef>())
      foreach (IExItemDefDecorator decorator in all)
        decorator.Decorate(def);

    var allBlocks = new List<IExBlockDefDecorator>(_blockDecorators);
    foreach (IExBlockDefDecorator extra in BlockDecoratorsIn(asm))
      if (!allBlocks.Exists(d => d.GetType() == extra.GetType()))
        allBlocks.Add(extra);
    foreach (ExBlockDef def in defs.OfType<ExBlockDef>())
      foreach (IExBlockDefDecorator decorator in allBlocks)
        decorator.Decorate(def);
  }

  /// <summary>Instantiates and runs every discovered <see cref="IExDefinitionContributor"/>, in
  /// discovery order, each isolated: a throw is logged and the rest still run.</summary>
  [EditorBrowsable(EditorBrowsableState.Never)]
  public static void RunContributors(ICoreAPI api) {
    int ran = 0;
    foreach (Type type in _contributors) {
      try {
        ((IExDefinitionContributor)Activator.CreateInstance(type)!).Contribute(
          api
        );
        ran++;
      } catch (Exception e) {
        api.Logger.Error(
          "[exlib] definition contributor {0} threw; skipped.",
          type.FullName
        );
        api.Logger.Error(e);
      }
    }
    if (ran > 0)
      api.Logger.Notification(
        "[exlib] Ran {0} definition contributor(s).",
        ran
      );
  }

  // The provider interface is passed as a Type, not a type argument: it carries a `static
  // abstract` member (CS8920).
  private static int Discover<TDef>(
    string domain,
    Assembly asm,
    Type providerInterface,
    Action<TDef> register
  )
    where TDef : IExDef {
    int count = 0;
    foreach (Type type in ReflectionScan.GetCandidateTypes(asm))
      foreach (TDef def in DefinitionsOf<TDef>(type, domain, providerInterface)) {
        register(def);
        count++;
      }
    return count;
  }

  /// <summary>The code-first block defs a <paramref name="type"/> declares itself, or empty when
  /// it declares none.</summary>
  public static IEnumerable<ExBlockDef> DefinitionsOf(
    Type type,
    string domain
  ) => DefinitionsOf<ExBlockDef>(type, domain, typeof(IExBlockDefProvider));

  /// <summary>The item-side sibling of <see cref="DefinitionsOf"/> (via <see cref="IExItemDefProvider"/>).</summary>
  public static IEnumerable<ExItemDef> ItemDefinitionsOf(
    Type type,
    string domain
  ) => DefinitionsOf<ExItemDef>(type, domain, typeof(IExItemDefProvider));

  /// <summary>The recipe-side sibling of <see cref="DefinitionsOf"/> (via <see cref="IExRecipeDefProvider"/>).</summary>
  public static IEnumerable<ExRecipeDef> RecipeDefinitionsOf(
    Type type,
    string domain
  ) => DefinitionsOf<ExRecipeDef>(type, domain, typeof(IExRecipeDefProvider));

  // The defs a type declares itself via its provider interface's static `Definitions(string)` factory.
  // DeclaredOnly: a derived class must not return its base's inherited defs.
  private static IEnumerable<TDef> DefinitionsOf<TDef>(
    Type type,
    string domain,
    Type providerInterface
  ) {
    if (!providerInterface.IsAssignableFrom(type))
      return [];

    MethodInfo? define = type.GetMethod(
      "Definitions",
      BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
      binder: null,
      types: [typeof(string)],
      modifiers: null
    );
    string effective =
      type.GetCustomAttribute<ExDefDomainAttribute>()?.Domain ?? domain;
    return define?.Invoke(null, [effective]) as IEnumerable<TDef> ?? [];
  }

  /// <summary>Serializes every registered block definition to the synthetic assets the loader
  /// consumes. Side-effect-free: the caller performs the <c>AssetManager.Add</c>.</summary>
  public static IEnumerable<(
    AssetLocation location,
    IAsset asset
  )> BuildBlockAssets(IAssetOrigin origin) => BuildAssets(Blocks, origin);

  /// <summary>Item-side sibling of <see cref="BuildBlockAssets"/>: one
  /// <c>{domain}:itemtypes/{code}.json</c> synthetic asset per registered item def.</summary>
  public static IEnumerable<(
    AssetLocation location,
    IAsset asset
  )> BuildItemAssets(IAssetOrigin origin) => BuildAssets(Items, origin);

  /// <summary>Recipe-side sibling of <see cref="BuildBlockAssets"/>: one
  /// <c>{domain}:recipes/{category}/{name}.json</c> synthetic asset per registered recipe file, less
  /// the entries that name only withheld codes.</summary>
  /// <remarks>An entry whose output or any ingredient names only withheld codes
  /// (<see cref="ExReleases"/>) is left out, and a file left empty by it is not emitted. An exact code
  /// is withheld when it is in <see cref="ExReleases.WithheldCodes"/>; a wildcard or
  /// <c>{placeholder}</c> when it matches at least one registered code of its domain and every match
  /// is withheld; a wildcard's <c>allowedVariants</c> loses the values whose code is withheld. A
  /// withheld def whose variant group is sourced from a worldproperty has no known codes and owns
  /// every code equal to its own or starting with it and a hyphen, unless another def's longer code
  /// owns that code. The checks read what this build withheld and dropped until the next build or
  /// <see cref="Clear"/>.</remarks>
  public static IEnumerable<(
    AssetLocation location,
    IAsset asset
  )> BuildRecipeAssets(IAssetOrigin origin) {
    ClearRecipeDrops();
    ExRecipeDrops? drops = NewDrops();
    var built = new List<(AssetLocation location, IAsset asset)>();
    foreach (ExRecipeDef def in _recipes.Values) {
      JToken? json = def.ToJson();
      if (drops != null)
        json = drops.Filter(
          def.Domain,
          def.Category,
          def.Location.ToShortString(),
          json,
          _droppedRecipeNames
        );
      if (json == null)
        continue;
      built.Add(
        (
          def.Location,
          ExSyntheticAsset.Create(
            def.Location,
            Encoding.UTF8.GetBytes(json.ToString()),
            origin
          )
        )
      );
    }
    DroppedRecipes = drops?.Dropped ?? 0;
    _lastDrops = drops;
    return built;
  }

  private static ExRecipeDrops? _lastDrops;

  // The drop rule of the release in force over the registered defs; null when nothing is withheld.
  private static ExRecipeDrops? NewDrops() {
    ReleaseView view = ShippedView();
    return view.Codes.Count == 0 && view.OpenBases.Count == 0
      ? null
      : new ExRecipeDrops(
        view.Codes,
        view.Blocks.SelectMany(d => d.ExpandedCodes())
          .Concat(view.Items.SelectMany(d => d.ExpandedCodes())),
        view.OpenBases,
        [
          .. _blocks.Values.Select(d => d.Domain + ":" + d.Code),
          .. _items.Values.Select(d => d.Domain + ":" + d.Code),
        ]
      );
  }

  // For a side that builds no recipe assets, a server's client: its catalogue loaders drop by the
  // same rule.
  internal static void RecordDrops() => _lastDrops = NewDrops();

  // Whether the recorded release withholds one reference, narrowing `allowed` to the values left;
  // false with no record.
  internal static bool Withholds(string code, List<string>? allowed) =>
    _lastDrops?.Withholds(code, allowed) == true;

  // Forgets what the last BuildRecipeAssets dropped.
  internal static void ClearRecipeDrops() {
    _droppedRecipeNames.Clear();
    DroppedRecipes = 0;
    _lastDrops = null;
  }

  // Whether the recorded release withholds every code `code` names; false after a ship-all build.
  internal static bool NamesOnlyWithheld(string code) =>
    _lastDrops?.OnlyWithheld(code) == true;

  // Whether `code` is a withheld code, a dropped recipe id, or a code a dropped recipe names; false
  // after a ship-all build.
  internal static bool NamesWithheldContent(string code) =>
    _lastDrops is { } drops
    && (
      drops.OnlyWithheld(code)
      || drops.DroppedIds.Contains(code)
      || drops.DroppedCodes.Contains(code)
    );

  // The index `position` of a recipe among the `count` entries of `file` had before the last build
  // dropped entries; `position` when that build kept a different number of entries.
  internal static int PositionBeforeDrops(
    string file,
    int position,
    int count
  ) =>
    _lastDrops?.KeptPositions.GetValueOrDefault(file) is { } kept
    && kept.Length == count
      ? kept[position]
      : position;

  private static readonly HashSet<string> _droppedRecipeNames = new(
    StringComparer.OrdinalIgnoreCase
  );

  // The names, as written and domain-qualified, of the grid recipes the last BuildRecipeAssets left
  // out for a withheld code.
  internal static IReadOnlySet<string> DroppedRecipeNames =>
    _droppedRecipeNames;

  // How many recipe entries the last BuildRecipeAssets left out.
  internal static int DroppedRecipes { get; private set; }

  // Serializes each def to a synthetic asset at its own Location.
  private static IEnumerable<(
    AssetLocation location,
    IAsset asset
  )> BuildAssets(IEnumerable<IExDef> defs, IAssetOrigin origin) {
    foreach (IExDef def in defs) {
      // Parameterless ToString(): the Formatting overload is not exposed at runtime by the
      // game's bundled Newtonsoft build.
      byte[] bytes = Encoding.UTF8.GetBytes(def.ToJson().ToString());
      yield return (
        def.Location,
        ExSyntheticAsset.Create(def.Location, bytes, origin)
      );
    }
  }
}
