using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using ExpandedLib.Catalogues;
using ExpandedLib.Config;
using ExpandedLib.Definitions;
using ExpandedLib.Industry;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Registries;
using ExpandedLib.Testing;
using NSubstitute;
using Vintagestory.API.Common;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>A world starting to load empties every process-wide registry of exlib and
/// exlib.industry the previous world filled: on the server always, on a client only when it joins a
/// remote server.</summary>
[Collection("WorldState")]
public class ExWorldStateTests {
  // Keyed by the static root's full name; each value is why the root is a cache.
  private static readonly Dictionary<string, string> Caches = new() {
    ["ExpandedLib.Helpers.ItemViewsPass.GameClips"] =
      "the game's own clip names, constants of the game that no world changes",
    ["ExpandedLib.Helpers.ItemViewsPass.Originals"] = WeakByWorld,
    ["ExpandedLib.Structures.FreeCellCollisionPatch._owner"] = Scratch,
    ["ExpandedLib.Structures.FreeCellCollisionPatch._found"] = Scratch,
    ["ExpandedLib.Structures.FreeCellRayPatch._box"] = Scratch,
    ["ExpandedLib.Structures.FreeCellRayPatch._hit"] = Scratch,
    ["ExpandedLib.Structures.FreeCellRayPatch._owner"] = Scratch,
    ["ExpandedLib.Structures.FreeCellRayPatch._piece"] = Scratch,
    ["ExpandedLib.Structures.CellSplitBlocks.Judged"] = WeakByWorld,
    ["ExpandedLib.Structures.CellSplitBlocks.Ids"] = WeakByWorld,
    ["ExpandedLib.Structures.BlockLayouts.Read"] = WeakByWorld,
    ["ExpandedLib.Structures.StructureFillers.Parsed"] = WeakByWorld,
    ["ExpandedLib.Structures.LayoutTexts.<Fallback>k__BackingField"] =
      "the harness's own reader of the repository's files, set once per process",
    ["ExpandedLib.Rendering.ShapeSurfaces.<Fallback>k__BackingField"] =
      "the harness's own reader of the repository's files, set once per process",
    ["ExpandedLib.Blocks.ConstructedAnimator.Drawn"] = WeakByWorld,
    ["ExpandedLib.Industry.Casting.FillingShapes.<Fallback>k__BackingField"] =
      "the harness's own reader of the repository's files, set once per process",
    [
      "ExpandedLib.Industry.Casting.FillingSurfaces.Context.<Values>k__BackingField"
    ] = SurfaceNames,
    [
      "ExpandedLib.Industry.Casting.FillingSurfaces.Context.<Regions>k__BackingField"
    ] = SurfaceNames,
    [
      "ExpandedLib.Industry.Casting.FillingSurfaces.Context.<Elements>k__BackingField"
    ] = SurfaceNames,
    ["ExpandedLib.Industry.Casting.FillingSurfaces._file"] =
      "a lazy read of the surfaces file, replaced whole by ResetForWorld at every load start",
    ["ExpandedLib.DevTools.RecorderLoad.lightChanges"] =
      "a count since the process started, read by difference",
    ["ExpandedLib.DevTools.RecorderLoad.lightBy"] =
      "light changes by caller, counted only while a recording runs and emptied by every recording's start",
    ["ExpandedLib.Blocks.PlacedDescriptionPatch._domains"] =
      "the domains of the mods that depend on exlib, replaced whole at every AssetsFinalize",
    ["ExpandedLib.DevTools.RecorderLoad.Keying"] =
      "set while a client recording runs and cleared when it is disposed",
    ["ExpandedLib.Definitions.ExReleases._override"] =
      "the harness's ship-all override, set once by the testing module initializer",
    ["ExpandedLib.Definitions.ExReleases._declared"] = ReleaseDeclarations,
    ["ExpandedLib.Definitions.ExReleases._pages"] = ReleaseDeclarations,
    ["ExpandedLib.Definitions.ExReleases._assets"] = ReleaseDeclarations,
    ["ExpandedLib.Definitions.ExReleases._logged"] =
      "the messages already logged, so a bad declaration is reported once per process",
    ["ExpandedLib.Definitions.ExReleases._env"] =
      "EXLIB_RELEASE, read once per process",
    ["ExpandedLib.Definitions.ExDefinitions._view"] =
      "the shipped split, rebuilt whenever ExReleases.Version moves, which every Register, Release and Clear does",
    ["ExpandedLib.Definitions.ExDefinitions._viewVersion"] =
      "the version _view was built at, compared before every use",
    ["ExpandedLib.Catalogues.CraftSequenceLoader._instance._skipped"] =
      "zeroed by every Load before it counts",
    ["ExpandedLib.Blocks.PaidTextures.None.<Drawn>k__BackingField"] =
      "the empty drawn set of no paid variant, shared and never written",
    ["ExpandedLib.Blocks.PersistScan._cache"] =
      "per-type binders, a pure function of the loaded types",
    ["ExpandedLib.Assembling.HandAssemblyServer._keepRecords"] =
      "a thread's flag set for one SetBlock of a creative take-off and cleared in its finally",
    ["ExpandedLib.Catalogues.BayOccupancyLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.BayOccupancyLoader.ItemKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftStepsWork.WorkKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.JobRegistry.<Shared>k__BackingField._resolved"] =
      "each world's resolved job stacks, weakly keyed by the world and emptied whenever the jobs change",
    ["ExpandedLib.Catalogues.JobRegistry.<Shared>k__BackingField._schemas"] =
      "the work schemas, the library's own defined at construction and kept for the process",
    ["ExpandedLib.Catalogues.CraftStepsWork.StepKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.ProcessJobLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.ProcessJobLoader.JobKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Casting.CastingStationLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Casting.CastingStationLoader.StationKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Casting.CastingStationLoader.SandKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Casting.MoldFitLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Metals.GradeLadderLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Metals.GradeLadderLoader.StepKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Forming.StockFormLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Forming.StockFormLoader.FormKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Forming.StockFormLoader.FeedstockKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Machining.CuttingMaterialLoader.RootKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.CuttingMaterialLoader.MaterialKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.CuttingMaterialLoader.MotionKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachineKindLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachineKindLoader.KindKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachineKindLoader.AnchorKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachineKindLoader.StepKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachineKindLoader.EnvelopeKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachineKindLoader.SpindleKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachiningJobLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachiningJobLoader.JobKeys"] = SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachiningJobLoader.ByproductKeys"] =
      SchemaKeys,
    ["ExpandedLib.Industry.Machining.MachiningJobLoader.HandKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftSequenceLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftSequenceLoader.SequenceKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftSequenceLoader.StepKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftSequenceLoader.ByproductKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftSequenceLoader.ToolKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.CraftSequenceLoader.PlaceKeys"] = SchemaKeys,
    ["ExpandedLib.Machines.CraftSequenceGate._machine"] =
      "the machine a station's match is marked with, set and restored around that match",
    ["ExpandedLib.Machines.CraftSequenceGate._diagram"] =
      "the diagram a station's match is marked with, set and restored around that match",
    ["ExpandedLib.Config.ExConfigChanges.Changed"] =
      "the handlers of the recordings running, each removed when its session is disposed",
    ["ExpandedLib.DevTools.RecorderClientSettings.Table"] =
      "the settings keys a recording reads, constant",
    ["ExpandedLib.Catalogues.ProcessRouteLoader.RootKeys"] = SchemaKeys,
    ["ExpandedLib.Catalogues.ProcessRouteLoader.StageKeys"] = SchemaKeys,
    ["ExpandedLib.Definitions.KnownRootKeys.<Block>k__BackingField"] =
      "the root keys the game's block loader reads, constant",
    ["ExpandedLib.Definitions.KnownRootKeys.<Item>k__BackingField"] =
      "the root keys the game's item loader reads, constant",
    ["ExpandedLib.Config.ExConfigDocument._byApi"] = WeakByWorld,
    ["ExpandedLib.Checks.AssetCheckSource.HeldAtLoad"] = WeakByWorld,
    ["ExpandedLib.Blocks.ConstructionHints.Worlds"] = WeakByWorld,
    ["ExpandedLib.Blocks.ConstructionHints.ToolWorlds"] = WeakByWorld,
    ["ExpandedLib.Helpers.HandbookSections.TextPageTitles"] = WeakByWorld,
    ["ExpandedLib.Helpers.HandbookSections.MpLinks"] =
      "hook delegate set once by a module initializer, a pure function of the loaded types",
    ["ExpandedLib.Helpers.HandbookStructures.Structures"] = WeakByWorld,
    ["ExpandedLib.Industry.MechanicalPower.MpHandbookRoles.Roles"] =
      WeakByWorld,
    ["ExpandedLib.Blocks.BlockControls.Tables"] = WeakByWorld,
    ["ExpandedLib.Machines.CraftSequenceGate.Registered"] = WeakByWorld,
    ["ExpandedLib.DevTools.RecordingProviders.Tables"] = WeakByWorld,
    ["ExpandedLib.Recording.PlacingProjections.Tables"] = WeakByWorld,
    ["ExpandedLib.DevTools.RecorderTreeDiff.ClockLeaves"] =
      "the clock leaf names a recording diff skips, constants no world changes",
    ["ExpandedLib.DevTools.RecorderMotion.Readers"] =
      "how to read the animation util of a block entity type, a pure function of the type",
    ["ExpandedLib.DevTools.RecorderCrash.threadCaught"] =
      "per thread, set by a thread crash line and cleared by that thread's next log call",
    ["ExpandedLib.DevTools.PlayRecorderModSystem.<Allowed>k__BackingField"] =
      "set by ExpandedLibModSystem.Start on every load, before any command runs, to read the config value",
    ["ExpandedLib.Blocks.ControlBoxes.Tables"] = WeakByWorld,
    ["ExpandedLib.Blocks.ControlPress.Presses"] = WeakByWorld,
    ["ExpandedLib.Blocks.ControlBoxes.Principals"] = WeakByWorld,
    ["ExpandedLib.Registries.EntityRegistry._bareKeysIssued"] = WeakByWorld,
    ["ExpandedLib.Registries.EntityRegistry._domainByAssembly"] =
      "each registered assembly's modid, the same in every world it loads in",
    ["ExpandedLib.Structures.JsonMultiblockLayout._resolved"] = WeakByWorld,
    ["ExpandedLib.Industry.Molten.MoltenBurn.LastHit"] = WeakByWorld,
    ["ExpandedLib.Industry.Molten.MoltenSurfaceRenderer.Joined"] = WeakByWorld,
    ["ExpandedLib.WorldGen.SeamDepositGenerator.ProvinceMaps"] = WeakByWorld,
    ["ExpandedLib.Structures.BlockBehaviorMultiblockStructure.ShownPart"] =
      "the client's one shown part outline, cleared when its part finishes, unloads or goes",
    ["ExpandedLib.Structures.CellRole._single"] = TypeInitializers,
    ["ExpandedLib.Structures.CellRole._owners"] = TypeInitializers,
    ["ExpandedLib.Helpers.ExHighlightSlots._slots"] = TypeInitializers,
    ["ExpandedLib.Helpers.ExMeasure._conversions"] =
      "unit conversions rebuilt whenever the language's unit symbols change",
    ["ExpandedLib.Registries.ExModules._all"] = LoadedAssemblies,
    ["ExpandedLib.Registries.ExModules._entryPointErrors"] = LoadedAssemblies,
    ["ExpandedLib.Registries.ExHarmony.AppliedCategories"] = LivePatches,
    ["ExpandedLib.Registries.ExHarmony.UncategorizedPatched"] = LivePatches,
    ["ExpandedLib.Registries.IncompatibleMods.Known"] =
      "the known clashing mods, constant",
    ["ExpandedLib.Structures.MultiblockCellRoles.None"] = EmptySentinel,
    ["ExpandedLib.Structures.MultiblockCellRoles.NoCells"] = EmptySentinel,
    ["ExpandedLib.Structures.MultiblockConnectors.None"] = EmptySentinel,
    ["ExpandedLib.Structures.MultiblockFacings.None"] = EmptySentinel,
    ["ExpandedLib.Structures.MultiblockFreeTurns.None"] = EmptySentinel,
    ["ExpandedLib.Helpers.ExOrientations.Face"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.FaceAll"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.Axis"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.AxisFlat"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.DirectedAxisFlat"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.DirectedAxis"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.PipeBend"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.CanalBend"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.PipeTee"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.CanalTee"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.PipeCorner"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.PipeCross"] = Orientations,
    ["ExpandedLib.Helpers.ExOrientations.CanalCross"] = Orientations,
    ["ExpandedLib.Industry.Helpers.ExSounds.ClipLengths"] =
      "the length of each shipped sound clip, constant",
    ["ExpandedLib.Industry.Metals.MetalFamilyEmitter.Builders"] = Emitters,
    ["ExpandedLib.Industry.Metals.MetalToolEmitter.Presets"] = Emitters,
    ["ExpandedLib.Industry.Metals.MetalToolEmitter.ToolTemplates"] = Emitters,
    ["ExpandedLib.Helpers.ExHighlightSlots._next"] = TypeInitializers,
    ["ExpandedLib.Registries.ExModules._lastAssemblyCount"] = LoadedAssemblies,
    ["ExpandedLib.Helpers.ExMeasure._conversionSig"] =
      "the unit symbols the conversions were built for",
    ["ExpandedLib.Helpers.ExMeasure._metricRegex"] =
      "built from the language's unit symbols with the conversions",
    ["ExpandedLib.Helpers.ExMeasure.<System>k__BackingField"] =
      PlayerPreference,
    ["ExpandedLib.Industry.Helpers.ExSounds._machineVolume"] = PlayerPreference,
    ["ExpandedLib.Industry.Helpers.ExSounds.Loaded"] =
      "weak references to the client's loaded loops; each leaves on its own Dispose",
    ["ExpandedLib.Structures.StructureFillers.<FillerCode>k__BackingField"] =
      "the one filler block exlib's Start names, the same in every world",
    ["ExpandedLib.FastForwarding.FastForward._replaying"] = FrameState,
    ["ExpandedLib.FastForwarding.FastForward._cursorHours"] = FrameState,
    ["ExpandedLib.FastForwarding.FastForward._driver"] = FrameState,
    ["ExpandedLib.FastForwarding.FastForward._member"] = FrameState,
    [
      "ExpandedLib.Industry.Machining.CuttingMaterialRegistry.<Shared>k__BackingField._handPower"
    ] =
      "the declared hand power, set back to null by the Clear that ResetForWorld runs at every load",
    ["ExpandedLib.Catalogues.ProcessText.<Shared>k__BackingField._world"] =
      "the world the edges are read from, set back to null by the Clear that ResetForWorld runs at every load",
    ["ExpandedLib.ExlibValues._store._api"] =
      "the api the config is saved through, replaced by every world's Start",
    ["ExpandedLib.ExlibValues._store.<Config>k__BackingField"] =
      "the config values, loaded again from the world's file by every Start",
    ["ExpandedLib.ExlibValues._store._record"] =
      "the recorded defaults, read again from the world's file by every Start",
    ["ExpandedLib.ExlibValues._store._stored"] =
      "the section as read, replaced by every Start",
    ["ExpandedLib.Industry.IndustryValues._store._api"] =
      "the api the config is saved through, replaced by every world's Start",
    ["ExpandedLib.Industry.IndustryValues._store.<Config>k__BackingField"] =
      "the config values, loaded again from the world's file by every Start",
    ["ExpandedLib.Industry.IndustryValues._store._record"] =
      "the recorded defaults, read again from the world's file by every Start",
    ["ExpandedLib.Industry.IndustryValues._store._stored"] =
      "the section as read, replaced by every Start",
  };

  private const string FrameState =
    "thread-static state of the replay step running on the thread, set and restored around the step";
  private const string Scratch =
    "a thread's scratch object, overwritten before each read";
  private const string SchemaKeys = "the catalogue schema's key set, constant";
  private const string SurfaceNames =
    "the names a filling's surfaces file may use, constant";
  private const string ReleaseDeclarations =
    "a mod's declared releases and marked files, written by its startup code and kept for the process, replaced per domain and release";
  private const string WeakByWorld =
    "weak table keyed by a world's own object; the next world brings new keys";
  private const string TypeInitializers =
    "filled once per process by type initializers";
  private const string LoadedAssemblies =
    "rescanned from the loaded assemblies whenever their count changes";
  private const string LivePatches =
    "mirrors the live Harmony patches; emptied with them by the UnpatchAll that releases the last hold";
  private const string EmptySentinel = "an empty sentinel nothing writes";
  private const string Orientations = "a constant orientation scheme";
  private const string Emitters = "the emitters' constant templates";
  private const string PlayerPreference =
    "the local player's display preference, read from the client's preferences file, not the world";

  private static Assembly[] Assemblies =>
    [typeof(ExWorldState).Assembly, typeof(IndustryModule).Assembly];

  private static ExModuleModSystem Driver(TestWorld world) {
    var system = new ExModuleModSystem();
    ReflectionHelpers.SetProperty(
      system,
      nameof(ModSystem.Mod),
      world.Mods.GetMod("exlib")!
    );
    return system;
  }

  [Fact]
  public void A_server_load_start_empties_every_static_collection_that_is_not_a_cache() {
    var filled = new List<StaticCells.Fill>();
    var unfillable = new List<string>();
    try {
      foreach ((string root, FieldInfo field) in StaticCells.Roots(Assemblies))
        if (!Caches.ContainsKey(root))
          StaticCells.FillRoot(
            root,
            field,
            Caches.ContainsKey,
            filled,
            unfillable
          );
      Assert.True(unfillable.Count == 0, string.Join("\n", unfillable));
      Assert.Contains(
        filled,
        f => f.Path.StartsWith("ExpandedLib.Definitions.ExDefinitions._blocks")
      );
      Assert.True(
        filled.Count >= 40,
        $"only {filled.Count} collections filled"
      );

      var world = new TestWorld();
      Driver(world).StartPre(world.Api);

      string[] survivors =
      [
        .. filled.Where(f => f.Survives()).Select(f => f.Path),
      ];
      Assert.True(
        survivors.Length == 0,
        "Survives a load start - reset it where it is owned (ExWorldState, IndustryModule.StartPre) "
          + "or list it as a cache with its reason:\n"
          + string.Join("\n", survivors)
      );
    } finally {
      var reset = new TestWorld();
      Driver(reset).StartPre(reset.Api);
    }
  }

  // Fails when a settable static's reset goes: recovery fallback, mold gate, sound channel, filler
  // latch, preferences api, injection flag, temperature formatter.
  [Fact]
  public void A_server_load_start_returns_every_settable_static_value_it_holds() {
    var planted = new List<StaticCells.Fill>();
    var unplantable = new List<string>();
    try {
      foreach ((string root, FieldInfo field) in StaticCells.Roots(Assemblies))
        if (!Caches.ContainsKey(root))
          StaticCells.PlantValue(root, field, planted, unplantable);
      Assert.Empty(unplantable);
      Assert.Contains(
        planted,
        f =>
          f.Path
          == "ExpandedLib.Industry.Metals.MetalRegistry.<DefaultRecoveryFallback>k__BackingField"
      );

      var world = new TestWorld();
      Driver(world).StartPre(world.Api);

      string[] survivors =
      [
        .. planted.Where(f => f.Survives()).Select(f => f.Path),
      ];
      Assert.True(
        survivors.Length == 0,
        "Survives a load start - reset it where it is owned (ExWorldState, IndustryModule.StartPre) "
          + "or list it as a cache with its reason:\n"
          + string.Join("\n", survivors)
      );
    } finally {
      var reset = new TestWorld();
      Driver(reset).StartPre(reset.Api);
    }
  }

  // Fails when ProcessText.Clear keeps the world (mutant: no _world = null), so a source added before the next
  // Build reads its edges from the previous world.
  [Fact]
  public void A_server_load_start_drops_the_world_the_process_text_reads() {
    ProcessText.Shared.Build(new TestWorld().Api.World);
    var world = new TestWorld();
    Driver(world).StartPre(world.Api);
    var source = Substitute.For<IProcessTextSource>();
    source.Id.Returns("worldstatetest:source");
    try {
      ProcessText.Shared.Register(source);

      Assert.Empty(ProcessText.Shared.Edges);

      source.DidNotReceiveWithAnyArgs().Edges(default!);
    } finally {
      ProcessText.ResetForWorld();
    }
  }

  // Fails when the liquid reset stops seeding the built-in media, or keeps a registered one.
  [Fact]
  public void A_server_load_start_leaves_exactly_the_four_built_in_liquids() {
    ExLiquids.Register(new LiquidDef { Code = "worldstatetest-brine" });

    var world = new TestWorld();
    Driver(world).StartPre(world.Api);

    Assert.Equal(
      ["Air", "Exhaust", "Steam", "Water"],
      ExLiquids.All.Select(d => d.Code).Order()
    );
  }

  [Fact]
  public void Every_listed_cache_names_a_static_that_exists() {
    Assert.Empty(Caches.Keys.Where(k => !StaticCells.Names(k)));
  }

  // Fails when the walk stops naming a settable field of an object a static readonly root holds.
  [Fact]
  public void A_settable_field_inside_a_static_holder_is_named_unless_listed() {
    (string root, FieldInfo field) = StaticCells
      .Roots(Assemblies)
      .Single(r => r.Root == "ExpandedLib.ExlibValues._store");
    var unfillable = new List<string>();

    StaticCells.FillRoot(root, field, _ => false, [], unfillable);

    Assert.Contains(
      "ExpandedLib.ExlibValues._store._api (settable field inside a static holder)",
      unfillable
    );
  }

  [Fact]
  public void A_singleplayer_client_start_leaves_the_servers_state_whole() {
    var world = new TestWorld();
    world.ClientApi.IsSinglePlayer.Returns(true);
    ((ICoreAPI)world.ClientApi).ModLoader.Returns(world.Mods);
    RegisterServerState();

    Driver(world).StartPre(world.ClientApi);

    Assert.Contains(ExDefinitions.Blocks, d => d.Code == "worldstate");
    Assert.True(MetalRegistry.TryGet("worldstatetest:molten", out _));
  }

  [Fact]
  public void A_start_loads_the_industry_tunables() {
    var world = new TestWorld();

    Driver(world).StartPre(world.Api);

    Assert.True(ExConfigProfiles.TryGet("exlib.industry", out _));
  }

  [Fact]
  public void A_remote_client_start_resets_it() {
    var world = new TestWorld();
    world.ClientApi.IsSinglePlayer.Returns(false);
    ((ICoreAPI)world.ClientApi).ModLoader.Returns(world.Mods);
    RegisterServerState();

    Driver(world).StartPre(world.ClientApi);

    Assert.DoesNotContain(ExDefinitions.Blocks, d => d.Code == "worldstate");
    Assert.False(MetalRegistry.TryGet("worldstatetest:molten", out _));
  }

  private static void RegisterServerState() {
    ExDefinitions.RegisterBlock(
      ExBlockDef.Create("worldstatetest", "worldstate")
    );
    MetalRegistry.Register(
      new MetalDef { Code = "worldstate", MoltenItem = "worldstatetest:molten" }
    );
    Assert.Contains(ExDefinitions.Blocks, d => d.Code == "worldstate");
    Assert.True(MetalRegistry.TryGet("worldstatetest:molten", out _));
  }
}

/// <summary>Walks the static fields of an assembly set down to every collection they hold, and plants
/// a recognisable entry in each.</summary>
/// <remarks>A root is every non-constant static field of a type the compiler did not generate. From
/// a root the walk descends through objects of the walked assemblies' own types into their instance
/// fields; a collection ends the walk. A <c>static readonly</c> array is fixed at type
/// initialisation and not a root; an array inside an object is not walked.</remarks>
internal static class StaticCells {
  /// <summary>One planted entry: the path of the collection it went into, and whether that path
  /// still holds it.</summary>
  internal sealed record Fill(string Path, Func<bool> Survives);

