// exlib's right-click construction subsystem, compiled on every game version.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using ExpandedLib.Catalogues;
using ExpandedLib.Machines;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ExpandedLib.Blocks;

/// <summary>One construction stage: shape elements it adds/removes and the materials it needs, and
/// optionally the tools it is worked with, one step each, paid in order.</summary>
public class ExConstructionStage {
  /// <summary>The hits a tool stage takes when it names none.</summary>
  public const int DefaultHits = 2;

  public string[]? AddElements;
  public string[]? RemoveElements;
  public ExConstructionIngredient[]? RequireStacks;

  /// <summary>The materials given to the player when this stage is built, after its
  /// <see cref="RequireStacks"/> are taken; null or empty for none.</summary>
  /// <remarks>A stack the player's inventory cannot take falls at the block. A stored wildcard fills a
  /// <c>{key}</c> placeholder as in <see cref="RequireStacks"/>; a stack whose key was never stored
  /// is not given. A creative player holding Ctrl is given nothing. The drops of a broken block leave
  /// out what a built stage gave back.</remarks>
  public ExConstructionIngredient[]? ReturnStacks;

  public string ActionLangCode = "rollers-construct";

  /// <summary>Item code the main-hand stack must match, wildcards allowed (<c>game:hammer-*</c>); null
  /// for a stage paid by a plain right-click. The first step of the stage; <see cref="Steps"/> follow
  /// it.</summary>
  public string? Tool;

  /// <summary>Finished swings of <see cref="Tool"/> the stage takes, 1 or more. Ignored without a
  /// tool.</summary>
  public int Hits = DefaultHits;

  /// <summary>Entity animation code played at each swing of <see cref="Tool"/>; null for the tool's
  /// <see cref="CraftToolDefault"/>.</summary>
  public string? Animation;

  /// <summary>Asset path of the sound played at each strike of <see cref="Tool"/>; null for the tool's
  /// <see cref="CraftToolDefault"/>.</summary>
  public string? Sound;

  /// <summary>The tool steps paid after <see cref="Tool"/>, or all of them when it is null; each is
  /// held in turn with its own tool, and the stage is built at the last hit of the last. Null or empty
  /// for none.</summary>
  public ExConstructionToolStep[]? Steps;

  /// <summary>A fitting the construction can do without: the block info and the help never ask for it,
  /// and it is paid as any other stage. Only the last stage takes it, never stage 0. Until it is paid,
  /// <see cref="ExRightClickConstructable.IsComplete"/> stays false.</summary>
  public bool Optional;

  /// <summary>The steps of the stage in the order they are paid; empty for a stage paid by a plain
  /// right-click.</summary>
  internal ExConstructionToolStep[] ToolSteps =>
    [
      .. Tool == null
        ? []
        : new[]
        {
          new ExConstructionToolStep
          {
            Tool = Tool,
            Hits = Hits,
            Animation = Animation,
            Sound = Sound,
          },
        },
      .. Steps ?? [],
    ];
}

/// <summary>One tool of a construction stage: the tool held, its hits and its swing.</summary>
public class ExConstructionToolStep {
  /// <summary>Item code the main-hand stack must match, wildcards allowed (<c>game:hammer-*</c>).</summary>
  public string? Tool;

  /// <summary>Finished swings the step takes, 1 or more.</summary>
  public int Hits = ExConstructionStage.DefaultHits;

  /// <summary>Entity animation code played at each swing; null for the tool's
  /// <see cref="CraftToolDefault"/>.</summary>
  public string? Animation;

  /// <summary>Asset path of the sound played at each strike; null for the tool's
  /// <see cref="CraftToolDefault"/>.</summary>
  public string? Sound;

  internal CraftStep Step =>
    new(Tool ?? "", null, 0f, Animation, null, null, Sound, Math.Max(1, Hits));
}

/// <summary>A required material for a stage; <see cref="StoreWildCard"/> records the chosen
/// variant so later stages and drops resolve to the same one.</summary>
public class ExConstructionIngredient : CraftingRecipeIngredient {
  public string? StoreWildCard;

#if GAME_GE_1_22
  public override ExConstructionIngredient Clone()
  {
    ExConstructionIngredient result = new();
    CloneTo(result);
    return result;
  }

