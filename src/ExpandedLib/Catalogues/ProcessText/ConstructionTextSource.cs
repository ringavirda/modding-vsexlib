using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>The stage bills of every block with <c>ExRightClickConstructable</c>: one edge per named material,
/// summed over the stages, to the block, printed as <c>building the &lt;structure&gt;</c> on the material's side. A
/// requirement any one of several named materials pays gives an edge to each; a wildcard or a stored placeholder
/// gives none. A material only an optional stage takes is told as one the block works without, and what an
/// optional stage takes of another is not counted. A block turned several ways gives the edges of one side, the first in a creative tab.</summary>
/// <remarks>An item of another domain than the block's has no action line.</remarks>
public sealed class ConstructionTextSource : IProcessTextSource {
  /// <summary>The source's <see cref="Id"/>.</summary>
  public const string SourceId = "exlib:construction";

  private const string BehaviorName = "ExRightClickConstructable";

  /// <inheritdoc />
  public string Id => SourceId;

  /// <inheritdoc />
  public IEnumerable<ProcessEdge> Edges(IWorldAccessor world) =>
    world
      .Blocks.Where(b =>
        b?.Code != null
        && b.BlockEntityBehaviors?.Any(e => e.Name == BehaviorName) == true
      )
      .GroupBy(b => (ConstructionSides.North(b) ?? b.Code).ToString())
      .SelectMany(sides =>
        Edges(
          sides.FirstOrDefault(b =>
            b.CreativeInventoryTabs?.Length > 0
            || b.CreativeInventoryStacks != null
          ) ?? sides.First()
        )
      );

  internal static IEnumerable<ProcessEdge> Edges(Block block) {
    ExConstructionStage[]? stages = block
      .BlockEntityBehaviors?.FirstOrDefault(b => b.Name == BehaviorName)
      ?.properties?["stages"].AsObject<ExConstructionStage[]>(null);
    if (stages == null)
      yield break;
    var bill = new List<(string Code, int Count, bool Optional)>();
    foreach (ExConstructionStage stage in stages.OrderBy(s => s.Optional))
      foreach (ExConstructionIngredient need in stage.RequireStacks ?? []) {
        foreach (string code in Named(need.Code?.ToString())) {
          int at = bill.FindIndex(b => b.Code == code);
          if (at < 0)
            bill.Add((code, need.Quantity, stage.Optional));
          else if (bill[at].Optional == stage.Optional)
            bill[at] = bill[at] with {
              Count = bill[at].Count + need.Quantity,
            };
        }
      }
    string domain = block.Code.Domain;
    foreach ((string code, int count, bool optional) in bill)
      yield return new ProcessEdge(
        code,
        count,
        block.Code.ToString(),
        1,
        SourceId,
        ExlibLang.ProcesstextBuilding,
        null,
        false,
        optional ? [new(ExlibLang.ProcesstextBuildingOptional)] : [],
        ExlibLang.ProcesstextBuilding,
        new AssetLocation(code).Domain == domain
          ? ExlibLang.ProcesstextActionBuilt
          : null,
        FullName: true
      );
  }

  // The exact codes a requirement names: its own, or each alternative of an any-of one; none when any part of it is
  // a pattern.
  private static IEnumerable<string> Named(string? code) {
    if (code == null || code.Contains('*') || code.Contains('{'))
      return [];
    return code.StartsWith("@(") && code.EndsWith(')')
      ? code[2..^1].Split('|').Select(Regex.Unescape)
      : [code];
  }
}
