// exlib's right-click construction subsystem, compiled on every game version.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using ExpandedLib.Catalogues;
using ExpandedLib.Machines;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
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
/// optionally the tools in hand for the click that pays it.</summary>
public class ExConstructionStage {
  /// <summary>The stage's name, unique in its construction, by which the block's layout refers to it; null
  /// for a block with no layout.</summary>
  public string? Name;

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
  /// for a stage paid with any hand. The click pays the stage and wears the tool once.</summary>
  public string? Tool;

  /// <summary>Item code the off-hand stack must match, wildcards allowed; null for the default: any
  /// hammer when <see cref="Tool"/> is a chisel, otherwise nothing.</summary>
  public string? OffHandTool;

  /// <summary>Asset path of the sound played when the stage is paid with <see cref="Tool"/>; null for
  /// the material's place sound on a stage that takes material, and for the tool's
  /// <see cref="CraftToolDefault"/> on one that takes none or none with a place sound.</summary>
  public string? Sound;

  /// <summary>A fitting the construction can do without: the block info and the help never ask for it,
  /// and it is paid as any other stage. Only the last stage takes it, never stage 0. Until it is paid,
  /// <see cref="ExRightClickConstructable.IsComplete"/> stays false.</summary>
  public bool Optional;

  /// <summary>The stage whose payment turns the host's latched ports live. Paying it bills one
  /// key per unkeyed fixed shaft end those ports meet; a creative player is never billed and the
  /// ends record free.</summary>
  public bool OpensPorts;

  [JsonExtensionData]
  internal Dictionary<string, JToken>? Unread;
}

/// <summary>A required material for a stage; <see cref="StoreWildCard"/> records the chosen
/// variant so later stages and drops resolve to the same one.</summary>
public class ExConstructionIngredient : CraftingRecipeIngredient {
  /// <summary>The variant group of the paid stack that is read as the chosen variant, and the key
  /// it is stored under unless <see cref="StoreAs"/> names another.</summary>
  public string? StoreWildCard;

  /// <summary>The key the chosen variant is stored under, for a <c>{key}</c> in later stages and
  /// drops. Needed when the paid stack's variant group and the key differ; null stores it under
  /// <see cref="StoreWildCard"/>.</summary>
  public string? StoreAs;

  internal string? StoredKey => StoreAs ?? StoreWildCard;

  /// <summary>Whether <see cref="CraftingRecipeIngredient.Code"/> is an any-of pattern: <c>@</c>
  /// then a regex over the whole code with its domain, <c>@(game:a|game:b-.*)</c>, as vanilla's
  /// <c>WildcardUtil</c> reads it. Such an ingredient is paid by any one code the pattern matches
  /// and stores the paid code whole under <see cref="StoreAs"/>.</summary>
  internal bool IsAnyOf => Code?.ToString().StartsWith('@') == true;

  /// <summary>Whether <paramref name="stack"/> satisfies the ingredient, an any-of pattern
  /// included.</summary>
  internal bool Accepts(ItemStack stack, bool checkStackSize = true) =>
    !IsAnyOf
      ? base.SatisfiesAsIngredient(stack, checkStackSize)
      : stack?.Collectible != null
        && Type == stack.Class
        && WildcardUtil.Match(
          Code!.ToString(),
          stack.Collectible.Code.ToString()
        )
        && (!checkStackSize || stack.StackSize >= Quantity);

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
    {
      ingredient.StoreWildCard = StoreWildCard;
      ingredient.StoreAs = StoreAs;
    }
  }

  public override bool SatisfiesAsIngredient(
    ItemStack inputStack,
    bool checkStackSize = true
  ) => Accepts(inputStack, checkStackSize);

  internal bool MatchesByPattern =>
    IsAnyOf || MatchingType != EnumRecipeMatchType.Exact;
#else
  // Base Clone() is non-virtual in the legacy API; hidden here with a derived-typed clone.
  public new ExConstructionIngredient Clone() {
    var c = CloneTo<ExConstructionIngredient>();
    c.StoreWildCard = StoreWildCard;
    c.StoreAs = StoreAs;
    return c;
  }

  internal bool MatchesByPattern => IsAnyOf || IsWildCard;