  protected override void CloneTo(object cloneTo)
  {
    base.CloneTo(cloneTo);
    if (cloneTo is ExConstructionIngredient ingredient)
      ingredient.StoreWildCard = StoreWildCard;
  }

  internal bool MatchesByPattern => MatchingType != EnumRecipeMatchType.Exact;
#else
  // Base Clone() is non-virtual in the legacy API; hidden here with a derived-typed clone.
  public new ExConstructionIngredient Clone() {
    var c = CloneTo<ExConstructionIngredient>();
    c.StoreWildCard = StoreWildCard;
    return c;
  }

  internal bool MatchesByPattern => IsWildCard;
#endif
}

/// <summary>What one step of a tool stage's hold did.</summary>
public enum StageHoldProgress {
  /// <summary>No hold is in progress, or it ended: the tool left the main hand, the materials are gone,
  /// or a client counted the last hit.</summary>
  Idle,

  /// <summary>The swings continue.</summary>
  Working,

  /// <summary>The last hit of a step that is not the stage's last was counted: the stage now asks for
  /// the next step's tool.</summary>
  Stepped,

  /// <summary>The last hit paid the stage and it is built.</summary>
  Built,
}

/// <summary>The per-block construction state and logic behind <see cref="ExRightClickConstructable"/>:
/// which stage is built, which variants the paid stages stored, and the stage payment. A creative
/// player holding Ctrl pays nothing and stores <c>wood</c> as oak and <c>metal</c> as iron, and any
/// other key of an ingredient with <c>allowedVariants</c> as its first allowed variant; a key with
/// neither stores nothing.</summary>
public class ExRightClickConstruction {
  public ExConstructionStage[] Stages = Array.Empty<ExConstructionStage>();
  public int CurrentCompletedStage;
  public Dictionary<string, string> StoredWildCards = new();

  private ICoreAPI api = null!;
  private string codeForErrorLogging = "";
  private Func<Vec3d>? positionForSound;

  /// <summary>Binds the stage table and the api; a paid stage then plays no sound.</summary>
  /// <param name="stages">The stages, or null for none.</param>
  /// <param name="api">The api whose world resolves ingredients.</param>
  /// <param name="codeForErrorLogging">Names this construction in resolve warnings.</param>
  public void LateInit(
    ExConstructionStage[]? stages,
    ICoreAPI api,
    string codeForErrorLogging
  ) => LateInit(stages, api, null, codeForErrorLogging);

  /// <summary>Binds the stage table and the api; a paid stage plays the sound of the first
  /// material taken at <paramref name="positionForSound"/>.</summary>
  /// <param name="stages">The stages, or null for none.</param>
  /// <param name="api">The api whose world resolves ingredients.</param>
  /// <param name="positionForSound">The world position a paid stage's sound plays at; null plays
  /// none.</param>
  /// <param name="codeForErrorLogging">Names this construction in resolve warnings.</param>
  /// <exception cref="InvalidOperationException">A tool step names no tool or takes below one hit, or
  /// an <see cref="ExConstructionStage.Optional"/> stage is stage 0 or not the last.</exception>
  public void LateInit(
    ExConstructionStage[]? stages,
    ICoreAPI api,
    Func<Vec3d>? positionForSound,
    string codeForErrorLogging
  ) {
    Stages = stages ?? Array.Empty<ExConstructionStage>();
    this.api = api;
    this.codeForErrorLogging = codeForErrorLogging;
    this.positionForSound = positionForSound;
    for (int i = 0; i < Stages.Length; i++)
      if (Stages[i].Optional && (i == 0 || i != Stages.Length - 1))
        throw new InvalidOperationException(
          $"{codeForErrorLogging}: stage {i} is optional, only the last stage after stage 0 can be."
        );
    for (int i = 0; i < Stages.Length; i++)
      foreach (ExConstructionToolStep step in Stages[i].ToolSteps)
        if (string.IsNullOrEmpty(step.Tool) || step.Hits < 1)
          throw new InvalidOperationException(
            $"{codeForErrorLogging}: stage {i} has a tool step with "
              + (
                string.IsNullOrEmpty(step.Tool)
                  ? "no tool"
                  : $"{step.Hits} hits"
              )
              + ", a step names its tool and takes at least one hit."
          );
  }

