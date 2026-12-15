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
  private static readonly AssetLocation Filler = new("exlib:structurefiller");

  public IEnumerable<BillEdge> Edges(IWorldAccessor world)
  {
    Dictionary<string, GridRecipe> frames = [];
    foreach (GridRecipe recipe in world.GridRecipes)
      if (recipe.Output?.ResolvedItemStack?.Collectible.Code is { } code)
        frames.TryAdd(code.ToString(), recipe);

    Dictionary<AssetLocation, MultiblockStructure> structures = [];
    foreach (Block block in world.Blocks)
      if (
        block?.Code != null
        && block.Attributes?[StructureAttribute].Exists == true
      )
        structures[block.Code] = block
          .Attributes[StructureAttribute]
          .AsObject<MultiblockStructure>();

    foreach (Block block in world.Blocks)
    {
      if (block?.Code == null)
        continue;
      ExConstructionStage[]? stages = block
        .BlockEntityBehaviors?.FirstOrDefault(b => b.Name == RccBehaviorName)
        ?.properties?["stages"].AsObject<ExConstructionStage[]>(null);
      MultiblockStructure? structure = structures.GetValueOrDefault(block.Code);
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
        if (!string.IsNullOrEmpty(stage.Tool))
          inputs.Add(new BillInput(stage.Tool, 1, BillUse.Kept));
      }
      if (structure != null)
        inputs.AddRange(Cells(structure, block.Code, structures));
      yield return new BillEdge(
        code,
        1,
        BillDepartment.Erecting,
        Sum(inputs),
        [],
        code,
        stages == null ? "structure" : "construction"
      );
    }
  }

  private static string Wild(string code) =>
    Regex.Replace(code, @"\{[^}]*\}", "*");

  /// <summary>The cells of a structure that its builder lays: the filler a structure places for itself
  /// is left out, and a part that two structures each name as a cell is a cell of the one built on
  /// it, the one that names it only above its own origin not counting it.</summary>
  private static List<BillInput> Cells(
    MultiblockStructure structure,
    AssetLocation owner,
    Dictionary<AssetLocation, MultiblockStructure> structures
  )
  {
    var cells = new List<BillInput>();
    foreach ((AssetLocation selector, int number) in structure.BlockNumbers)
    {
      if (
        WildcardUtil.Match(selector, Air)
        || WildcardUtil.Match(selector, owner)
        || WildcardUtil.Match(selector, Filler)
      )
        continue;
      bool mutual = structures.Any(p =>
        WildcardUtil.Match(selector, p.Key)
        && p.Value.BlockNumbers.Keys.Any(k => WildcardUtil.Match(k, owner))
      );
      int count = structure.Offsets.Count(o =>
        o.W == number && (!mutual || o.Y <= 0)
      );
      if (count > 0)
        cells.Add(new BillInput(selector.ToString(), count));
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
