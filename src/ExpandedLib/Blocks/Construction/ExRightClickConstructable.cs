// exlib-owned right-click construction behavior under the JSON behavior name
// "ExRightClickConstructable", one implementation on every game version.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ExpandedLib.Assembling;
using ExpandedLib.Helpers;
using ExpandedLib.Machines;
using ExpandedLib.Migrations;
using ExpandedLib.Registries;
using ExpandedLib.Structures;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ExpandedLib.Blocks;

[BlockEntityBehaviorRegister("ExRightClickConstructable", PrefixModId = false)]
public class ExRightClickConstructable
  : BlockEntityBehavior,
#if GAME_GE_1_22
    IInteractableWithHelp,
#else
    IInteractable,
#endif
    ILongInteractable,
    IProductionReadiness,
    IControlStates,
    IStoredCodeHolder {
  private readonly ExRightClickConstruction rcc = new();
  private float brokenDropsRatio = 1f;
  private string[]? brokenDropsLost;
  private IReadOnlyDictionary<string, string> paidBindings =
    new Dictionary<string, string>();
  private PaidTextures paid = PaidTextures.None;

  /// <summary>The block's shape with the elements of the stages built so far selected.</summary>
  public CompositeShape shape { get; protected set; }

  /// <summary>Whether every stage is built.</summary>
  public bool IsComplete => rcc.CurrentCompletedStage == rcc.Stages.Length - 1;

  /// <summary>The number of stages after placing, so a finished part reads
  /// <see cref="CurrentCompletedStage"/> equal to this.</summary>
  public int StageCount => rcc.Stages.Length - 1;

  /// <summary>The index of the last stage built, 0 before any is paid.</summary>
  public int CurrentCompletedStage => rcc.CurrentCompletedStage;

  /// <summary>The construction state behind this behavior: its stages and stored variants.</summary>
  internal ExRightClickConstruction Construction => rcc;

  /// <inheritdoc/>
  int IStoredCodeHolder.RelocateStored(
    System.Func<string, string?> code,
    System.Func<ItemStack, ItemStack?> stack
  ) => rcc.RelocateStored(code);

  /// <summary>The variant stored under <paramref name="key"/>, by a paid stage's wildcard or by
  /// <see cref="StoreVariant"/>.</summary>
  /// <param name="key">The stored name, as a stage's <c>storeAs</c> or <c>storeWildCard</c>.</param>
  /// <returns>Null when nothing is stored under <paramref name="key"/>.</returns>
  public string? StoredVariant(string key) =>
    rcc.StoredWildCards.GetValueOrDefault(key);

  /// <summary>Stores <paramref name="value"/> under <paramref name="key"/> as a paid stage's wildcard
  /// would: later stages' <c>{key}</c> placeholders, the refund and the paid textures read it. Replaces
  /// any value stored before. The caller marks the block entity dirty.</summary>
  /// <param name="key">The stored name, as a stage's <c>storeAs</c> or <c>storeWildCard</c>.</param>
  /// <param name="value">The variant, e.g. a brick colour.</param>
  public void StoreVariant(string key, string value) {
    rcc.StoredWildCards[key] = value;
    RefreshPaidTextures();
  }

  /// <summary>Raised with the new <see cref="shape"/> whenever a stage changes the set of built
  /// elements. Saving the state raises nothing.</summary>
  public event Action<CompositeShape>? OnShapeChanged;

  /// <summary>Whether the next stage is paid in materials only, with no tool, and one of them takes
  /// <paramref name="held"/>.</summary>
  /// <param name="held">The stack in the player's active hotbar slot.</param>
  /// <returns>False when construction is complete or the next stage names a tool or no material.</returns>
  public bool NextStageTakesBlock(ItemStack held) => rcc.NextStageTakes(held);

  /// <summary>Set by a block entity that draws the built elements in its own
  /// <c>OnTesselation</c>, so this behavior adds no mesh of its own.</summary>
  public bool EntityDrawsShape { get; set; }

  /// <summary>Asked before a stage is paid; a false answer refuses the interaction and takes
  /// nothing. The default refuses a stage paid with one stored wildcard key in two variants,
  /// except for a creative player holding Ctrl; null admits every payment.</summary>
  public System.Func<IPlayer, BlockSelection, bool>? OnAttemptConstruct;

  /// <summary>Whether construction gates production, read from the <c>gatesProduction</c> JSON
  /// property (default true).</summary>
  public bool GatesProduction { get; private set; } = true;

  /// <summary>Ready once construction is complete, or always when <see cref="GatesProduction"/>
  /// opts out.</summary>
  public bool IsReadyToProduce => !GatesProduction || IsComplete;

  /// <summary>Stops the production tick while unfinished, unless <see cref="GatesProduction"/>
  /// opts out.</summary>
  public bool StopsProductionWhenNotReady => GatesProduction;

  /// <summary>Hidden for a control in the block's <c>controls</c> table whose <c>Stage</c> is above
  /// <see cref="CurrentCompletedStage"/>; null for every other id.</summary>
  public ControlState? StateOf(string controlId) =>
    BlockControls.Find(Blockentity.Block, controlId) is { } control
    && control.Stage > CurrentCompletedStage
      ? ControlState.Hidden
      : null;

  public ExRightClickConstructable(BlockEntity blockentity)
    : base(blockentity) {
    shape = blockentity.Block.Shape;
    OnAttemptConstruct = AdmitsOneMaterial;
  }

  /// <summary>Reads <c>brokenDropsRatio</c>, <c>brokenDropsLost</c>, <c>gatesProduction</c>,
  /// <c>paidTextures</c> and <c>stages</c> from
  /// <paramref name="properties"/>.</summary>
  public override void Initialize(ICoreAPI api, JsonObject properties) {
    base.Initialize(api, properties);
    brokenDropsRatio = properties["brokenDropsRatio"].AsFloat(1f);
    brokenDropsLost = properties["brokenDropsLost"].Exists
      ? properties["brokenDropsLost"].AsArray<string>([])
      : null;
    GatesProduction = properties["gatesProduction"].AsBool(true);
    paidBindings =
      properties["paidTextures"].AsObject<Dictionary<string, string>>(null)
      ?? [];
    var stages = BlockLayouts.FillStages(
      Block,
      properties["stages"].AsObject<ExConstructionStage[]>(null)
    );
    rcc.LateInit(
      stages,
      api,
      () => Pos.ToVec3d().Add(0.5, 0.5, 0.5),
      "Block " + Block.Code
    );
    rcc.ExtraStacks = KeyStacks;
    RefreshPaidTextures();
    UpdateShape();
  }

  private IPlayer? billed;

  private T Billing<T>(IPlayer? player, System.Func<T> read) {
    billed = player;
    try {
      return read();
    } finally {
      billed = null;
    }
  }

  // The fastener stacks a stage that opens ports bills for the shaft ends its ports meet; the
  // paying player is the clicking one, else the one looking (a client), and a creative one pays none.
  private ExConstructionIngredient[] KeyStacks(ExConstructionStage stage) {
    if (
      !stage.OpensPorts
      || (billed ?? (Api as ICoreClientAPI)?.World.Player) is not { } player
      || HandAssemblyGate.IsCreative(player)
    )
      return [];
    var perFastener = new Dictionary<string, int>();
    foreach (
      HandAssemblyMachineKeys.OwedJoint joint in HandAssemblyMachineKeys.OwedAt(
        Api.World,
        Pos
      )
    )
      perFastener[joint.Spec.Fastener] =
        perFastener.GetValueOrDefault(joint.Spec.Fastener)
        + joint.Spec.PerJoint;
    var stacks = new List<ExConstructionIngredient>();
    foreach ((string fastener, int count) in perFastener) {
      var ingredient = new ExConstructionIngredient {
        Type = EnumItemClass.Item,
        Code = new AssetLocation(fastener),
        Quantity = count,
      };
      ingredient.Resolve(Api.World, "key of " + Block.Code);
      stacks.Add(ingredient);
    }
    return [.. stacks];
  }

  private void RecordKeys(
    IPlayer player,
    List<HandAssemblyMachineKeys.OwedJoint> owed
  ) {
    bool creative = HandAssemblyGate.IsCreative(player);
    foreach (HandAssemblyMachineKeys.OwedJoint joint in owed) {
      if (
        BEBehaviorAssembled.At(Api.World.BlockAccessor, joint.ShaftPos)
        is not { } record
      )
        continue;
      if (creative)
        record.SetFree(joint.End, true);
      else if (
        Api.World.GetItem(new AssetLocation(joint.Spec.Fastener)) is { } item
      )
        record.SetFastener(joint.End, new ItemStack(item, joint.Spec.PerJoint));
      record.Blockentity.MarkDirty();
    }
  }

  private void RefreshPaidTextures() =>
    paid =
      paidBindings.Count == 0
        ? PaidTextures.None
        : PaidTextures.Of(paidBindings, rcc.StoredWildCards, Block);

  private bool AdmitsOneMaterial(IPlayer byPlayer, BlockSelection blockSel) {
    if (rcc.CurrentCompletedStage >= rcc.Stages.Length - 1)
      return true;
    if (
      byPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative
      && byPlayer.Entity.Controls.CtrlKey
    )
      return true;
    ExConstructionIngredient[]? required = rcc.Stages[
      rcc.CurrentCompletedStage + 1
    ].RequireStacks;
    if (required == null)
      return true;
    var ingredients = new List<(ExConstructionIngredient, string?, string?)>();
    foreach (ExConstructionIngredient ingredient in required) {
      ExConstructionIngredient filled = ingredient.Clone();
      foreach ((string key, string value) in rcc.StoredWildCards)
        filled.FillPlaceHolder(key, value);
      filled.Resolve(Api.World, "construction stage of " + Block.Code);
      ingredients.Add((filled, filled.StoreWildCard, filled.StoredKey));
    }
    if (
      ConstructionPayment.MixedVariant(
        ingredients,
        ConstructionPayment.PayingOrder(
          byPlayer.InventoryManager.GetHotbarInventory(),
          byPlayer.Entity.RightHandItemSlot
        )
      )
      is not { } mixed
    )
      return true;
    ConstructionPayment.Refuse(Api, this, mixed);
    return false;
  }

  /// <summary>Pays the next stage from the player's hotbar when <see cref="OnAttemptConstruct"/>
  /// admits it, then updates <see cref="shape"/> and marks the block entity dirty. A stage that
  /// names a tool is paid by the click with the tool in hand, see
  /// <see cref="ExRightClickConstruction.OnInteract"/>. Always prevents the default
  /// handling.</summary>
  /// <remarks>A stage with <see cref="ExConstructionStage.OpensPorts"/> also takes one key per
  /// unkeyed fixed shaft end its latched ports meet, and a stage that cannot pay them is not built.
  /// On the server a built stage records each key on its shaft end, or a free mark for a creative
  /// player, who is billed nothing.</remarks>
  /// <param name="world">The world the block is in; unused.</param>
  /// <param name="byPlayer">The player who clicked; pays from their hotbar.</param>
  /// <param name="blockSel">The clicked cell, passed to <see cref="OnAttemptConstruct"/>.</param>
  /// <param name="handling">Set to <see cref="EnumHandling.PreventDefault"/>.</param>
  /// <returns>False when <see cref="OnAttemptConstruct"/> refused, an interactable entity stands where
  /// the stage's new collision boxes would be (vanilla's <c>entityintersecting</c>, shown to a client
  /// player), or the stage names a tool and was not paid; otherwise true, whether or not a stage was built.</returns>
  public bool OnBlockInteractStart(
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ref EnumHandling handling
  ) {
    handling = EnumHandling.PreventDefault;
    if (OnAttemptConstruct != null && !OnAttemptConstruct(byPlayer, blockSel))
      return false;
    if (EntityInTheWay())
      return false;
    bool tooled = rcc.NextStageNamesTool;
    bool opens = rcc.NextStageOpensPorts && Api.Side == EnumAppSide.Server;
    List<HandAssemblyMachineKeys.OwedJoint> owed = opens
      ? HandAssemblyMachineKeys.OwedAt(world, Pos)
      : [];
    if (
      Billing(
        byPlayer,
        () => rcc.OnInteract(byPlayer.Entity, byPlayer.Entity.RightHandItemSlot)
      )
    ) {
      if (opens)
        RecordKeys(byPlayer, owed);
      UpdateShape();
      Blockentity.MarkDirty(true);
      return true;
    }
    return !tooled;
  }

  private bool EntityInTheWay() {
    int from = rcc.CurrentCompletedStage;
    if (from >= rcc.Stages.Length - 1)
      return false;
    foreach (
      (BlockPos cell, Cuboidf[] boxes) in ControlBoxes.ArrivingCollision(
        Blockentity.Block,
        Pos,
        from,
        from + 1
      )
    ) {
      if (
        Api.World.GetIntersectingEntities(
          cell,
          boxes,
          e => e.IsInteractable
        ).Length == 0
      )
        continue;
      if (Api is ICoreClientAPI capi)
        capi.TriggerIngameError(
          this,
          "entityintersecting",
          Lang.Get("placefailure-entityintersecting")
        );
      return true;
    }
    return false;
  }

  /// <summary>Ends the interaction after the click: no stage is paid over time.</summary>
  /// <param name="secondsUsed">Seconds since the click began; unused.</param>
  /// <param name="world">The world the block is in; unused.</param>
  /// <param name="byPlayer">The player; unused.</param>
  /// <param name="blockSel">The clicked cell; unused.</param>
  /// <param name="handling">Left as it came.</param>
  /// <returns>False.</returns>
  public bool OnBlockInteractStep(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ref EnumHandling handling
  ) => false;

  /// <summary>Does nothing; the click paid the stage.</summary>
  public void OnBlockInteractStop(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ref EnumHandling handling
  ) { }

  /// <summary>Does nothing; the click paid the stage.</summary>
  /// <returns>True.</returns>
  public bool OnBlockInteractCancel(
    float secondsUsed,
    IWorldAccessor world,
    IPlayer byPlayer,
    BlockSelection blockSel,
    ref EnumHandling handling
  ) => true;

  public override void FromTreeAttributes(
    ITreeAttribute tree,
    IWorldAccessor world
  ) {
    base.FromTreeAttributes(tree, world);
    rcc.FromTreeAttributes(tree);
    RefreshPaidTextures();
    if (
      world.Side == EnumAppSide.Client
      && Api != null
      && !(shape.SelectiveElements ?? [])
        .ToHashSet()
        .SetEquals(rcc.getShapeElements())
    )
      UpdateShape();
    if (IsComplete && world.Side == EnumAppSide.Client)
      BlockBehaviorMultiblockStructure.DropPartOutline(world, Pos);
  }

  public override void OnBlockRemoved() {
    base.OnBlockRemoved();
    if (Api?.Side == EnumAppSide.Client)
      BlockBehaviorMultiblockStructure.DropPartOutline(Api.World, Pos);
  }

  public override void OnBlockUnloaded() {
    base.OnBlockUnloaded();
    if (Api?.Side == EnumAppSide.Client)
      BlockBehaviorMultiblockStructure.DropPartOutline(Api.World, Pos);
  }

  public override void ToTreeAttributes(ITreeAttribute tree) {
    rcc.ToTreeAttributes(tree);
    RefreshPaidTextures();
    base.ToTreeAttributes(tree);
    if (Api?.Side != EnumAppSide.Client)
      UpdateShape();
  }

  /// <summary>Adds the mesh of the block's shape with the built stages' elements to the chunk and
  /// skips the block's own mesh. Adds nothing while <see cref="OnShapeChanged"/> has a subscriber (an
  /// animator draws the shape) or <see cref="EntityDrawsShape"/> is set; the block's own mesh is
  /// still skipped. Codes bound in <c>paidTextures</c> draw in the paid variant (see
  /// <see cref="PaidTextureSource"/>). Always returns true.</summary>
  public override bool OnTesselation(
    ITerrainMeshPool mesher,
    ITesselatorAPI tessThreadTesselator
  ) {
    if (
      OnShapeChanged != null
      || EntityDrawsShape
      || Api is not ICoreClientAPI capi
    )
      return true;
    string[]? built = shape.SelectiveElements;
    PaidTextures now = paid;
    if (
      ExMeshCache.GetOrCreate(
        capi,
        Block,
        "construction|"
          + string.Join(",", built ?? [])
          + (now.Key.Length == 0 ? "" : "|" + now.Key),
        () => BuildShape(tessThreadTesselator, built, now)
      ) is { } mesh
    )
      mesher.AddMeshData(mesh);
    return true;
  }

  /// <summary>The texture source that draws this construction's shape with its paid faces, for an
  /// entity that draws the shape itself (<see cref="EntityDrawsShape"/>). Call on the client, from
  /// tesselation or the main thread.</summary>
  /// <remarks>Each code named in the behaviour's <c>paidTextures</c> answers as its template filled
  /// from <see cref="ExRightClickConstruction.StoredWildCards"/>, when that filled name is a texture
  /// of the block; every other code answers as the block's own source.</remarks>
  /// <param name="tesselator">The tesselator the shape is drawn with; its source for the block is
  /// the one wrapped.</param>
  /// <param name="paidKey">Appended to a mesh cache key so two parts drawn in different variants
  /// do not share a mesh: empty when no code is bound now, else <c>code=texture</c> pairs ordered by
  /// code, comma-joined. Taken from the same state as the returned source.</param>
  /// <returns>The block's own source from <paramref name="tesselator"/> when no code is bound
  /// now, else a source over it.</returns>
  public ITexPositionSource PaidTextureSource(
    ITesselatorAPI tesselator,
    out string paidKey
  ) {
    PaidTextures now = paid;
    paidKey = now.Key;
    ITexPositionSource own = tesselator.GetTextureSource(Block);
    return now.Key.Length == 0
      ? own
      : new PaidTextureSourceOver(own, now.Drawn);
  }

  private MeshData? BuildShape(
    ITesselatorAPI tesselator,
    string[]? built,
    PaidTextures now
  ) {
    if (
      ExMeshCache.LoadShape(Api, ExMeshCache.ShapePathOf(Block))
      is not { } loaded
    )
      return null;
    Shape pruned =
      built == null ? loaded : ExShapeElements.Pruned(loaded, built);
    MeshData mesh;
    if (now.Key.Length == 0)
      tesselator.TesselateShape(Block, pruned, out mesh);
    else
      tesselator.TesselateShape(
        "block shape",
        pruned,
        out mesh,
        new PaidTextureSourceOver(tesselator.GetTextureSource(Block), now.Drawn)
      );
    ExMesh.RotateByShape(mesh, Block);
    return mesh;
  }

  public override void GetBlockInfo(
    IPlayer forPlayer,
    System.Text.StringBuilder dsc
  ) {
    base.GetBlockInfo(forPlayer, dsc);
    Billing(
      forPlayer,
      () => {
        rcc.AppendStageInfo(Api.World, dsc);
        return 0;
      }
    );
  }

  // The salvage fraction, from the owning mod's config when it registered one, else JSON/default.
  internal float EffectiveBrokenDropsRatio =>
    ExRccSettings.BrokenDropsRatio(Block.Code.Domain) ?? brokenDropsRatio;

  // The codes lost at the salvage ratio: the owning mod's registered list, else the JSON list.
  internal IReadOnlyList<string>? EffectiveBrokenDropsLost =>
    ExRccSettings.BrokenDropsLost(Block.Code.Domain) ?? brokenDropsLost;

  internal bool IsBrokenDropLost(string code) {
    if (EffectiveBrokenDropsLost is not { } list)
      return true;
    foreach (string entry in list)
      if (WildcardUtil.Match(entry, code))
        return true;
    return false;
  }

  /// <summary>Scatters the materials of every completed stage, the listed expendables at the
  /// configured salvage fraction and the rest whole; nothing for a creative player.</summary>
  /// <param name="byPlayer">Who broke the block; may be null.</param>
  public override void OnBlockBroken(IPlayer? byPlayer = null) {
    if (byPlayer?.WorldData.CurrentGameMode == EnumGameMode.Creative)
      return;
    foreach (
      var drop in GetConstructionDrops(
        EffectiveBrokenDropsRatio,
        Api.World.Rand
      )
    )
#if GAME_GE_1_22
      Api.World.SpawnItemEntity(drop, Pos, null);
#else
      Api.World.SpawnItemEntity(drop, Pos.ToVec3d());
#endif
  }

  /// <summary>The materials this block would scatter when broken, across every completed stage.
  /// With no list (neither <see cref="ExRccSettings.BrokenDropsLost"/> nor the block's
  /// <c>brokenDropsLost</c>) every stack is at <paramref name="ratio"/> of the consumed size; with an
  /// empty list every stack is whole; with a list a stack whose code it lists is at
  /// <paramref name="ratio"/> and every other stack whole.</summary>
  /// <param name="ratio">The fraction of a lost stack returned, 0..1.</param>
  /// <param name="rand">The rounding source.</param>
  /// <returns>The stacks, empty below completed stage 1.</returns>
  [MethodImpl(MethodImplOptions.NoInlining)]
  public ItemStack[] GetConstructionDrops(float ratio, Random rand) =>
    EffectiveBrokenDropsLost == null
      ? rcc.GetDrops(ratio, rand)
      : rcc.GetDropsLosing(ratio, rand, IsBrokenDropLost);

  /// <summary>The materials of a block destroyed rather than taken apart (a burst), across every
  /// completed stage, every stack at <paramref name="ratio"/> (0..1) of the consumed size whether
  /// listed as lost or not.</summary>
  /// <param name="ratio">The fraction of each stack returned, 0..1.</param>
  /// <param name="rand">The rounding source.</param>
  /// <returns>The stacks, empty below completed stage 1.</returns>
  [MethodImpl(MethodImplOptions.NoInlining)]
  public ItemStack[] GetWreckDrops(float ratio, Random rand) =>
    rcc.GetDrops(ratio, rand);

  /// <summary>The next-stage build-material hover help.</summary>
  /// <returns>Null when construction is complete or only an optional stage is left. A stage that
  /// requires nothing answers one stack-less interaction. The interactions are shared; callers do not
  /// mutate them.</returns>
  public WorldInteraction[]? GetConstructionInteractionHelp() =>
    rcc.GetInteractionHelp();

  /// <summary>The hover help of a placed block: the next construction stage's materials.</summary>
  /// <param name="world">The world the block is in; unused.</param>
  /// <param name="selection">The looked-at cell; unused.</param>
  /// <param name="forPlayer">The looking player; a creative one is shown no key.</param>
  /// <param name="handling">Left as it came.</param>
  /// <returns>Null when construction is complete or only an optional stage is left; a stage that
  /// requires nothing answers one stack-less interaction.</returns>
  public WorldInteraction[]? GetPlacedBlockInteractionHelp(
    IWorldAccessor world,
    BlockSelection selection,
    IPlayer forPlayer,
    ref EnumHandling handling
  ) => Billing(forPlayer, rcc.GetInteractionHelp);

  /// <summary>Prepends the construction help of the block-entity at the selection (if it has this
  /// behavior) to <paramref name="baseHelp"/>.</summary>
  public static WorldInteraction[] AppendConstructionHelp(
    IWorldAccessor world,
    BlockSelection selection,
    WorldInteraction[] baseHelp
  ) {
    var help = world
      .BlockAccessor.GetBlockEntity(selection.Position)
      ?.GetBehavior<ExRightClickConstructable>()
      ?.GetConstructionInteractionHelp();
    if (help == null || help.Length == 0)
      return baseHelp;
    if (baseHelp == null || baseHelp.Length == 0)
      return help;
    var combined = new WorldInteraction[help.Length + baseHelp.Length];
    help.CopyTo(combined, 0);
    baseHelp.CopyTo(combined, help.Length);
    return combined;
  }

  private void UpdateShape() {
    string[] elements = rcc.getShapeElements();
    bool unchanged = (shape.SelectiveElements ?? [])
      .ToHashSet()
      .SetEquals(elements);
    shape = new CompositeShape {
      Base = Block.Shape.Base,
      rotateY = Block.Shape.rotateY,
      SelectiveElements = elements,
    };
    if (!unchanged) {
      OnShapeChanged?.Invoke(shape);
      if (Api != null)
        FreeCellReach.Refresh(Api.World.BlockAccessor, Pos);
    }
  }
}
