#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ExpandedLib.Machines;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.Common;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace ExpandedLib.Testing;

/// <summary>
/// Recipes in <see cref="TestWorld"/>: the game's own recipe loader run over the assets a load
/// mirrored, and the recipe lists and ingredient index the game's recipes read.
/// </summary>
public sealed partial class TestWorld
{
  private readonly List<GridRecipe> _gridRecipes = [];
  private readonly List<SmithingRecipe> _smithingRecipes = [];
  private readonly List<ClayFormingRecipe> _clayFormingRecipes = [];

  private readonly System.Collections.Generic.OrderedDictionary<
    IRecipeIngredientBase,
    List<IRecipeBase>
  > _fastSearchRecipes = new();

  private IAssetManager? _loadedAssets;
  private IAssetOrigin? _gameSurvival;

  private static readonly string[] RecipePaths =
  [
    "recipes/grid",
    "recipes/smithing",
    "recipes/clayforming",
  ];

  /// <summary>The smithing recipes <see cref="LoadRecipes"/> kept, in load order.</summary>
  public IReadOnlyList<SmithingRecipe> SmithingRecipes => _smithingRecipes;

  /// <summary>The clay forming recipes <see cref="LoadRecipes"/> kept, in load order.</summary>
  public IReadOnlyList<ClayFormingRecipe> ClayFormingRecipes =>
    _clayFormingRecipes;

  /// <summary>Puts <paramref name="recipe"/> through the game's own recipe packet.</summary>
  /// <param name="recipe">A recipe whose output and ingredients are resolved.</param>
  /// <returns>A new recipe, as a client of this world receives it: a tool reads <c>Consume</c> false and
  /// <c>IsTool</c> false.</returns>
  public GridRecipe Received(GridRecipe recipe)
  {
    using var stream = new MemoryStream();
    using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
      recipe.ToBytes(writer);
    stream.Position = 0;
    var received = new GridRecipe();
    received.FromBytes(new BinaryReader(stream), World);
    return received;
  }

  /// <summary>Replaces every grid recipe of the world with the one a client receives
  /// (<see cref="Received"/>), in load order.</summary>
  public void ReceiveRecipes()
  {
    List<GridRecipe> recipes = World.GridRecipes;
    for (int i = 0; i < recipes.Count; i++)
      recipes[i] = Received(recipes[i]);
  }

  /// <summary>Loads the grid, smithing and clay forming recipes of the assets the last
  /// <c>LoadAssets</c> or <c>LoadAsGame</c> mirrored, and the game's own grid recipes, through the
  /// game's own <c>RecipeLoader.LoadRecipe</c>, then runs exlib's recipe-cost pass at each
  /// registered profile's selected level.</summary>
  /// <remarks>Grid recipes land in <c>World.GridRecipes</c>. The smithing and clay forming recipes
  /// are registered through the <c>RecipeRegistrySystem</c> in <see cref="Mods"/> (added when absent),
  /// so <c>Api.GetSmithingRecipes()</c> answers them; the registry's own warnings (a recipe with no
  /// code) are discarded. A second call empties the lists first. Only the
  /// listed mods' smithing and clay forming recipes load; the game's grid recipes load beside the
  /// mods'. A grid recipe with no output or exact-ingredient stack counts as failed, never a throw;
  /// a mod's is also a warning in <see cref="Log"/>. Every item and block not yet loaded gets its
  /// <c>OnLoadedNative</c> first.</remarks>
  /// <returns>The recipes kept and the recipes that failed to resolve, over the three
  /// kinds.</returns>
  /// <exception cref="InvalidOperationException">No <c>LoadAssets</c> or <c>LoadAsGame</c> ran on this
  /// world.</exception>
  public (int Loaded, int Failed) LoadRecipes()
  {
    IAssetManager assets =
      _loadedAssets
      ?? throw new InvalidOperationException(
        "LoadRecipes needs LoadAssets or LoadAsGame first."
      );
    foreach (
      CollectibleObject collectible in World
        .Items.Where(i => i?.Code != null)
        .Cast<CollectibleObject>()
        .Concat(World.Blocks.Where(b => b is { Id: not 0 }))
    )
      if (ReflectionHelpers.GetField(collectible, "api") == null)
        collectible.OnLoadedNative(Api);
    MirrorGameGridRecipes(assets);
    _gridRecipes.Clear();
    _smithingRecipes.Clear();
    _clayFormingRecipes.Clear();
    _fastSearchRecipes.Clear();
    bool classExclusive = Config.Tree.GetBool("classExclusiveRecipes", true);

    (int Loaded, int Failed) grid = LoadKind<GridRecipe>(
      assets,
      "grid",
      "recipes/grid",
      classExclusive,
      r => _gridRecipes.Add((GridRecipe)r),
      r => r is GridRecipe g && ResolvedToStacks(g)
    );
    (int Loaded, int Failed) smithing = LoadKind<SmithingRecipe>(
      assets,
      "smithing",
      "recipes/smithing",
      classExclusive,
      r => _smithingRecipes.Add((SmithingRecipe)r)
    );
    (int Loaded, int Failed) clay = LoadKind<ClayFormingRecipe>(
      assets,
      "clay forming",
      "recipes/clayforming",
      classExclusive,
      r => _clayFormingRecipes.Add((ClayFormingRecipe)r)
    );
    RecipeBase.CollectiblePreSearchResultsCache.Clear();
    RegisterWithRegistry();
    ExRecipeProfiles.ApplyAll(Api);
    return (
      grid.Loaded + smithing.Loaded + clay.Loaded,
      grid.Failed + smithing.Failed + clay.Failed
    );
  }