  internal static IEnumerable<(string Root, FieldInfo Field)> Roots(
    IEnumerable<Assembly> assemblies
  ) {
    foreach (Assembly asm in assemblies)
      foreach (Type type in asm.GetTypes())
        if (!IsGenerated(type))
          foreach (
            FieldInfo field in type.GetFields(
              BindingFlags.Static
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly
            )
          )
            if (
              !field.IsLiteral && !(field.IsInitOnly && field.FieldType.IsArray)
            )
              yield return ($"{type.FullName}.{field.Name}", field);
  }

  /// <summary>Plants in every collection <paramref name="root"/> reaches, and names in
  /// <paramref name="unfillable"/> each collection it cannot plant in and each settable
  /// non-collection field of an object it walks through. A path <paramref name="listed"/> answers
  /// true for is neither named nor walked.</summary>
  internal static void FillRoot(
    string root,
    FieldInfo field,
    System.Func<string, bool> listed,
    List<Fill> filled,
    List<string> unfillable
  ) {
    if (field.DeclaringType!.ContainsGenericParameters) {
      if (IsCollectionType(field.FieldType))
        unfillable.Add(root + " (static of an open generic type)");
      return;
    }
    object? value = field.GetValue(null);
    if (field.FieldType.IsArray) {
      Type element = field.FieldType.GetElementType()!;
      Array planted = Array.CreateInstance(element, 1);
      object marker = Placeholder(element);
      planted.SetValue(marker, 0);
      field.SetValue(null, planted);
      filled.Add(
        new Fill(
          root,
          () =>
            field.GetValue(null) is Array now && Array.IndexOf(now, marker) >= 0
        )
      );
      return;
    }
    if (value == null && IsCollectionType(field.FieldType)) {
      unfillable.Add(root + " (null collection field)");
      return;
    }

    Walk(
      value,
      root,
      0,
      new(ReferenceEqualityComparer.Instance),
      listed,
      filled,
      unfillable
    );
  }