  private readonly Dictionary<long, ConstructionHold> holds = new();

  /// <summary>Tool steps of the next stage already paid, from 0.</summary>
  public int StepsPaid { get; private set; }

  /// <summary>Whether the next stage is paid by holding a tool: it names one and the player is not
  /// a creative player holding Ctrl.</summary>
  /// <param name="byEntity">The player's entity.</param>
  public bool NeedsTool(EntityAgent byEntity) =>
    CurrentCompletedStage < Stages.Length - 1
    && Stages[CurrentCompletedStage + 1].ToolSteps.Length > 0
    && !CreativeInstant(byEntity);

  private ExConstructionToolStep CurrentStep() {
    ExConstructionToolStep[] steps = Stages[
      CurrentCompletedStage + 1
    ].ToolSteps;
    return steps[Math.Min(StepsPaid, steps.Length - 1)];
  }

  private void BuildStage() {
    CurrentCompletedStage++;
    StepsPaid = 0;
    foreach ((long id, ConstructionHold other) in holds) {
      other.Clear(
        api.World.GetEntityById(id) is EntityAgent agent
          ? new EntityCraftEffects(agent)
          : null
      );
    }
    holds.Clear();
  }

  private void GiveReturns(EntityAgent byEntity) {
    if (
      CreativeInstant(byEntity)
      || (byEntity as EntityPlayer)?.Player is not { } player
    )
      return;
    foreach (ItemStack stack in ResolveReturns(CurrentCompletedStage)) {
      if (player.InventoryManager.TryGiveItemstack(stack, true))
        continue;
      api.World.SpawnItemEntity(
        stack,
        positionForSound?.Invoke() ?? player.Entity.Pos.XYZ
      );
    }
  }

  // Stacks of stage's returnStacks with the stored wildcards filled; one that does not resolve is
  // left out.
  private List<ItemStack> ResolveReturns(int stage) {
    var list = new List<ItemStack>();
    foreach (var ingredient in Stages[stage].ReturnStacks ?? []) {
      var resolved = ingredient.Clone();
      foreach (var wc in StoredWildCards)
        resolved.FillPlaceHolder(wc.Key, wc.Value);
      if (
        resolved.Resolve(
          api.World,
          $"Return stack for construction stage {stage} on {codeForErrorLogging}"
        )
      )
        list.Add(resolved.ResolvedItemStack.Clone());
    }
    return list;
  }

  private static bool CreativeInstant(EntityAgent byEntity) =>
    (byEntity as EntityPlayer)?.Player is { } player
    && player.WorldData.CurrentGameMode == EnumGameMode.Creative
    && byEntity.Controls.CtrlKey;

  /// <summary>Pays the next stage by a plain right-click.</summary>
  /// <returns>False when construction is complete, the stage needs a tool (see
  /// <see cref="NeedsTool"/>) or its materials are not in the hotbar.</returns>
  public bool OnInteract(EntityAgent byEntity, ItemSlot handslot) {
    if (CurrentCompletedStage >= Stages.Length - 1 || NeedsTool(byEntity))
      return false;
    if (!TryConsumeIngredients(byEntity, handslot))
      return false;
    if (CurrentCompletedStage < Stages.Length - 1) {
      BuildStage();
      GiveReturns(byEntity);
    }
    return true;
  }

  /// <summary>Whether a hold begun by <see cref="BeginHold"/> is in progress for any player.</summary>
  public bool Holding => holds.Values.Any(h => h.Active);

  /// <summary>Whether a hold begun by <see cref="BeginHold"/> is in progress for
  /// <paramref name="byEntity"/>.</summary>
  /// <param name="byEntity">The player's entity.</param>
  public bool IsHolding(EntityAgent byEntity) =>
    holds.TryGetValue(byEntity.EntityId, out ConstructionHold? hold)
    && hold.Active;