  private List<SmithingRecipe> _registeredSmithing = [];
  private List<ClayFormingRecipe> _registeredClayForming = [];

  private void RegisterWithRegistry()
  {
    RecipeRegistrySystem registry =
      Mods.GetModSystem<RecipeRegistrySystem>() ?? RegisterRecipeRegistry();
    registry.SmithingRecipes.RemoveAll(_registeredSmithing.Contains);
    registry.ClayFormingRecipes.RemoveAll(_registeredClayForming.Contains);
    SetRecipeLogger(QuietLogger);
    try
    {
      foreach (SmithingRecipe recipe in _smithingRecipes)
        registry.RegisterSmithingRecipe(recipe);
      foreach (ClayFormingRecipe recipe in _clayFormingRecipes)
        registry.RegisterClayFormingRecipe(recipe);
    }
    finally
    {
      SetRecipeLogger(Log);
    }
    _registeredSmithing = [.. _smithingRecipes];
    _registeredClayForming = [.. _clayFormingRecipes];
  }

  private RecipeRegistrySystem RegisterRecipeRegistry()
  {
    var registry = new RecipeRegistrySystem();
    registry.StartPre(Api);
    Mods.Register(registry);
    return registry;
  }

  private void MirrorGameGridRecipes(IAssetManager assets)
  {
    if (_gameSurvival == null || assets is not AssetManager manager)
      return;
    foreach (
      IAsset asset in _gameSurvival.GetAssets(
        AssetCategory.recipes,
        shouldLoad: true
      )
    )
      if (
        asset.Location.Path.StartsWith(
          "recipes/grid/",
          StringComparison.Ordinal
        ) && !manager.AllAssets.ContainsKey(asset.Location)
      )
        manager.Add(asset.Location, asset);
  }

  private static readonly DiscardLogger QuietLogger = new();

  private sealed class DiscardLogger : LoggerBase
  {
    protected override void LogImpl(
      EnumLogType logType,
      string format,
      params object[] args
    ) { }
  }

  private void SetRecipeLogger(ILogger logger)
  {
    Api.Logger.Returns(logger);
    ((ICoreAPI)Api).Logger.Returns(logger);
    World.Logger.Returns(logger);
  }