  private static void Walk(
    object? value,
    string path,
    int depth,
    HashSet<object> seen,
    System.Func<string, bool> listed,
    List<Fill> filled,
    List<string> unfillable
  ) {
    if (value == null || depth > 4)
      return;
    Type type = value.GetType();
    if (type.IsPrimitive || type.IsEnum || value is string or Delegate or Array)
      return;
    if (!type.IsValueType && !seen.Add(value))
      return;
    if (IsCollectionType(type)) {
      Fill? fill = Plant(value, path);
      if (fill == null)
        unfillable.Add($"{path} ({type.Name})");
      else
        filled.Add(fill);
      return;
    }
    if (!IsWalked(type)) {
      if (type.IsGenericType && !type.IsValueType)
        unfillable.Add(
          $"{path} ({type.Name}, a wrapper the walk cannot plant in)"
        );
      return;
    }
    for (Type? t = type; t != null && IsWalked(t); t = t.BaseType)
      foreach (
        FieldInfo f in t.GetFields(
          BindingFlags.Instance
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly
        )
      ) {
        string at = $"{path}.{f.Name}";
        if (listed(at))
          continue;
        object? inner = f.GetValue(value);
        if (
          !f.IsInitOnly
          && !IsCollectionType(f.FieldType)
          && !(inner != null && IsCollectionType(inner.GetType()))
        )
          unfillable.Add($"{at} (settable field inside a static holder)");
        Walk(inner, at, depth + 1, seen, listed, filled, unfillable);
      }
  }