#endif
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

  /// <summary>Extra ingredients a stage bills beside its <see cref="ExConstructionStage.RequireStacks"/>,
  /// asked for the next stage on every payment, info and help; null or an empty answer bills nothing.
  /// A missing extra refuses the stage as a missing material does.</summary>
  internal System.Func<
    ExConstructionStage,
    ExConstructionIngredient[]
  >? ExtraStacks;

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
  /// <remarks>A <see cref="CurrentCompletedStage"/> past the last stage, from a save made under a
  /// longer table, is set to the last stage and logged as a warning.</remarks>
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
    for (int i = 0; i < Stages.Length; i++) {
      ExConstructionStage stage = Stages[i];
      if (stage.Tool == "" || stage.OffHandTool == "")
        throw new InvalidOperationException(
          $"{codeForErrorLogging}: stage {i} names an empty "
            + (stage.Tool == "" ? "tool" : "offHandTool")
            + ", a stage names the item code or leaves the key out."
        );
      if (stage.Tool == null && stage.OffHandTool != null)
        api.Logger.Error(
          $"{codeForErrorLogging}: stage {i} sets offHandTool '{stage.OffHandTool}' with no tool, so nothing reads it."
        );
      foreach (
        (string key, string? pattern) in new[]
        {
          ("tool", stage.Tool),
          ("offHandTool", stage.OffHandTool),
        }
      )
        if (pattern != null && ToolCollectibles(pattern).Count == 0)
          api.Logger.Error(
            $"{codeForErrorLogging}: stage {i} {key} '{pattern}' matches no item."
          );
      if (stage.Unread is { } unread)
        foreach (string key in new[] { "steps", "hits" })
          if (unread.ContainsKey(key))
            api.Logger.Error(
              $"{codeForErrorLogging}: stage {i} sets '{key}', which is no longer read: "
                + "a stage is paid by one click with one 'tool' and one 'offHandTool'."
            );
    }
    ClampStage();
  }

  // A stage read past the end of the table is the last one built; below 0 is stage 0. Leaves the
  // stage as read while no table is bound.
  private void ClampStage() {
    if (Stages.Length == 0)
      return;
    int read = CurrentCompletedStage;
    CurrentCompletedStage = Math.Clamp(read, 0, Stages.Length - 1);
    if (read > CurrentCompletedStage)
      api?.Logger.Warning(
        $"{codeForErrorLogging}: saved stage {read} is past the last stage {CurrentCompletedStage}, read as the last."
      );
  }

  internal bool NextStageOpensPorts =>
    CurrentCompletedStage < Stages.Length - 1
    && Stages[CurrentCompletedStage + 1].OpensPorts;

  internal bool NextStageNamesTool =>
    CurrentCompletedStage < Stages.Length - 1
    && Stages[CurrentCompletedStage + 1].Tool != null;

  private void BuildStage() => CurrentCompletedStage++;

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

  /// <summary>Pays the next stage by a click: the tool the stage names in the main hand, the off-hand
  /// tool it wants, then the materials from the hotbar, the held slot first, checked in that order. A
  /// paid stage wears the main-hand tool by one roll on the server and plays its sound. A creative player
  /// holding Ctrl needs no tool and no materials, wears nothing and plays nothing.</summary>
  /// <remarks>The sound is the stage's own; without one, a stage that takes material plays the place
  /// sound of the first material that has one (its own, else its <see cref="CraftPlaceDefault"/>).
  /// A stage that takes none, or none with a place sound, plays the tool's default sound, and one
  /// that names no tool plays vanilla's build sound. The off-hand tool is
  /// <see cref="ExConstructionStage.OffHandTool"/>; a stage whose tool is a chisel and names none wants
  /// any hammer there. The off-hand tool wears nothing. On a client a
  /// refusal shows the player the tool or the material that is missing; on the server it shows
  /// nothing.</remarks>
  /// <param name="byEntity">The player's entity.</param>
  /// <param name="handslot">The main-hand slot.</param>
  /// <returns>False when construction is complete, the main hand or the off hand does not hold what
  /// the stage names, or the hotbar lacks a material; nothing is taken then.</returns>
  public bool OnInteract(EntityAgent byEntity, ItemSlot handslot) {
    if (CurrentCompletedStage >= Stages.Length - 1)
      return false;
    ExConstructionStage stage = Stages[CurrentCompletedStage + 1];
    bool instant = CreativeInstant(byEntity);
    if (!instant && stage.Tool != null) {
      if (!HoldsTool(stage.Tool, handslot)) {
        RefuseTool(byEntity, stage.Tool);
        return false;
      }
      if (
        WantsOffHand(stage, handslot.Itemstack.Collectible)
        && !HoldsOffHand(stage.OffHandTool, byEntity)
      ) {
        RefuseOffHand(byEntity, stage.OffHandTool ?? HammerPattern);
        return false;
      }
    }
    if (!TryConsumeIngredients(byEntity, handslot, out List<ItemStack> taken))
      return false;
    if (
      !instant
      && PaidSound(
        stage,
        handslot.Itemstack?.Collectible.Code.ToString(),
        taken
      )
        is { } sound
      && positionForSound?.Invoke() is { } at
    )
      MachineSound.Play(
        api.World,
        sound,
        at.X,
        at.Y,
        at.Z,
        (byEntity as EntityPlayer)?.Player
      );
    if (!instant && stage.Tool != null && api.Side == EnumAppSide.Server)
      CraftToolWear.Apply(handslot, api.World.Rand);
    BuildStage();
    GiveReturns(byEntity);
    return true;
  }

  internal bool NextStageTakes(ItemStack held) {
    if (CurrentCompletedStage >= Stages.Length - 1)
      return false;
    ExConstructionStage stage = Stages[CurrentCompletedStage + 1];
    if (stage.Tool != null || stage.RequireStacks == null)
      return false;
    foreach (ExConstructionIngredient required in stage.RequireStacks) {
      ExConstructionIngredient ingredient = required.Clone();
      foreach (var wc in StoredWildCards)
        ingredient.FillPlaceHolder(wc.Key, wc.Value);
      if (
        (
          ingredient.Resolve(
            api.World,
            $"Held stack check on {codeForErrorLogging}"
          ) || ingredient.MatchesByPattern
        ) && ingredient.Accepts(held, false)
      )
        return true;
    }
    return false;
  }

  private static bool HoldsTool(string pattern, ItemSlot hand) =>
    hand.Itemstack is { } held
    && WildcardUtil.Match(pattern, held.Collectible.Code.ToString());

  private const string HammerPattern = "game:hammer-*";

  private static bool WantsOffHand(
    ExConstructionStage stage,
    CollectibleObject tool
  ) => stage.OffHandTool != null || tool.Tool == EnumTool.Chisel;

  // A null pattern is the chisel's default, any hammer.
  private static bool HoldsOffHand(string? pattern, EntityAgent byEntity) =>
    byEntity.LeftHandItemSlot?.Itemstack is { } held
    && (
      pattern == null
        ? held.Collectible.Tool == EnumTool.Hammer
        : WildcardUtil.Match(pattern, held.Collectible.Code.ToString())
    );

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

  private void RefuseTool(EntityAgent byEntity, string pattern) =>
    Refuse(
      byEntity,
      "missingtool",
      Lang.Get(
        "exlib:ingameerror-construction-missingtool",
        ToolKindName(pattern)
      )
    );

  private void RefuseOffHand(EntityAgent byEntity, string pattern) =>
    Refuse(
      byEntity,
      "missingoffhand",
      Lang.Get(
        "exlib:ingameerror-construction-missingoffhand",
        ToolKindName(pattern)
      )
    );

  private void Refuse(EntityAgent byEntity, string code, string message) {
    if (
      (byEntity as EntityPlayer)?.Player is IClientPlayer
      && api is ICoreClientAPI capi
    )
      capi.TriggerIngameError(this, code, message);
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

  // An ingredient not yet resolved has no match type, so its code decides.
  internal static bool IsPattern(ExConstructionIngredient ing) =>
    ing.MatchesByPattern || ing.Code.Path.Contains('*');

  internal static string IngredientName(
    IWorldAccessor world,
    ExConstructionIngredient ing
  ) {
    if (!IsPattern(ing))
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
  /// ingredient with its count (stored wildcards filled), the tool and the off-hand tool. Appends
  /// nothing once every required stage is built, or when there is none. A stage that wants nothing
  /// adds only the first line. The stage definitions are not changed.</summary>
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
    ExConstructionIngredient[] keys = ExtraStacks?.Invoke(next) ?? [];
    if (stacks.Length == 0 && keys.Length == 0 && next.Tool == null)
      return;
    dsc.AppendLine(Lang.Get(ExlibLang.ConstructionInfoNext));
    foreach (ExConstructionIngredient required in stacks) {
      ExConstructionIngredient ing = required.Clone();
      foreach (var wc in StoredWildCards)
        ing.FillPlaceHolder(wc.Key, wc.Value);
      string name = IsPattern(ing)
        ? IngredientName(world, ing)
        : ExactName(world, ing);
      dsc.AppendLine(
        Lang.Get(ExlibLang.ConstructionInfoStack, ing.Quantity, name)
      );
    }
    foreach (ExConstructionIngredient key in keys)
      dsc.AppendLine(
        Lang.Get(
          ExlibLang.ConstructionInfoKey,
          key.Quantity,
          ExactName(world, key)
        )
      );
    if (next.Tool != null)
      dsc.AppendLine(
        Lang.Get(ExlibLang.ConstructionInfoTool, ToolKindName(next.Tool))
      );
    if (OffHandName(api.World, next) is { } offHand)
      dsc.AppendLine(Lang.Get(ExlibLang.ConstructionInfoOffhand, offHand));
  }

  // The off-hand tool a stage wants by kind name: its own, else the hammer of a chisel stage.
  internal static string? OffHandName(
    IWorldAccessor world,
    ExConstructionStage stage
  ) =>
    stage.OffHandTool != null ? ToolKindName(world, stage.OffHandTool)
    : stage.Tool != null
    && ToolCollectibles(world, stage.Tool).Any(c => c.Tool == EnumTool.Chisel)
      ? ToolKindName(world, HammerPattern)
    : null;

  /// <summary>The shape elements completed so far, as "elem/*" selectors for the tesselator.</summary>
  public string[] getShapeElements() =>
    ShapeElementsThrough(Stages, CurrentCompletedStage);

  /// <summary>The shape elements of <paramref name="stages"/> 0 to <paramref name="last"/>, as "elem/*" selectors
  /// for the tesselator; a stage's removed elements leave what earlier stages added.</summary>
  /// <param name="stages">The stages of a construction.</param>
  /// <param name="last">The last stage counted, clamped to the stages.</param>
  /// <returns>The selectors in no order; empty for no stages.</returns>
  internal static string[] ShapeElementsThrough(
    ExConstructionStage[] stages,
    int last
  ) {
    var set = new HashSet<string>();
    for (int i = 0; i <= Math.Min(last, stages.Length - 1); i++) {
      var stage = stages[i];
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
        if (resolved.StoredKey != null) {
          if (
            !StoredWildCards.TryGetValue(resolved.StoredKey, out string? stored)
          )
            continue;
          if (resolved.IsAnyOf)
            resolved.Code = new AssetLocation(stored);
          else
            resolved.Code.Path = resolved.Code.Path.Replace("*", stored);
        } else if (resolved.IsAnyOf)
          continue;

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
    out List<ItemStack> taken
  ) {
    taken = [];
    var player = (byEntity as EntityPlayer)?.Player;
    if (player == null)
      return false;

    var stage = Stages[CurrentCompletedStage + 1];
    ExConstructionIngredient[] extra = ExtraStacks?.Invoke(stage) ?? [];
    if (stage.RequireStacks == null && extra.Length == 0)
      return true;

    var hotbar = ConstructionPayment.PayingOrder(
      player.InventoryManager.GetHotbarInventory(),
      handslot
    );
    var toTake = new List<KeyValuePair<ItemSlot, int>>();
    var remaining = new List<ExConstructionIngredient>();
    foreach (var ing in stage.RequireStacks ?? [])
      remaining.Add(ing.Clone());
    remaining.AddRange(extra);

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
        if (!creativeInstant && ing.Accepts(slot.Itemstack, false)) {
          int given = toTake.Where(t => t.Key == slot).Sum(t => t.Value);
          int num = Math.Min(ing.Quantity, slot.Itemstack.StackSize - given);
          if (num <= 0)
            continue;
          toTake.Add(new KeyValuePair<ItemSlot, int>(slot, num));
          ing.Quantity -= num;
          if (ing.Quantity <= 0) {
            remaining.RemoveAt(k);
            k--;
            if (ing.StoreWildCard != null)
              newWildcards[ing.StoredKey!] = slot.Itemstack.Collectible.Variant[
                ing.StoreWildCard
              ];
            else if (ing.IsAnyOf && ing.StoreAs != null)
              newWildcards[ing.StoreAs] =
                slot.Itemstack.Collectible.Code.ToString();
          }
        } else if (creativeInstant && ing.StoreWildCard != null) {
          newWildcards["wood"] = "oak";
          newWildcards["metal"] = "iron";
          if (ing.AllowedVariants is { Length: > 0 })
            newWildcards.TryAdd(ing.StoredKey!, ing.AllowedVariants[0]);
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

    foreach (var wc in newWildcards)
      StoredWildCards[wc.Key] = wc.Value;

    if (!creativeInstant) {
      foreach (var take in toTake) {
        taken.Add(take.Key.Itemstack);
        take.Key.TakeOut(take.Value);
        take.Key.MarkDirty();
      }
    }
    return true;
  }

  /// <summary>The sound vanilla plays for a placed thing that names none of its own.</summary>
  internal static readonly AssetLocation DefaultBuildSound = new(
    "game:sounds/player/build"
  );

  /// <summary>The sound a paid stage plays: a tool stage's own <see cref="ExConstructionStage.Sound"/>;
  /// else the first <see cref="PlaceSound"/> among <paramref name="taken"/>, which a tool stage paying
  /// no <see cref="ExConstructionStage.RequireStacks"/> skips; else the held tool's
  /// <see cref="CraftToolDefault.Sound"/>, or <see cref="DefaultBuildSound"/> on a stage naming no tool.</summary>
  /// <param name="stage">The stage paid.</param>
  /// <param name="toolCode">The main-hand item's full code; null for an empty hand.</param>
  /// <param name="taken">The stacks the payment took, in the order taken.</param>
  /// <returns>Null when the stage names a tool whose default has no sound or none matches, and no
  /// material that counts has a place sound.</returns>
  internal static AssetLocation? PaidSound(
    ExConstructionStage stage,
    string? toolCode,
    IEnumerable<ItemStack> taken
  ) {
    if (stage.Tool != null && stage.Sound != null)
      return new AssetLocation(stage.Sound);
    if (stage.Tool == null || stage.RequireStacks is { Length: > 0 })
      foreach (ItemStack stack in taken)
        if (PlaceSound(stack) is { } placed)
          return placed;
    if (stage.Tool == null)
      return DefaultBuildSound;
    return
      CraftSequenceRegistry.Shared.ToolDefault(toolCode)?.Sound is { } sound
      ? new AssetLocation(sound)
      : null;
  }

  /// <summary>The place sound of <paramref name="stack"/>: its block's, else its ground-storable
  /// sound, else the <see cref="CraftPlaceDefault"/> its code matches; null when it has none.</summary>
  internal static AssetLocation? PlaceSound(ItemStack stack) {
    AssetLocation? sound = null;
    if (stack.Block != null)
#if GAME_GE_1_22
      sound = stack.Block.Sounds?.Place.Location;
#else
      sound = stack.Block.Sounds?.Place;
#endif
    sound ??= stack
      .Collectible.GetBehavior<CollectibleBehaviorGroundStorable>()
      ?.StorageProps?.PlaceRemoveSound?.Clone()
      .WithPathPrefixOnce("sounds/");
    return sound
      ?? (
        CraftSequenceRegistry
          .Shared.PlaceDefault(stack.Collectible.Code?.ToString())
          ?.Sound
          is { } fallback
          ? new AssetLocation(fallback)
          : null
      );
  }

  /// <summary>Rewrites each stored variant that is a full code <paramref name="code"/> replaces.</summary>
  /// <param name="code">The replacement of a stored code, or null for a value that is not a remapped code.</param>
  /// <returns>How many stored variants changed.</returns>
  internal int RelocateStored(System.Func<string, string?> code) {
    int changed = 0;
    foreach ((string key, string value) in StoredWildCards.ToArray())
      if (code(value) is { } replacement) {
        StoredWildCards[key] = replacement;
        changed++;
      }
    return changed;
  }

  public void ToTreeAttributes(ITreeAttribute tree) {
    var wildcards = new TreeAttribute();
    foreach (var wc in StoredWildCards)
      wildcards[wc.Key] = new StringAttribute(wc.Value);
    tree["wildcards"] = wildcards;
    tree.SetInt("currentStage", CurrentCompletedStage);
  }

  /// <summary>Reads the stored variants and the stage from the keys the game's construction writes.
  /// With a stage table bound, a stage past its last is read as the last and one below 0 as 0;
  /// before <see cref="LateInit(ExConstructionStage[], ICoreAPI, Func{Vec3d}, string)"/> the stage is
  /// kept as read and clamped there.</summary>
  /// <param name="tree">The saved or synced tree; a missing stage reads as 0.</param>
  public void FromTreeAttributes(ITreeAttribute tree) {
    StoredWildCards.Clear();
    if (tree["wildcards"] is TreeAttribute wildcards)
      foreach (var entry in wildcards)
        if (entry.Value is StringAttribute s)
          StoredWildCards[entry.Key] = s.value;
    CurrentCompletedStage = tree.GetInt("currentStage", 0);
    ClampStage();
  }

  private WorldInteraction[]? hint;
  private ExConstructionStage[]? hintStages;
  private int hintNextStage = -1;
  private int hintOwed = -1;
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
    int owed = (ExtraStacks?.Invoke(Stages[next]) ?? []).Sum(i => i.Quantity);
    if (
      hintStages == Stages
      && hintNextStage == next
      && hintOwed == owed
      && SameWildCards(hintWildCards, StoredWildCards)
    )
      return hint;

    hint = BuildInteractionHelp(Stages[next]);
    hintStages = Stages;
    hintNextStage = next;
    hintOwed = owed;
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
    if (stage.Tool != null) {
      ItemStack[] tools = ToolCollectibles(stage.Tool)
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
      ItemStack[] offHand = (
        stage.OffHandTool != null ? ToolCollectibles(stage.OffHandTool)
        : ToolCollectibles(stage.Tool).Any(c => c.Tool == EnumTool.Chisel)
          ? api
            .World.Collectibles.Where(c => c?.Tool == EnumTool.Hammer)
            .ToList()
        : []
      ).Select(t => new ItemStack(t)).ToArray();
      if (stage.OffHandTool != null || offHand.Length > 0)
        list.Add(
          new WorldInteraction {
            ActionLangCode = "exlib:rcc-offhand-tool",
            Itemstacks = offHand,
            GetMatchingStacks = (wi, bs, es) => offHand,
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
    ExConstructionIngredient[] keys = ExtraStacks?.Invoke(stage) ?? [];
    if (keys.Length > 0) {
      var fasteners = new List<ItemStack>();
      foreach (ExConstructionIngredient key in keys)
        if (api.World.GetItem(key.Code) is { } item)
          fasteners.Add(new ItemStack(item, key.Quantity));
      ItemStack[] keyStacks = [.. fasteners];
      list.Add(
        new WorldInteraction {
          ActionLangCode = "exlib:rcc-key",
          Itemstacks = keyStacks,
          GetMatchingStacks = (wi, bs, es) => keyStacks,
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