  private (int Loaded, int Failed) LoadKind<T>(
    IAssetManager assets,
    string name,
    string path,
    bool classExclusive,
    Action<IRecipeBase> keep,
    System.Func<IRecipeBase, bool>? accept = null
  )
    where T : IRecipeBase
  {
    int loaded = 0;
    int failed = 0;
    int rejected = 0;
    string domain = "";
    void Keep(IRecipeBase recipe)
    {
      if (accept == null || accept(recipe))
        keep(recipe);
      else
      {
        if (domain != "game")
          Log.Warning(
            $"{name} recipe {recipe.Name}: output or an exact ingredient has no stack; not kept."
          );
        rejected++;
      }
    }
    foreach (
      (AssetLocation location, JToken content) in assets.GetMany<JToken>(
        Log,
        path
      )
    )
    {
      IEnumerable<JToken> tokens = content switch
      {
        JObject o => [o],
        JArray a => a,
        _ => [],
      };
      domain = location.Domain;
      bool vanilla = domain == "game";
      if (vanilla)
        SetRecipeLogger(QuietLogger);
      try
      {
        foreach (JToken token in tokens)
        {
          T? recipe = token.ToObject<T>(location.Domain);
          if (recipe == null)
          {
            Log.Error($"Failed to parse {name} recipe: {location}");
            continue;
          }
          RecipeLoader.LoadRecipe(
            Api,
            location,
            recipe,
            classExclusive,
            Keep,
            ref loaded,
            ref failed
          );
        }
      }
      finally
      {
        if (vanilla)
          SetRecipeLogger(Log);
      }
    }
    return (loaded - rejected, failed + rejected);
  }

  private static bool ResolvedToStacks(GridRecipe recipe) =>
    recipe.Output?.ResolvedItemStack != null
    && (recipe.ResolvedIngredients ?? []).All(i =>
      i is null
      || i.MatchingType != EnumRecipeMatchType.Exact
      || i.ResolvedItemStack != null
    );

  /// <summary>The <c>game:</c> codes the grid, smithing and clay forming recipe assets in
  /// <paramref name="assets"/> name, wildcards and placeholders as written; a code with no domain
  /// takes the domain of the file that names it, as the game's loader reads it.</summary>
  private IReadOnlyCollection<string> RecipeVanillaCodes(IAssetManager assets)
  {
    var codes = new HashSet<string>();
    foreach (string path in RecipePaths)
    foreach (
      (AssetLocation file, JToken content) in assets.GetMany<JToken>(Log, path)
    )
    foreach (JToken token in content.SelectTokens("$..code"))
      if (
        token is JValue { Value: string code }
        && AssetLocation.Create(code, file.Domain)
          is { Domain: "game", Path: { Length: > 0 } } location
      )
        codes.Add($"game:{location.Path}");
    return codes;
  }

  private static void WireRecipeMatching(IEventAPI events)
  {
    var gridHandlers = new List<MatchGridRecipeDelegate>();
    var recipeHandlers = new List<MatchRecipeDelegate>();
    events
      .When(e => e.MatchesGridRecipe += Arg.Any<MatchGridRecipeDelegate>())
      .Do(ci =>
      {
        // Exlib starts at 0.06, ahead of the survival mod and every consumer, so its gate answers first.
        MatchGridRecipeDelegate handler = ci.Arg<MatchGridRecipeDelegate>();
        gridHandlers.Insert(
          handler.Method.DeclaringType == typeof(CraftSequenceGate)
            ? 0
            : gridHandlers.Count,
          handler
        );
      });
    events
      .When(e => e.MatchesRecipe += Arg.Any<MatchRecipeDelegate>())
      .Do(ci => recipeHandlers.Add(ci.Arg<MatchRecipeDelegate>()));
    events
      .TriggerMatchesRecipe(
        Arg.Any<IPlayer>(),
        Arg.Any<GridRecipe>(),
        Arg.Any<ItemSlot[]>(),
        Arg.Any<int>()
      )
      .Returns(ci =>
      {
        // A multicast delegate answers with its last handler, as the game's trigger does.
        bool answer = true;
        foreach (MatchGridRecipeDelegate h in gridHandlers)
          answer = h(
            ci.Arg<IPlayer>(),
            ci.Arg<GridRecipe>(),
            ci.Arg<ItemSlot[]>(),
            ci.Arg<int>()
          );
        return answer;
      });
    events
      .TriggerMatchesRecipe(
        Arg.Any<IPlayer>(),
        Arg.Any<IRecipeBase>(),
        Arg.Any<ItemSlot[]>()
      )
      .Returns(ci =>
      {
        bool answer = true;
        foreach (MatchRecipeDelegate h in recipeHandlers)
          answer = h(
            ci.Arg<IPlayer>(),
            ci.Arg<IRecipeBase>(),
            ci.Arg<ItemSlot[]>()
          );
        return answer;
      });
  }
}
#endif