  /// <summary>Plants a sentinel in a settable static root that holds no collection: a value type set
  /// to another value, a string, delegate or object set to a new instance. Collection roots, and
  /// readonly or open-generic roots, are left to <see cref="FillRoot"/>.</summary>
  internal static void PlantValue(
    string root,
    FieldInfo field,
    List<Fill> planted,
    List<string> unplantable
  ) {
    if (
      field.IsInitOnly
      || field.DeclaringType!.ContainsGenericParameters
      || field.FieldType.IsArray
      || IsCollectionType(field.FieldType)
    )
      return;
    Type type = field.FieldType;
    object? sentinel;
    if (type == typeof(bool))
      sentinel = !(bool)field.GetValue(null)!;
    else if (type.IsEnum) {
      Array values = Enum.GetValues(type);
      object now = field.GetValue(null)!;
      sentinel = values.Cast<object>().FirstOrDefault(v => !v.Equals(now));
    } else if (type.IsPrimitive)
      sentinel = Convert.ChangeType(
        Convert.ToDouble(field.GetValue(null)) + 7,
        type
      );
    else if (type.IsValueType)
      sentinel = null;
    else
      sentinel = Placeholder(type);
    if (sentinel == null) {
      unplantable.Add($"{root} ({type.Name})");
      return;
    }
    field.SetValue(null, sentinel);
    planted.Add(
      new Fill(
        root,
        () =>
          type.IsValueType
            ? sentinel.Equals(field.GetValue(null))
            : ReferenceEquals(sentinel, field.GetValue(null))
      )
    );
  }