  /// <summary>Starts paying the next tool step of the next stage. On a client a refusal shows the player the
  /// tool or the material that is missing; on the server it shows nothing.</summary>
  /// <param name="byEntity">The player's entity; its main hand must hold the current step's tool and its
  /// hotbar the stage's materials.</param>
  /// <returns>False, and no hold, when the stage names no tool, the main hand holds another stack, or
  /// the hotbar lacks a material. Hits the same player counted on this step by an earlier hold
  /// stay.</returns>
  public bool BeginHold(EntityAgent byEntity) {
    if (!NeedsTool(byEntity))
      return false;
    ExConstructionToolStep step = CurrentStep();
    ItemSlot hand = byEntity.RightHandItemSlot;
    if (!HoldsTool(step, hand)) {
      RefuseTool(byEntity, step);
      return false;
    }
    if (!TryConsumeIngredients(byEntity, hand, commit: false))
      return false;
    if (!holds.TryGetValue(byEntity.EntityId, out ConstructionHold? hold))
      holds[byEntity.EntityId] = hold = new ConstructionHold();
    hold.Begin(CurrentCompletedStage + 1, StepsPaid);
    return true;
  }

  /// <summary>Carries the hold <see cref="BeginHold"/> began to <paramref name="secondsUsed"/>. The
  /// server counts a hit at each finished swing of the step's animation and plays its strike sound;
  /// the hit that reaches the step's count wears the tool as a craft step does, and when the step is the
  /// stage's last it takes the materials from the hotbar and builds the stage. A client swings the
  /// animation alone and counts no step; the server's count reaches it with the block entity.</summary>
  /// <param name="secondsUsed">Seconds since the hold began, as the game passes them.</param>
  /// <param name="byEntity">The player's entity.</param>
  /// <returns><see cref="StageHoldProgress.Idle"/> when no hold is in progress for the player, the main
  /// hand no longer holds the tool or the materials are gone; hits counted stay in the first two
  /// cases.</returns>
  public StageHoldProgress StepHold(float secondsUsed, EntityAgent byEntity) {
    if (
      !holds.TryGetValue(byEntity.EntityId, out ConstructionHold? hold)
      || !hold.Active
      || CurrentCompletedStage >= Stages.Length - 1
    )
      return StageHoldProgress.Idle;
    ExConstructionToolStep[] steps = Stages[
      CurrentCompletedStage + 1
    ].ToolSteps;
    ExConstructionToolStep step = CurrentStep();
    ItemSlot hand = byEntity.RightHandItemSlot;
    bool client = api.Side == EnumAppSide.Client;
    ICraftEffects effects = client
      ? new AnimationOnly(new EntityCraftEffects(byEntity))
      : new EntityCraftEffects(byEntity);
    if (!HoldsTool(step, hand)) {
      StopHold(byEntity);
      return StageHoldProgress.Idle;
    }

    CraftToolDefault? tool = CraftSequenceRegistry.Shared.ToolDefault(
      hand.Itemstack.Collectible.Code.ToString()
    );
    if (!hold.Advance(secondsUsed, step.Step, tool, effects))
      return StageHoldProgress.Working;

    hold.Clear(effects);
    holds.Remove(byEntity.EntityId);
    if (client)
      return StageHoldProgress.Idle;
    if (StepsPaid < steps.Length - 1) {
      CraftToolWear.Apply(hand, api.World.Rand);
      StepsPaid++;
      return StageHoldProgress.Stepped;
    }
    if (!TryConsumeIngredients(byEntity, hand))
      return StageHoldProgress.Idle;
    CraftToolWear.Apply(hand, api.World.Rand);
    BuildStage();
    GiveReturns(byEntity);
    return StageHoldProgress.Built;
  }

  /// <summary>Ends the hold the player let go of: the swing in progress stops and the hits counted
  /// stay. Does nothing when no hold is in progress for the player.</summary>
  /// <param name="byEntity">The player's entity.</param>
  public void StopHold(EntityAgent byEntity) {
    if (
      !holds.TryGetValue(byEntity.EntityId, out ConstructionHold? hold)
      || !hold.Active
    )
      return;
    hold.Release(new EntityCraftEffects(byEntity));
    if (hold.Struck == 0)
      holds.Remove(byEntity.EntityId);
  }

  private static bool HoldsTool(ExConstructionToolStep step, ItemSlot hand) =>
    hand.Itemstack is { } held
    && WildcardUtil.Match(step.Tool, held.Collectible.Code.ToString());

