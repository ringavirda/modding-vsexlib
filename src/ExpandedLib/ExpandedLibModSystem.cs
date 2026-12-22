using System.ComponentModel;
using ExpandedLib.Catalogues;
using ExpandedLib.Helpers;
using ExpandedLib.Registries;
using ExpandedLib.Rendering;
using ExpandedLib.Structures;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace ExpandedLib;

/// <summary>
/// Entry point for the shared Expanded Lib mod (<c>exlib</c>): registers the library's own blocks,
/// block entities and behaviours, and owns the client-side display-preferences store and commands.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class ExpandedLibModSystem : ModSystem {
  // Set while this instance holds exlib's patches (the handbook unit patch and the snow patch):
  // from the end of its Start to its Dispose, or to a side start that throws.
  private Harmony? _harmony;

  // The message named at StartPre and repeated to every joining player; null when nothing clashes.
  private string? _incompatible;

  // Between the module driver's 0.03 and consumers' inherited 0.1.
  public override double ExecuteOrder() => 0.06;

  public override void StartPre(ICoreAPI api) {
    LayoutTexts.Category();
    ShapeSurfaces.Category();
    HandbookPageFiles.Category();
    _incompatible = IncompatibleMods.Message(api.ModLoader, Mod.Info.Version);
    if (_incompatible != null)
      Mod.Logger.Error(_incompatible);
  }

  public override void Start(ICoreAPI api) {
#if GAME_GE_1_22
    DevTools.PlayRecorderModSystem.Allowed = () =>
      ExlibValues.AllowPlayRecorder;
#endif

    // Registers [BlockRegister]/[BlockEntityRegister]/[BlockBehaviorRegister] classes under the exlib domain.
    EntityRegistry.RegisterAll(api, Mod, GetType().Assembly);

    // The shared filler block dependent mods' mega-blocks reserve footprint cells with.
    StructureFillers.FillerCode = new AssetLocation(
      ExlibBlocks.Structurefiller.Code
    );

    // Applied once per process whichever side starts first; each side holds it until its Dispose.
    _harmony = ExHarmony.PatchOnce(Mod, GetType().Assembly);

#if GAME_GE_1_22
    // Turns a sequenced recipe away from every grid but its machine's, on both sides.
    Machines.CraftSequenceGate.Register(api.Event);

    Bills.BillSources.RegisterCore();

    Vintagestory.ServerMods.DepositGeneratorRegistry.RegisterDepositGenerator<WorldGen.SeamDepositGenerator>(
      WorldGen.SeamDepositGenerator.Code
    );
#endif

    ProcessText.Shared.Register(new ProcessJobTextSource());
    ProcessText.Shared.Register(new ConstructionTextSource());
#if GAME_GE_1_22
    ProcessText.Shared.Register(new CraftSequenceTextSource());
    ProcessText.Shared.Register(new JobTextSource());
    ProcessText.Shared.Register(new RecipeDiagramTextSource());
#endif

    if (api is ICoreServerAPI sapi)
      NoSnowCells.Attach(sapi);
  }

  /// <summary>Reads the layout and surface files, after the asset patches (0.05) and before the object loader's
  /// blocks (0.2); a singleplayer client reads its own server's
  /// (<see cref="ExWorldState.ResetsOnLoad"/>).</summary>
  public override void AssetsLoaded(ICoreAPI api) {
    if (ExWorldState.ResetsOnLoad(api)) {
      LayoutTexts.Load(api);
      ShapeSurfaces.Load(api);
      if (api.Side == EnumAppSide.Client)
        Definitions.ExDefinitions.RecordDrops();
    }
  }

  /// <summary>Loads the shared catalogues (liquids, material roles, process routes, process jobs, craft sequences, bay
  /// occupancy) from every domain's <c>config/</c> after the asset patches; a singleplayer client reads its
  /// own server's (<see cref="ExWorldState.ResetsOnLoad"/>). A server notes the recipes its registries hold
  /// before any mod's <c>StartServerSide</c> removes one. Either side then fills the item views of dependent mods.</summary>
  public override void AssetsFinalize(ICoreAPI api) {
    Blocks.PlacedDescriptionPatch.Resolve(api.ModLoader);
    BlockLayouts.Check(api);
    ShapeSurfaces.Check(api);
    if (api.Side == EnumAppSide.Server)
      Checks.AssetCheckSource.NoteHeldRecipes(api);
    if (ExWorldState.ResetsOnLoad(api))
      LoadCatalogues(api);
#if GAME_GE_1_22
    if (api.Side == EnumAppSide.Server)
      api.Logger.Notification(
        "[exlib] {0} station recipes hidden from the handbook's Created by.",
        Machines.RecipeDiagram.HideStationRecipes(api.World)
      );
#endif
    if (ExWorldState.ResetsOnLoad(api))
      ProcessText.Shared.Build(api.World);
    ProcessTextInfo.Attach(api, ProcessText.Shared);
    Assembling.CollectibleBehaviorCapHelp.Attach(api);
    ItemViewsPass.Run(api);
  }

  private static void LoadCatalogues(ICoreAPI api) {
    LiquidCatalogueLoader.Load(api).Log(api.Logger);
    // The material-role catalogue (flux/fuel/ore/scrap/charge) and its mod-gated contributors;
    // must run once the metal and liquid registries have loaded.
    MaterialRoleLoader.Load(api).Log(api.Logger);

    // The merged process-stage catalogue, read post-patch.
    ProcessRouteLoader.Load(api).Log(api.Logger);

    // The terminal half of the same contract: every machine's job table.
    ProcessJobLoader.Load(api).Log(api.Logger);

    // The labour behind each bench recipe, by machine.
    CraftSequenceLoader.Load(api).Log(api.Logger);

    // Every machine's jobs in the shared envelope; after the sequences, which the hand-step jobs join.
    JobLoader.Load(api).Log(api.Logger);

    // What each store's items occupy; also each store's whitelist.
    BayOccupancyLoader.Load(api).Log(api.Logger);
  }

  public override void StartClientSide(ICoreClientAPI api) {
    try {
#if GAME_GE_1_22
      Recording.ExlibRecordingParts.Register(api);
#endif

      // The library's own display preferences (metric/imperial unit system).
      PreferenceRegistry.RegisterAll(api, Mod, GetType().Assembly);

      // Every domain's handbook page files, its own and dependent mods' alike.
      HandbookPageFiles.Attach(api);

      // Loads the per-player display-preference store, writing the file on first run.
      ExPreferences.LoadConfig(api);

      // Applies the local player's saved choices once the world and player are ready.
      api.Event.LevelFinalize += () =>
        ExPreferences.ApplyForPlayer(api.World.Player.PlayerUID);

#if GAME_GE_1_22
      // Reads every bill edge once off the main thread, so no window or handbook page pays for it.
      api.Event.LevelFinalize += () =>
        TyronThreadPool.QueueTask(
          () => Bills.Bill.Warm(api.World),
          "exlib.BillRead"
        );
#endif

      // The library's own client commands: the shared .exmod root and its network-highlight sub-command.
      CommandRegistry.RegisterAll(api, Mod, GetType().Assembly);

      // Applies every dependent mod's selected recipe-cost level to the live recipes.
      ExRecipeProfiles.ApplyAll(api);
    } catch {
      ReleaseHarmony();
      throw;
    }
  }

  public override void StartServerSide(ICoreServerAPI api) {
    try {
#if GAME_GE_1_22
      Recording.ExlibRecordingParts.Register(api);
#endif

      // The server-side counterpart: the universal exmod root, plus the /exmod recipes <mod> <level> switch.
      CommandRegistry.RegisterAll(api, Mod, GetType().Assembly);

      // Applies every registered mod's selected recipe-cost level to the live, host-authoritative recipes.
      ExRecipeProfiles.ApplyAll(api);

      // The content guards, after every mod's StartServerSide, so a recipe a mod removes there is
      // not read. RunChecksOnLoad opts out; also available on demand with /exmod verify.
      api.Event.ServerRunPhase(
        EnumServerRunPhase.GameReady,
        () => {
          LoadProblems.LogCounts(api.Logger);
          if (ExlibValues.RunChecksOnLoad)
            Checks.ExlibChecks.Log(api.Logger, Checks.ExlibChecks.All(api));
        }
      );

      // Repeats the StartPre finding to every joining player.
      if (_incompatible is { } message)
        api.Event.PlayerJoin += player =>
          player.SendMessage(
            GlobalConstants.GeneralChatGroup,
            message,
            EnumChatType.Notification
          );
    } catch {
      ReleaseHarmony();
      throw;
    }
  }

  /// <summary>Releases the hold this instance's <c>Start</c> took on exlib's Harmony patches, which
  /// come off with the last hold (<see cref="ExHarmony.UnpatchAll(Mod)"/>); an instance whose
  /// <c>Start</c> never reached it, one already disposed, or one whose side start threw releases
  /// nothing. <see cref="NoSnowCells"/> is left to the server's structures and the next world's load
  /// start.</summary>
  public override void Dispose() {
    ReleaseHarmony();
    base.Dispose();
  }

  // Also run by a side start that throws: the game drops that system and never disposes it.
  private void ReleaseHarmony() {
    if (_harmony != null) {
      ExHarmony.UnpatchAll(Mod);
      _harmony = null;
    }
  }
}