  // The returned check reads the collection again through its path: a registry replaced by a new
  // object reads as emptied.
  private static Fill? Plant(object collection, string path) {
    Type type = collection.GetType();
    if (collection is IDictionary dict) {
      Type[] kv = GenericArgs(type, typeof(IDictionary<,>));
      object key = Placeholder(kv[0]);
      dict[key] = Placeholder(kv[1]);
      return new Fill(
        path,
        () => Resolve(path) is IDictionary now && now.Contains(key)
      );
    }
    Type[]? element = GenericArgsOrNull(type, typeof(ICollection<>));
    MethodInfo? add = type.GetMethod("Add", element ?? Type.EmptyTypes);
    MethodInfo? contains = type.GetMethod(
      "Contains",
      element ?? Type.EmptyTypes
    );
    if (element == null || add == null || contains == null)
      return null;
    object item = Placeholder(element[0]);
    add.Invoke(collection, [item]);
    return new Fill(
      path,
      () =>
        Resolve(path) is { } now
        && now.GetType().GetMethod("Contains", element) is { } has
        && (bool)has.Invoke(now, [item])!
    );
  }

  /// <summary>Whether <paramref name="path"/> is a static root, or a root followed by instance field
  /// names each declared on the type of the field before it.</summary>
  internal static bool Names(string path) {
    foreach ((string root, FieldInfo field) in Roots([AssemblyOf(path)])) {
      if (path == root)
        return true;
      if (!path.StartsWith(root + "."))
        continue;
      Type type = field.FieldType;
      foreach (string name in path[(root.Length + 1)..].Split('.')) {
        FieldInfo? next = null;
        for (Type? t = type; t != null && next == null; t = t.BaseType)
          next = t.GetField(
            name,
            BindingFlags.Instance
              | BindingFlags.Public
              | BindingFlags.NonPublic
              | BindingFlags.DeclaredOnly
          );
        if (next == null)
          return false;
        type = next.FieldType;
      }
      return true;
    }
    return false;
  }

