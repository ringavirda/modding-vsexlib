#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using ExpandedLib.Machines;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>The grid recipes keyed to a diagram: one edge per recipe, from its first consumed ingredient to its
/// product. A recipe of one kind of ingredient is carved, of several assembled; the diagram is named, and said to be
/// kept or spent as <see cref="RecipeDiagram.Consumes"/> says. Recipes alike but for the diagram they keep name
/// every diagram.</summary>
/// <remarks>A second edge, with no process text, takes the diagram itself to the product for the diagram's tooltip.</remarks>
public sealed class RecipeDiagramTextSource : IProcessTextSource
{
  /// <summary>The source's <see cref="Id"/>.</summary>
  public const string SourceId = "exlib:recipediagrams";

  /// <inheritdoc />
  public string Id => SourceId;

  /// <inheritdoc />
  public IEnumerable<ProcessEdge> Edges(IWorldAccessor world)
  {
    var twins = new Dictionary<GridRecipe, string>();
    var diagrams = new Dictionary<string, List<string>>();
    foreach (GridRecipe recipe in world.GridRecipes)
      if (
        GridBillSource.Grid(recipe) is { } edge
        && GridBillSource.DiagramTwin(edge) is { } twin
      )
      {
        twins[recipe] = twin;
        if (!diagrams.TryGetValue(twin, out List<string>? known))
          diagrams[twin] = known = [];
        if (!known.Contains(RecipeDiagram.Of(recipe)!))
          known.Add(RecipeDiagram.Of(recipe)!);
      }
    foreach (GridRecipe recipe in world.GridRecipes)
    {
      if (RecipeDiagram.Of(recipe) is not { } diagram)
        continue;
      List<(string Code, int Count)> consumed = RecipeInputs.Consumed(recipe);
      if (
        consumed.Count == 0
        || RecipeInputs.Product(recipe) is not { } product
      )
        continue;
      List<string> either = twins.TryGetValue(recipe, out string? alike)
        ? diagrams[alike]
        : [diagram];
      yield return new ProcessEdge(
        consumed[0].Code,
        consumed[0].Count,
        product.Code,
        product.Count,
        SourceId,
        consumed.Count == 1
          ? ExlibLang.ProcesstextCarved
          : ExlibLang.ProcesstextAssembled,
        null,
        false,
        [
          .. RecipeInputs.Extras(consumed),
          new ProcessDetail(
            RecipeDiagram.Consumes(recipe)
              ? ExlibLang.ProcesstextDiagramSpent
              : ExlibLang.ProcesstextDiagramKept,
            "item:" + string.Join('|', either)
          ),
        ]
      );
      yield return new ProcessEdge(
        diagram,
        1,
        product.Code,
        product.Count,
        SourceId,
        "",
        null,
        false,
        [],
        Action: ExlibLang.ProcesstextActionDiagram,
        FullName: true
      );
    }
  }
}
#endif
