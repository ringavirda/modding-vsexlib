using ExpandedLib.Catalogues;
using ExpandedLib.Definitions;
using ExpandedLib.Helpers;
using ExpandedLib.Industry.Casting;
using ExpandedLib.Industry.Forming;
using ExpandedLib.Industry.Helpers;
using ExpandedLib.Industry.Machining;
using ExpandedLib.Industry.MechanicalPower;
using ExpandedLib.Industry.Metals;
using ExpandedLib.Industry.Molten;
using ExpandedLib.Industry.Pipes;
using ExpandedLib.Networks;
using ExpandedLib.Registries;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
#if GAME_GE_1_22
using ExpandedLib.Bills;
#endif

namespace ExpandedLib.Industry;

/// <summary>Entry point for the family layer. Implements <see cref="IExModule"/> rather than a
/// mod system, since only one dll per mod folder may contain mod systems.</summary>
public sealed class IndustryModule : IExModule, IExDefinitionContributor {
  // The channel is process-wide; in singleplayer the client's instance shares it with the server's.
  private bool _openedServerChannel;

  /// <summary>Loads <c>IndustryValues</c> and answers the tunables <c>ExlibValues</c> still names from it. When <see cref="ExWorldState.ResetsOnLoad"/> holds, returns the family layer's
  /// registries (metals, casting station kinds, mould fits, stock forms, cutting materials, machining jobs, machine kinds, the grade ladders, the mounted-piece boxes, pipe tier ratings and bore classes, the sound channel, the mold gate, the chisel list, the
  /// molten temperature formatter) to their fresh-process state; then registers the refractory
  /// tier variant group before any block's <c>GetHeldItemName</c> can decorate.</summary>
  public void StartPre(ICoreAPI api) {
    IndustryValues.Load(api);
    ExlibValues.LitresPerPipeSource = () => IndustryValues.LitresPerPipe;
    ExlibValues.GasLeakRateSource = () => IndustryValues.GasLeakRate;
    ExlibValues.LiquidLeakRateSource = () => IndustryValues.LiquidLeakRate;
    ExlibValues.EvaporationLitresPerDaySource = () =>
      IndustryValues.EvaporationLitresPerDay;

    if (ExWorldState.ResetsOnLoad(api)) {
      MetalRegistry.ResetForWorld();
      CastingStationRegistry.ResetForWorld();
      FillingShapes.ResetForWorld();
      FillingSurfaces.ResetForWorld();
      BlockEntitySandStation.ResetForWorld();
      MoldFitRegistry.ResetForWorld();
      StockFormRegistry.ResetForWorld();
      CuttingMaterialRegistry.ResetForWorld();
      MachiningJobRegistry.ResetForWorld();
      MachineKindRegistry.ResetForWorld();
      GradeLadders.ResetForWorld();
      MachinePieceBox.Reset();
      MachineClipOffset.Reset();
      BlockPipe.ResetForWorld();
      FlowBores.Clear();
      ExSounds.StopServer();
      MpRunAngles.StopServer();
      ExMoldGate.ResetForWorld();
      MoltenChisel.ResetForWorld();
#if GAME_GE_1_22
      CrowbarHold.ResetForWorld();
#endif
      MoltenMetal.ResetForWorld();
    }
    ExBlockNames.AddVariantQualifier("refractory", "exlib:refractory-");
  }

  /// <summary>Registers the three network types this module ships, each with its defaults, and the machining job source of
  /// the process text.</summary>
  public void Start(ICoreAPI api) {
    InstallMachineSound();
    RegisterNetworkTypes(api.ModLoader.GetModSystem<BlockNetworkModSystem>());
#if GAME_GE_1_22
    BillSources.Register("exlib:machining", new MachiningBillSource());
#endif
    ProcessText.Shared.Register(
      new MachiningJobTextSource(registeredOnly: true)
    );
  }

  /// <summary>Routes the core library's one-shots (a held step's strike, a hand-assembly action, a
  /// paid construction stage) through <see cref="ExSounds"/>.</summary>
  internal static void InstallMachineSound() =>
    MachineSound.Player = ExSounds.EmitAt;

  /// <summary>Opens the server end of <see cref="ExSounds"/>' channel and of the mechanical-power run-angle channel, and
  /// guards molten holders against an ordinary break (<see cref="MoltenBreakGuard"/>) and starts the record of strung
  /// belts' paths (<see cref="BeltPaths"/>).</summary>
  public void StartServerSide(ICoreServerAPI api) {
    ExSounds.StartServer(api);
    MpRunAngles.StartServer(api);
    MoltenBreakGuard.Register(api);
    BeltPaths.Start(api);
    _openedServerChannel = true;
  }