  private List<CollectibleObject> ToolCollectibles(string pattern) =>
    ToolCollectibles(api.World, pattern);

  private static List<CollectibleObject> ToolCollectibles(
    IWorldAccessor world,
    string pattern
  ) {
    var tools = new List<CollectibleObject>();
    foreach (CollectibleObject collectible in world.Collectibles)
      if (
        collectible?.Code != null
        && WildcardUtil.Match(pattern, collectible.Code.ToString())
      )
        tools.Add(collectible);
    return tools;
  }

  private void RefuseTool(EntityAgent byEntity, ExConstructionToolStep step) {
    if (
      (byEntity as EntityPlayer)?.Player is not IClientPlayer
      || api is not ICoreClientAPI capi
    )
      return;
    List<CollectibleObject> tools = ToolCollectibles(step.Tool!);
    capi.TriggerIngameError(
      this,
      "missingtool",
      Lang.Get(
        "exlib:ingameerror-construction-missingtool",
        ToolKindName(step.Tool!)
      )
    );
  }

  /// <summary>Names a tool pattern by its kind: the first dash-separated word of the code path,
  /// looked up as construction-toolkind-{kind} in the pattern's domain (exlib for game). Falls back
  /// to the name of the first matching tool, then to the pattern itself.</summary>
  private string ToolKindName(string pattern) =>
    ToolKindName(api.World, pattern);

  internal static string ToolKindName(IWorldAccessor world, string pattern) {
    int colon = pattern.IndexOf(':');
    string domain = colon < 0 ? "game" : pattern[..colon];
    string path = pattern[(colon + 1)..];
    int dash = path.IndexOf('-');
    string kind = dash < 0 ? path : path[..dash];
    string key =
      $"{(domain == "game" ? "exlib" : domain)}:construction-toolkind-{kind}";
    if (Lang.HasTranslation(key))
      return Lang.Get(key);
    List<CollectibleObject> tools = ToolCollectibles(world, pattern);
    return tools.Count == 0 ? pattern : new ItemStack(tools[0]).GetName();
  }

  internal static string IngredientName(
    IWorldAccessor world,
    ExConstructionIngredient ing
  ) {
    if (!ing.MatchesByPattern)
      return ing.ResolvedItemStack.GetName();
    if (ing.Name != null)
      return Lang.Get(ing.Name);
    CollectibleObject[] matching = ConstructionHints.Matching(world, ing);
    return matching.Length > 0
      ? new ItemStack(matching[0]).GetName()
      : ing.Code.ToString();
  }

  internal static string ExactName(
    IWorldAccessor world,
    ExConstructionIngredient ing
  ) {
    CollectibleObject? found =
      ing.Type == EnumItemClass.Block
        ? world.GetBlock(ing.Code)
        : world.GetItem(ing.Code);
    return found == null ? ing.Code.ToString() : new ItemStack(found).GetName();
  }

  /// <summary>Appends what the construction has reached and what its next stage wants: the stage
  /// reached of the required stages (the payable ones without an optional last), then each remaining
  /// ingredient with its count (stored wildcards filled) and one tool line per tool step not yet paid.
  /// Appends nothing once every required stage is built, or when there is none. A stage that wants
  /// nothing adds only the first line. The stage definitions are not changed.</summary>
  /// <param name="world">The world that resolves the ingredients and lists the tools.</param>
  /// <param name="dsc">The block info text to append lines to.</param>
  public void AppendStageInfo(IWorldAccessor world, StringBuilder dsc) {
    int wanted = Stages.Length - 1;
    if (wanted > 0 && Stages[wanted].Optional)
      wanted--;
    if (wanted < 1 || CurrentCompletedStage >= wanted)
      return;
    dsc.AppendLine(
      Lang.Get(
        ExlibLang.ConstructionInfoUnfinished,
        CurrentCompletedStage,
        wanted
      )
    );
    ExConstructionStage next = Stages[CurrentCompletedStage + 1];
    ExConstructionIngredient[] stacks = next.RequireStacks ?? [];
    ExConstructionToolStep[] steps = next.ToolSteps;
    if (stacks.Length == 0 && steps.Length == 0)
      return;
    dsc.AppendLine(Lang.Get(ExlibLang.ConstructionInfoNext));
    foreach (ExConstructionIngredient required in stacks) {
      ExConstructionIngredient ing = required.Clone();
      foreach (var wc in StoredWildCards)
        ing.FillPlaceHolder(wc.Key, wc.Value);
      string name = ing.MatchesByPattern
        ? IngredientName(world, ing)
        : ExactName(world, ing);
      dsc.AppendLine(
        Lang.Get(ExlibLang.ConstructionInfoStack, ing.Quantity, name)
      );
    }
    for (int i = StepsPaid; i < steps.Length; i++)
      dsc.AppendLine(
        Lang.Get(ExlibLang.ConstructionInfoTool, ToolKindName(steps[i].Tool!))
      );
  }

