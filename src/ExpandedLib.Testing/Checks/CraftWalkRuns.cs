#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Machines;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Testing;

/// <summary>Crafts the grid recipes the walk reached: at the hand grid, and at the placed craft
/// stations for the recipes the hand grid cannot hold.</summary>
internal static class CraftWalkRuns
{
  private const int Gap = 32;

  private sealed record Station(
    string Name,
    BlockEntity Entity,
    OrderIndex Orders
  );

  // Finds the first order of a list that holds a recipe or a job.
  private sealed class OrderIndex
  {
    private readonly Dictionary<GridRecipe, CraftOrder> _byGrid = [];
    private readonly List<CraftOrder> _named = [];

    public OrderIndex(IReadOnlyList<CraftOrder> orders)
    {
      foreach (CraftOrder order in orders)
        if (order.Grid is { } grid)
          _byGrid.TryAdd(grid, order);
        else
          _named.Add(order);
    }

    public CraftOrder? Of(GridRecipe recipe) =>
      _byGrid.GetValueOrDefault(recipe);

    public CraftOrder? Named(WalkEdge edge) =>
      _named.FirstOrDefault(o =>
        o.Recipe == edge.Name
        && o.Product.Collectible.Code.ToString() == edge.Output
      );
  }

  /// <summary>Crafts every fired grid edge once and appends a failure for each craft the matcher
  /// or the station refuses, for each set member, sequenced recipe or diagram recipe the hand grid
  /// takes and for each station recipe no placed station holds.</summary>
  /// <param name="world">The loaded world.</param>
  /// <param name="domain">The domain whose blocks are placed as stations.</param>
  /// <param name="edges">The walk's edges.</param>
  /// <param name="round">For each edge, the round it fired in; 0 for one that did not.</param>
  /// <param name="reached">The round each code was reached in.</param>
  /// <param name="all">Every loaded item and block.</param>
  /// <param name="found">The failures, as key and line.</param>
  /// <param name="crafted">Receives each craft that succeeded, with where it was made.</param>
  /// <param name="owns">Whether to craft the recipes making a product code; null crafts all.</param>
  /// <returns>For each edge, whether it was crafted without a refusal.</returns>
  internal static bool[] Execute(
    TestWorld world,
    string domain,
    IReadOnlyList<WalkEdge> edges,
    int[] round,
    Dictionary<string, int> reached,
    IReadOnlyList<CollectibleObject> all,
    List<(string Key, string Line)> found,
    List<CraftWalk.CraftedEdge> crafted,
    System.Func<string, bool>? owns
  )
  {
    var executed = new bool[edges.Count];
    CraftSequenceGate.Register(world.Api.Event);
    using SetupScene scene = SetupScene.Over(world, "craft-walk");
    // A walk world leaves a vessel's OnLoaded unrun, so its capacity reads null when filled.
    if (edges.Any(e => CraftBills.Liquid(e.Grid) != null))
      foreach (var vessel in all.OfType<BlockLiquidContainerTopOpened>())
        GameStatics.Load(vessel, world.Api);
    var hand = new OrderIndex(HandGrid.Orders(world.World));
    List<Station> stations = Place(scene, world, domain, all);
    var cache = new Dictionary<string, WalkNeed>(StringComparer.Ordinal);
    for (int i = 0; i < edges.Count; i++)
    {
      if (round[i] == 0 || owns?.Invoke(edges[i].Output) == false)
        continue;
      if (edges[i].Kind == "job")
      {
        executed[i] = RunJob(
          scene,
          edges[i],
          stations,
          all,
          cache,
          reached,
          round[i],
          found,
          crafted
        );
        continue;
      }
      if (edges[i].Grid is not { } recipe)
        continue;
      WalkEdge edge = edges[i];
      bool inHand = hand.Of(recipe) != null;
      string? diagram = RecipeDiagram.Of(recipe);
      bool gated = edge.Sequence != null || diagram != null;
      if (gated && hand.Of(recipe) is { } handOrder)
        try
        {
          scene.CraftOnce(
            edge.Name,
            null,
            handOrder,
            Bill(handOrder, all, cache, reached, round[i])
          );
          found.Add(
            (
              edge.Output,
              edge.Sequence != null
                ? $"{edge.Output} | hand grid takes {edge.Name}, which has a craft sequence"
                : $"{edge.Output} | hand grid takes {edge.Name}, which is keyed to {diagram}"
            )
          );
        }
        catch (InvalidOperationException) { }
      if (edge.Class == CraftWalkClass.GridStation && inHand && !gated)
        found.Add(
          (
            edge.Output,
            $"{edge.Output} | hand grid takes {edge.Name}, a set member wider or taller than the grid"
          )
        );
      CraftOrder? order = null;
      Station? at = null;
      if (edge.Class == CraftWalkClass.HandGrid)
        order = hand.Of(recipe);
      else
        foreach (Station station in stations)
          if (
            (station.Orders.Of(recipe) ?? station.Orders.Named(edge)) is
            { } held
          )
          {
            order = held;
            at = station;
            break;
          }
      if (order == null)
      {
        if (edge.Class == CraftWalkClass.GridStation)
          found.Add(
            (
              edge.Output,
              $"{edge.Output} | no placed station holds {edge.Name}"
            )
          );
        continue;
      }
      try
      {
        scene.CraftOnce(
          edge.Name,
          at?.Entity,
          order,
          Bill(order, all, cache, reached, round[i])
        );
        executed[i] = true;
        crafted.Add(
          new CraftWalk.CraftedEdge(
            edge.Output,
            edge.Name,
            at?.Name ?? CraftWalk.HandGridName
          )
        );
      }
      catch (InvalidOperationException e)
      {
        found.Add(
          (
            edge.Output,
            at == null
              ? $"{edge.Output} | does not match: {e.Message}"
              : $"{edge.Output} | station refuses: {e.Message}"
          )
        );
      }
    }
    return executed;
  }