  // A path is a static root's full name followed by instance field names; null once a step is null.
  private static object? Resolve(string path) {
    foreach ((string root, FieldInfo field) in Roots([AssemblyOf(path)]))
      if (path == root || path.StartsWith(root + ".")) {
        object? value = field.GetValue(null);
        foreach (
          string name in path[root.Length..]
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
        ) {
          if (value == null)
            return null;
          FieldInfo? next = null;
          for (
            Type? t = value.GetType();
            t != null && next == null;
            t = t.BaseType
          )
            next = t.GetField(
              name,
              BindingFlags.Instance
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly
            );
          value = next?.GetValue(value);
        }
        return value;
      }
    return null;
  }

  private static Assembly AssemblyOf(string path) =>
    path.StartsWith("ExpandedLib.Industry.")
      ? typeof(IndustryModule).Assembly
      : typeof(ExWorldState).Assembly;

  private static bool IsWalked(Type type) =>
    type.Assembly == typeof(ExWorldState).Assembly
    || type.Assembly == typeof(IndustryModule).Assembly;

  private static bool IsGenerated(Type type) =>
    type.Name.Contains('<')
    || type.GetCustomAttribute<CompilerGeneratedAttribute>() != null
    || (type.DeclaringType != null && IsGenerated(type.DeclaringType));

