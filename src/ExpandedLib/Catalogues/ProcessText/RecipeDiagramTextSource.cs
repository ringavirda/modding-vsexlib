#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Machines;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The grid recipes keyed to a diagram: one edge per recipe, from its first consumed ingredient to its
/// product. A recipe of one kind of ingredient is carved, of several assembled; the diagram is named, and
/// said to be kept or spent as <see cref="RecipeDiagram.Consumes"/> says.
/// </summary>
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
            "item:" + diagram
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
