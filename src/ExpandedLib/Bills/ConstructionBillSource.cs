#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Bills;

/// <summary>The stage-built blocks and the multiblock structures as edges, listed under Erecting:
/// the placed frame's own recipe, every stage's stacks and each cell's block.</summary>
internal sealed class ConstructionBillSource : IBillSource
{
  private const string RccBehaviorName = "ExRightClickConstructable";
  private const string StructureAttribute = "multiblockStructure";
  private static readonly AssetLocation Air = new("game:air");

  public IEnumerable<BillEdge> Edges(IWorldAccessor world)
  {
    Dictionary<string, GridRecipe> frames = [];
    foreach (GridRecipe recipe in world.GridRecipes)
      if (recipe.Output?.ResolvedItemStack?.Collectible.Code is { } code)
        frames.TryAdd(code.ToString(), recipe);

    foreach (Block block in world.Blocks)
    {
      if (block?.Code == null)
        continue;
      ExConstructionStage[]? stages = block
        .BlockEntityBehaviors?.FirstOrDefault(b => b.Name == RccBehaviorName)
        ?.properties?["stages"]
        .AsObject<ExConstructionStage[]>(null);
      MultiblockStructure? structure =
        block.Attributes?[StructureAttribute].Exists == true
          ? block.Attributes[StructureAttribute].AsObject<MultiblockStructure>()
          : null;
      if (stages == null && structure == null)
        continue;
      string code = block.Code.ToString();
      var inputs = new List<BillInput>();
      if (frames.TryGetValue(code, out GridRecipe? frame))
        inputs.AddRange(GridBillSource.Inputs(frame.ResolvedIngredients ?? []));
      foreach (ExConstructionStage stage in stages ?? [])
      {
        foreach (ExConstructionIngredient ing in stage.RequireStacks ?? [])
          if (ing.Code != null)
            inputs.Add(
              new BillInput(
                Wild(ing.Code.ToString()),
                ing.Quantity,
                BillUse.Consumed,
                ing
              )
            );
        foreach (ExConstructionToolStep step in stage.ToolSteps)
          if (!string.IsNullOrEmpty(step.Tool))
            inputs.Add(new BillInput(step.Tool, 1, BillUse.Kept));
      }
      if (structure != null)
        inputs.AddRange(Cells(structure, block.Code));
      yield return new BillEdge(
        code,
        1,
        BillDepartment.Erecting,
        Sum(inputs),
        [],
        code,
        structure == null ? "construction" : "structure"
      );
    }
  }

  private static string Wild(string code) =>
    Regex.Replace(code, @"\{[^}]*\}", "*");

  private static List<BillInput> Cells(
    MultiblockStructure structure,
    AssetLocation owner
  )
  {
    var cells = new List<BillInput>();
    foreach ((AssetLocation selector, int number) in structure.BlockNumbers)
    {
      if (
        WildcardUtil.Match(selector, Air)
        || WildcardUtil.Match(selector, owner)
      )
        continue;
      cells.Add(
        new BillInput(
          selector.ToString(),
          structure.Offsets.Count(o => o.W == number)
        )
      );
    }
    return cells;
  }

  private static List<BillInput> Sum(List<BillInput> inputs) =>
    [
      .. inputs
        .GroupBy(i => (i.Code, i.Use))
        .Select(g => g.First() with { Quantity = g.Sum(i => i.Quantity) }),
    ];
}
#endif