  private static bool IsCollectionType(Type type) =>
    type != typeof(string)
    && (
      typeof(IEnumerable).IsAssignableFrom(type)
      || (
        type.IsGenericType
        && type.GetGenericTypeDefinition() == typeof(ConditionalWeakTable<,>)
      )
    );

  private static Type[] GenericArgs(Type type, Type open) =>
    GenericArgsOrNull(type, open)
    ?? throw new InvalidOperationException($"{type} is not {open.Name}");

  private static Type[]? GenericArgsOrNull(Type type, Type open) =>
    type.GetInterfaces()
      .FirstOrDefault(i =>
        i.IsGenericType && i.GetGenericTypeDefinition() == open
      )
      ?.GetGenericArguments();

  private static object Placeholder(Type type) {
    if (type == typeof(string))
      return "exlib-worldstate-" + Guid.NewGuid().ToString("N");
    if (type == typeof(Type))
      return typeof(Marker);
    if (type == typeof(Assembly))
      return typeof(Marker).Assembly;
    if (type == typeof(object))
      return new Marker();
    if (type.IsArray)
      return Array.CreateInstance(type.GetElementType()!, 0);
    if (typeof(Delegate).IsAssignableFrom(type)) {
      MethodInfo invoke = type.GetMethod("Invoke")!;
      return Expression
        .Lambda(
          type,
          invoke.ReturnType == typeof(void)
            ? Expression.Empty()
            : Expression.Default(invoke.ReturnType),
          invoke
            .GetParameters()
            .Select(p => Expression.Parameter(p.ParameterType))
        )
        .Compile();
    }
    if (type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple`"))
      return Activator.CreateInstance(
        type,
        [.. type.GetGenericArguments().Select(Placeholder)]
      )!;
    if (type.IsValueType)
      return Activator.CreateInstance(type)!;
    if (type.IsInterface || type.IsAbstract)
      return Substitute.For([type], []);
    return
      type.GetConstructor(
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
        Type.EmptyTypes
      )
        is { } ctor
      ? ctor.Invoke([])
      : RuntimeHelpers.GetUninitializedObject(type);
  }

  private sealed class Marker;
}