  // A job of the shared job format is crafted at the placed station whose order names the job and makes its part.
  private static bool RunJob(
    SetupScene scene,
    WalkEdge edge,
    List<Station> stations,
    IReadOnlyList<CollectibleObject> all,
    Dictionary<string, WalkNeed> cache,
    Dictionary<string, int> reached,
    int round,
    List<(string Key, string Line)> found,
    List<CraftWalk.CraftedEdge> crafted
  )
  {
    foreach (Station station in stations)
      if (station.Orders.Named(edge) is { } order)
        try
        {
          scene.CraftOnce(
            edge.Name,
            station.Entity,
            order,
            Bill(order, all, cache, reached, round)
          );
          crafted.Add(
            new CraftWalk.CraftedEdge(edge.Output, edge.Name, station.Name)
          );
          return true;
        }
        catch (InvalidOperationException e)
        {
          found.Add(
            (edge.Output, $"{edge.Output} | station refuses: {e.Message}")
          );
          return false;
        }
    found.Add(
      (edge.Output, $"{edge.Output} | no placed station holds {edge.Name}")
    );
    return false;
  }

  /// <summary>Places one of each block of the domain that has a block entity, a cell of its own
  /// apiece, and keeps those whose entity is a craft station. A station whose entity carries
  /// <c>ExRightClickConstructable</c> is completed, as a setup's <c>complete</c> step does, before
  /// its orders are read; any other is placed as it is.</summary>
  private static List<Station> Place(
    SetupScene scene,
    TestWorld world,
    string domain,
    IReadOnlyList<CollectibleObject> all
  )
  {
    var stations = new List<Station>();
    int n = 0;
    foreach (
      Block block in all.OfType<Block>()
        .Where(b => b.Code.Domain == domain && b.EntityClass != null)
    )
    {
      var at = new BlockPos((n++ * Gap) + Gap, 4, Gap);
      try
      {
        scene.PlaceAt(block.Code.ToString(), block, at);
      }
      catch (InvalidOperationException)
      {
        continue;
      }
      if (world.GetBlockEntity(at) is ICraftStation craft)
      {
        scene.CompleteConstruction(
          (BlockEntity)craft,
          at,
          block.Code.ToString()
        );
        stations.Add(
          new Station(
            block.Code.ToString(),
            (BlockEntity)craft,
            new OrderIndex(craft.Orders(world.World))
          )
        );
      }
    }
    return stations;
  }

  // The first variant of each wildcard ingredient that was reached before the edge fired, laid by
  // input name.
  private static JObject Bill(
    CraftOrder order,
    IReadOnlyList<CollectibleObject> all,
    Dictionary<string, WalkNeed> cache,
    Dictionary<string, int> reached,
    int round
  )
  {
    var with = new JObject();
    foreach (CraftInput input in order.Inputs)
    {
      if (input.Ingredient.MatchingType == EnumRecipeMatchType.Exact)
        continue;
      string? pick = CraftWalkEdges
        .Need(input.Ingredient, all, cache)
        .Codes.FirstOrDefault(c =>
          reached.TryGetValue(c, out int r) && r < round
        );
      if (pick != null)
        with[input.Name] = pick;
    }
    return with;
  }
}
#endif