  /// <summary>Opens the client end of <see cref="ExSounds"/>' channel and of the mechanical-power run-angle channel.</summary>
  public void StartClientSide(ICoreClientAPI api) {
    ExSounds.StartClient(api);
    MpRunAngles.StartClient(api);
  }

  /// <summary>Closes the server end of both channels when this instance opened them;
  /// a singleplayer client's instance leaves its server's channel open.</summary>
  public void Dispose() {
    if (_openedServerChannel) {
      ExSounds.StopServer();
      MpRunAngles.StopServer();
    }
  }

  /// <summary>The registrations <see cref="Start"/> makes, callable without a mod loader.</summary>
  public static void RegisterNetworkTypes(BlockNetworkModSystem networks) {
    networks.RegisterNetworkType("pipe", () => new PipeNetwork(networks));
    networks.RegisterNetworkType(
      "pipeflow",
      () => new PipeFlowNetwork(networks)
    );
    networks.RegisterNetworkType("molten", () => new MoltenNetwork(networks));
    networks.RegisterNetworkType(
      "mpenergy",
      () => new MpEnergyNetwork(networks)
    );
    networks.RegisterNetworkType("mpshaft", () => new MpShaftNetwork(networks));
  }

  /// <summary>Emits the generated metal resource item family and registers each with
  /// <see cref="ExDefinitions.RegisterItem(ExItemDef)"/>.</summary>
  public void Contribute(ICoreAPI api) {
    foreach (
      ExItemDef def in MetalFamilyEmitter.Emit(
        AssetCatalogueLoader.GetMany<MetalDef>(api, "config/metals/")
      )
    )
      ExDefinitions.RegisterItem(def);
  }

  /// <summary>Populates <see cref="MetalRegistry"/> from the loaded metal worldproperties and
  /// every domain's <c>config/metals</c>. A singleplayer client loads nothing: it reads the metals its
  /// own server has just loaded in the same process (<see cref="ExWorldState.ResetsOnLoad"/>). The same
  /// guard loads the casting station kinds, the mould fits, the stock forms, the cutting materials, the machining jobs, the machine kinds and the grade ladders, then reads the patterns' fillings (<see cref="FillingShapes"/>) and logs every mold pattern that fails
  /// <see cref="CastingPatterns.Validate"/> and every machining job that fails <see cref="MachiningJobs.Resolve"/>. Either side then gives every grade ladder member its <see cref="CollectibleBehaviorGrade"/> and every molten holder block its burn (<see cref="MoltenHolders.Attach"/>) and vanilla's ingot pile a texture for every family ingot (<see cref="IngotPileTextures.Apply"/>).</summary>
  public void AssetsFinalize(ICoreAPI api) {
    if (ExWorldState.ResetsOnLoad(api)) {
      MetalCatalogueLoader.Load(api).Log(api.Logger);
      CastingStationLoader.Load(api).Log(api.Logger);
      MoldFitLoader.Load(api).Log(api.Logger);
      StockFormLoader.Load(api).Log(api.Logger);
      CuttingMaterialLoader.Load(api).Log(api.Logger);
      MachiningJobLoader.Load(api).Log(api.Logger);
      MachineKindLoader.Load(api).Log(api.Logger);
      GradeLadderLoader.Load(api).Log(api.Logger);
      foreach (
        string error in GradeLadders.Shared.Resolve(api.World.Collectibles)
      )
        api.Logger.Error("[exlib] invalid grade ladder - {0}", error);
      FillingShapes.Load(api, api.World.Collectibles);
      foreach (string error in CastingPatterns.Validate(api.World.Collectibles))
        api.Logger.Error("[exlib] invalid mold pattern - {0}", error);
      foreach (string error in MachiningJobs.Resolve(api.World.Collectibles))
        api.Logger.Error("[exlib] invalid machining job - {0}", error);
      foreach (
        string error in SandStationCheck.Run(
          api.World.Blocks,
          api.ClassRegistry
        )
      )
        api.Logger.Error("[exlib] invalid sand station block {0}", error);
      foreach (
        string error in SandStationCheck.Fillings(
          api.World.Blocks,
          api.ClassRegistry,
          api.World.Collectibles
        )
      )
        api.Logger.Error("[exlib] invalid filling {0}", error);
      if (FillingSurfaces.Load() is { } fault)
        api.Logger.Error("[exlib] invalid surfaces of fillings {0}", fault);
    }
    CollectibleBehaviorGrade.Attach(api);
    MoltenHolders.Attach(api);
    IngotPileTextures.Apply(
      api.World.GetBlock(new AssetLocation("game:ingotpile")),
      AssetCatalogueLoader.GetMany<MetalDef>(api, "config/metals/")
    );
  }
}
