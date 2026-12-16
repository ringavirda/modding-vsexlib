#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ExpandedLib.Bills;

/// <summary>The stage-built blocks and the multiblock structures as edges, listed under Erecting:
/// the placed frame's own recipe, every stage's stacks and each cell's block. A structure belongs to
/// the block at its origin cell; any other block that draws the same structure is a part of it, its
/// edge its own frame and stages alone.</summary>
internal sealed class ConstructionBillSource : IBillSource
{
  private const string RccBehaviorName = "ExRightClickConstructable";
  private const string StructureAttribute = "multiblockStructure";
  private static readonly AssetLocation Air = new("game:air");
  private static readonly AssetLocation Filler = new("exlib:structurefiller");

  public IEnumerable<BillEdge> Edges(IWorldAccessor world)
  {
    Dictionary<string, List<GridRecipe>> frames = world
      .GridRecipes.Where(r => r.Output?.ResolvedItemStack != null)
      .GroupBy(r => r.Output.ResolvedItemStack.Collectible.Code.ToString())
      .ToDictionary(g => g.Key, g => g.ToList());

    Dictionary<AssetLocation, MultiblockStructure> structures = [];
    foreach (Block block in world.Blocks)
      if (
        block?.Code != null
        && block.Attributes?[StructureAttribute].Exists == true
      )
        structures[block.Code] = block
          .Attributes[StructureAttribute]
          .AsObject<MultiblockStructure>();

    var masonry = new Masonry(world);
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
      if (FrameOf(frames, block, code) is { } frame)
        inputs.AddRange(Frame(frame));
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
      if (structure != null && !IsPart(structure, block, structures.Keys))
        inputs.AddRange(Cells(structure, block, masonry));
      yield return new BillEdge(
        code,
        1,
        BillDepartment.Erecting,
        Sum(inputs),
        [],
        "",
        stages == null ? "structure" : "construction"
      );
    }
    foreach (BillEdge edge in masonry.Edges)
      yield return edge;
  }

  // A recipe crafts the north variant; the block turned any way is made by it.
  private static List<GridRecipe>? FrameOf(
    Dictionary<string, List<GridRecipe>> frames,
    Block block,
    string code
  ) =>
    frames.GetValueOrDefault(code)
    ?? (
      North(block) is { } north
        ? frames.GetValueOrDefault(north.ToString())
        : null
    );

  internal static AssetLocation? North(Block block) =>
    block.Variant?["side"] != null ? block.CodeWithVariant("side", "n")
    : block.Variant?["orientation"] != null
      ? block.CodeWithVariant("orientation", "n")
    : null;

  // The first recipe's inputs, each taking what any recipe of the same quantities has in its place.
  private static IReadOnlyList<BillInput> Frame(List<GridRecipe> recipes)
  {
    List<BillInput>[] read =
    [
      .. recipes.Select(r =>
        GridBillSource.Inputs(r.ResolvedIngredients ?? [])
      ),
    ];
    return Masonry.Merge([.. read.Where(i => Masonry.Alike(i, read[0]))]);
  }

  private static string Wild(string code) =>
    Regex.Replace(code, @"\{[^}]*\}", "*");

  private static bool IsOrigin(Vec4i cell) =>
    cell.X == 0 && cell.Y == 0 && cell.Z == 0;

  // The drawing names the block's north variant; the game turns the drawing with the block.
  private static bool IsNamed(AssetLocation selector, Block block) =>
    WildcardUtil.Match(selector, block.Code)
    || (North(block) is { } north && WildcardUtil.Match(selector, north));

  private static bool IsPart(
    MultiblockStructure structure,
    Block block,
    IEnumerable<AssetLocation> structured
  ) =>
    structure.Offsets.FirstOrDefault(IsOrigin) is { } origin
    && structure.BlockNumbers.FirstOrDefault(b => b.Value == origin.W).Key
      is { } selector
    && !IsNamed(selector, block)
    && structured.Any(s => WildcardUtil.Match(selector, s));

  /// <summary>What the cells of a structure take of its builder: each part once for its cell, a laid
  /// cell the cheapest block that passes, and one band or hoop for each joined course of a level that
  /// has a cell to be bound. Air, the fillers the parts place and the block's own cell take nothing.</summary>
  private static List<BillInput> Cells(
    MultiblockStructure structure,
    Block owner,
    Masonry masonry
  )
  {
    var cells = new List<BillInput>();
    var bound = new Dictionary<(int X, int Y, int Z), string?>();
    foreach ((AssetLocation selector, int number) in structure.BlockNumbers)
    {
      if (WildcardUtil.Match(selector, Air))
        continue;
      bool placed = WildcardUtil.Match(selector, Filler);
      bool named = IsNamed(selector, owner);
      Masonry.Lay? lay = placed ? null : masonry.Of(selector.ToString());
      foreach (Vec4i cell in structure.Offsets.Where(o => o.W == number))
      {
        bound[(cell.X, cell.Y, cell.Z)] = lay?.Fitting;
        if (!placed && !(named && IsOrigin(cell)))
          cells.Add(
            new BillInput(
              lay?.Code ?? selector.ToString(),
              1,
              Placed: lay == null
            )
          );
      }
    }
    while (bound.Count > 0)
      cells.AddRange(
        TakeCourse(bound).Distinct().Select(f => new BillInput(f, 1))
      );
    return cells;
  }

  /// <summary>Removes one cell and all those joined to it on its level from <paramref name="cells"/>.</summary>
  /// <returns>The fittings of the cells removed.</returns>
  private static List<string> TakeCourse(
    Dictionary<(int X, int Y, int Z), string?> cells
  )
  {
    var fittings = new List<string>();
    var open = new Queue<(int X, int Y, int Z)>([cells.Keys.First()]);
    while (open.TryDequeue(out (int X, int Y, int Z) at))
    {
      if (!cells.Remove(at, out string? fitting))
        continue;
      if (fitting != null)
        fittings.Add(fitting);
      open.Enqueue((at.X + 1, at.Y, at.Z));
      open.Enqueue((at.X - 1, at.Y, at.Z));
      open.Enqueue((at.X, at.Y, at.Z + 1));
      open.Enqueue((at.X, at.Y, at.Z - 1));
    }
    return fittings;
  }

  private static List<BillInput> Sum(List<BillInput> inputs) =>
    [
      .. inputs
        .GroupBy(i => (i.Code, i.Use))
        .Select(g =>
          g.First() with
          {
            Quantity = g.Sum(i => i.Quantity),
            Placed = g.All(i => i.Placed),
          }
        ),
    ];
}
#endif