  private sealed class AnimationOnly(ICraftEffects inner) : ICraftEffects {
    public void StartAnimation(string animation) =>
      inner.StartAnimation(animation);

    public void StopAnimation(string animation) =>
      inner.StopAnimation(animation);

    public void Strike(string sound) { }
  }

  /// <summary>The shape elements completed so far, as "elem/*" selectors for the tesselator.</summary>
  public string[] getShapeElements() {
    var set = new HashSet<string>();
    for (int i = 0; i <= CurrentCompletedStage; i++) {
      var stage = Stages[i];
      if (stage.AddElements != null)
        foreach (var e in stage.AddElements)
          set.Add(e + "/*");
      if (stage.RemoveElements != null)
        foreach (var e in stage.RemoveElements)
          set.Remove(e + "/*");
    }
    return new List<string>(set).ToArray();
  }

  /// <summary>The materials of every completed stage, inclusive of the last built, each ingredient
  /// resolved with the stored variants and its stack size scaled by <paramref name="dropRatio"/>
  /// and rounded at random. What a built stage's <see cref="ExConstructionStage.ReturnStacks"/>
  /// gave back is taken off the matching stacks first, so a stack wholly given back is left
  /// out.</summary>
  /// <param name="dropRatio">The fraction of each stack returned, 0..1.</param>
  /// <param name="rnd">The rounding source; required, a null one fails on the first stack.</param>
  /// <returns>The stacks, empty below stage 1. An ingredient that does not resolve is
  /// left out.</returns>
  /// <exception cref="NullReferenceException"><paramref name="rnd"/> is null and a stack is
  /// returned.</exception>
  [MethodImpl(MethodImplOptions.NoInlining)]
  public ItemStack[] GetDrops(float dropRatio = 1f, Random? rnd = null) =>
    GetDropsLosing(dropRatio, rnd, null);

  // lost: whether a returned stack's resolved code is scaled by dropRatio; null scales every stack,
  // and a stack it rejects is returned at its full size.
  internal ItemStack[] GetDropsLosing(
    float dropRatio,
    Random? rnd,
    System.Func<string, bool>? lost
  ) {
    if (CurrentCompletedStage < 1)
      return Array.Empty<ItemStack>();

    var list = new List<ItemStack>();
    for (int i = 0; i <= CurrentCompletedStage; i++) {
      var stage = Stages[i];
      if (stage.RequireStacks == null)
        continue;
      foreach (var ingredient in stage.RequireStacks) {
        var resolved = ingredient.Clone();
        foreach (var wc in StoredWildCards)
          resolved.FillPlaceHolder(wc.Key, wc.Value);
        if (resolved.StoreWildCard != null) {
          if (
            !StoredWildCards.TryGetValue(
              resolved.StoreWildCard,
              out string? stored
            )
          )
            continue;
          resolved.Code.Path = resolved.Code.Path.Replace("*", stored);
        }

        if (
          resolved.Resolve(
            api.World,
            $"Drop stack for construction stage {i} on {codeForErrorLogging}"
          )
        )
          list.Add(resolved.ResolvedItemStack.Clone());
      }
    }

    for (int i = 1; i <= CurrentCompletedStage; i++)
      foreach (ItemStack given in ResolveReturns(i))
        foreach (ItemStack held in list) {
          int take = Math.Min(held.StackSize, given.StackSize);
          if (take <= 0 || !held.Collectible.Code.Equals(given.Collectible.Code))
            continue;
          held.StackSize -= take;
          given.StackSize -= take;
        }
    list.RemoveAll(stack => stack.StackSize <= 0);

    foreach (ItemStack stack in list)
      if (lost == null || lost(stack.Collectible.Code.ToString()))
        stack.StackSize = GameMath.RoundRandom(
          rnd,
          stack.StackSize * dropRatio
        );
    return list.ToArray();
  }

