#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Machines;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The worked parts of the craft sequences: one edge per sequenced grid recipe, from the recipe's first
/// consumed ingredient to its product, at the machine the sequence is filed under, in as many steps as
/// the sequence has. A recipe keyed to a diagram is left to <see cref="RecipeDiagramTextSource"/>.
/// </summary>
/// <remarks>The action is <see cref="ProcessText.ActionKey"/> of <c>craft</c> and the machine, with the step count.</remarks>
/// <param name="sequences">The sequences read; <see cref="CraftSequenceRegistry.Shared"/> when null.</param>
public sealed class CraftSequenceTextSource(
  CraftSequenceRegistry? sequences = null
) : IProcessTextSource
{
  /// <summary>The source's <see cref="Id"/>.</summary>
  public const string SourceId = "exlib:craftsequences";

  /// <inheritdoc />
  public string Id => SourceId;

  /// <inheritdoc />
  public IEnumerable<ProcessEdge> Edges(IWorldAccessor world)
  {
    CraftSequenceRegistry registry = sequences ?? CraftSequenceRegistry.Shared;
    GridRecipe[] recipes = [.. world.GridRecipes];
    foreach (string machine in registry.Machines)
    foreach (CraftSequence sequence in registry.Sequences(machine))
    {
      GridRecipe? recipe = recipes.FirstOrDefault(r =>
        r.Name?.ToString() == sequence.Recipe && RecipeDiagram.Of(r) == null
      );
      if (recipe == null)
        continue;
      List<(string Code, int Count)> consumed = RecipeInputs.Consumed(recipe);
      if (
        consumed.Count == 0
        || RecipeInputs.Product(recipe) is not { } product
      )
        continue;
      yield return Edge(machine, sequence, consumed, product);
    }
  }

  internal static ProcessEdge Edge(
    string machine,
    CraftSequence sequence,
    List<(string Code, int Count)> consumed,
    (string Code, int Count) product
  ) =>
    new(
      consumed[0].Code,
      consumed[0].Count,
      product.Code,
      product.Count,
      SourceId,
      ExlibLang.ProcesstextCraft,
      ProcessText.StationKey(machine),
      false,
      [
        new ProcessDetail(
          ExlibLang.ProcesstextSteps,
          sequence.Steps.Length.ToString()
        ),
        .. RecipeInputs.Extras(consumed),
      ],
      Action: ProcessText.ActionKey("craft", machine),
      ActionArgs: [sequence.Steps.Length]
    );
}
#endif