  private bool TryConsumeIngredients(
    EntityAgent byEntity,
    ItemSlot handslot,
    bool commit = true
  ) {
    var player = (byEntity as EntityPlayer)?.Player;
    if (player == null)
      return false;

    var stage = Stages[CurrentCompletedStage + 1];
    if (stage.RequireStacks == null)
      return true;

    var hotbar = player.InventoryManager.GetHotbarInventory();
    var toTake = new List<KeyValuePair<ItemSlot, int>>();
    var remaining = new List<ExConstructionIngredient>();
    foreach (var ing in stage.RequireStacks)
      remaining.Add(ing.Clone());

    var newWildcards = new Dictionary<string, string>();
    bool creativeInstant = CreativeInstant(byEntity);

    foreach (var ing in remaining) {
      foreach (var wc in StoredWildCards)
        ing.FillPlaceHolder(wc.Key, wc.Value);
      if (
        !ing.Resolve(
          api.World,
          $"Require stack for construction stage on {codeForErrorLogging}"
        ) && !ing.MatchesByPattern
      )
        return false;
    }

    foreach (var slot in hotbar) {
      if (slot.Empty)
        continue;
      if (remaining.Count == 0)
        break;
      for (int k = 0; k < remaining.Count; k++) {
        var ing = remaining[k];
        if (
          !creativeInstant && ing.SatisfiesAsIngredient(slot.Itemstack, false)
        ) {
          int num = Math.Min(ing.Quantity, slot.Itemstack.StackSize);
          toTake.Add(new KeyValuePair<ItemSlot, int>(slot, num));
          ing.Quantity -= num;
          if (ing.Quantity <= 0) {
            remaining.RemoveAt(k);
            k--;
            if (ing.StoreWildCard != null)
              newWildcards[ing.StoreWildCard] = slot.Itemstack
                .Collectible
                .Variant[ing.StoreWildCard];
          }
        } else if (creativeInstant && ing.StoreWildCard != null) {
          newWildcards["wood"] = "oak";
          newWildcards["metal"] = "iron";
          if (ing.AllowedVariants is { Length: > 0 })
            newWildcards.TryAdd(ing.StoreWildCard, ing.AllowedVariants[0]);
        }
      }
    }

    if (!creativeInstant && remaining.Count > 0) {
      var ing = remaining[0];
      if (player is IClientPlayer && player.Entity.Api is ICoreClientAPI capi)
        capi.TriggerIngameError(
          this,
          "missingstack",
          Lang.Get(
            "ingameerror-missingstack",
            ing.Quantity,
            IngredientName(api.World, ing)
          )
        );
      return false;
    }

    if (!commit)
      return true;

    foreach (var wc in newWildcards)
      StoredWildCards[wc.Key] = wc.Value;

    if (!creativeInstant) {
      bool soundPlayed = false;
      foreach (var take in toTake) {
        if (
          !soundPlayed
          && PlaceSound(take.Key.Itemstack) is { } sound
          && positionForSound?.Invoke() is { } at
        ) {
          soundPlayed = true;
          MachineSound.Play(api.World, sound, at.X, at.Y, at.Z, player);
        }
        take.Key.TakeOut(take.Value);
        take.Key.MarkDirty();
      }
    }
    return true;
  }

  private static AssetLocation? PlaceSound(ItemStack stack) {
    AssetLocation? sound = null;
    if (stack.Block != null)
#if GAME_GE_1_22
      sound = stack.Block.Sounds?.Place.Location;
#else
      sound = stack.Block.Sounds?.Place;
#endif
    return sound
      ?? stack
        .Collectible.GetBehavior<CollectibleBehaviorGroundStorable>()
        ?.StorageProps?.PlaceRemoveSound?.Clone()
        .WithPathPrefixOnce("sounds/");
  }

  public void ToTreeAttributes(ITreeAttribute tree) {
    var wildcards = new TreeAttribute();
    foreach (var wc in StoredWildCards)
      wildcards[wc.Key] = new StringAttribute(wc.Value);
    tree["wildcards"] = wildcards;
    tree.SetInt("currentStage", CurrentCompletedStage);
    tree.SetInt("stepsPaid", StepsPaid);
  }

  public void FromTreeAttributes(ITreeAttribute tree) {
    StoredWildCards.Clear();
    if (tree["wildcards"] is TreeAttribute wildcards)
      foreach (var entry in wildcards)
        if (entry.Value is StringAttribute s)
          StoredWildCards[entry.Key] = s.value;
    CurrentCompletedStage = tree.GetInt("currentStage", 0);
    StepsPaid = tree.GetInt("stepsPaid", 0);
  }

  private WorldInteraction[]? hint;
  private ExConstructionStage[]? hintStages;
  private int hintNextStage = -1;
  private int hintStepsPaid = -1;
  private readonly Dictionary<string, string> hintWildCards = new();

  /// <summary>The build-material hover help for the next stage.</summary>
  /// <returns>One interaction per required ingredient listing the stacks that satisfy it, a single
  /// stack-less interaction when the stage requires nothing, or null when construction is
  /// complete, the next stage is <see cref="ExConstructionStage.Optional"/> or an ingredient does not
  /// resolve. The last answer is kept while the stages, the next stage and the stored variants
  /// are unchanged, and the world is scanned once per distinct filled ingredient. The arrays are
  /// shared; callers do not mutate them.</returns>
  public WorldInteraction[]? GetInteractionHelp() {
    int next = CurrentCompletedStage + 1;
    if (next >= Stages.Length || Stages[next].Optional)
      return null;
    if (
      hintStages == Stages
      && hintNextStage == next
      && hintStepsPaid == StepsPaid
      && SameWildCards(hintWildCards, StoredWildCards)
    )
      return hint;

    hint = BuildInteractionHelp(Stages[next]);
    hintStages = Stages;
    hintNextStage = next;
    hintStepsPaid = StepsPaid;
    hintWildCards.Clear();
    foreach (var wc in StoredWildCards)
      hintWildCards[wc.Key] = wc.Value;
    return hint;
  }

  private static bool SameWildCards(
    Dictionary<string, string> a,
    Dictionary<string, string> b
  ) {
    if (a.Count != b.Count)
      return false;
    foreach (var wc in b)
      if (!a.TryGetValue(wc.Key, out var value) || value != wc.Value)
        return false;
    return true;
  }

  private WorldInteraction[]? BuildInteractionHelp(ExConstructionStage stage) {
    var list = new List<WorldInteraction>();
    if (stage.ToolSteps.Length > 0) {
      var tools = ToolCollectibles(CurrentStep().Tool!)
        .Select(t => new ItemStack(t))
        .ToArray();
      list.Add(
        new WorldInteraction {
          ActionLangCode = "exlib:rcc-hold-tool",
          Itemstacks = tools,
          GetMatchingStacks = (wi, bs, es) => tools,
          MouseButton = EnumMouseButton.Right,
        }
      );
    }
    foreach (var required in stage.RequireStacks ?? []) {
      var ingredient = required.Clone();
      foreach (var wc in StoredWildCards)
        ingredient.FillPlaceHolder(wc.Key, wc.Value);
      if (
        !ingredient.Resolve(
          api.World,
          $"Interaction help on {codeForErrorLogging}"
        )
      )
        return null;

      var collectibles = ConstructionHints.Matching(api.World, ingredient);
      var matching = new ItemStack[collectibles.Length];
      for (int i = 0; i < matching.Length; i++)
        matching[i] = new ItemStack(collectibles[i], ingredient.Quantity);
      list.Add(
        new WorldInteraction {
          ActionLangCode = stage.ActionLangCode,
          Itemstacks = matching,
          GetMatchingStacks = (wi, bs, es) => matching,
          MouseButton = EnumMouseButton.Right,
        }
      );
    }
    if (list.Count == 0)
      list.Add(
        new WorldInteraction {
          ActionLangCode = stage.ActionLangCode,
          MouseButton = EnumMouseButton.Right,
        }
      );
    return list.ToArray();
  }
}
