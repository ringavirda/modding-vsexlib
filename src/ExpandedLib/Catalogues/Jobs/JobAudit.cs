using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Catalogues;

/// <summary>What an accepted job names that the loaded world does not hold, or that nothing will show.</summary>
internal static class JobAudit {
  /// <summary>One line per finding, each opening with the field.</summary>
  /// <param name="job">An accepted job.</param>
  /// <param name="jobs">The registry that holds it and its machine.</param>
  /// <param name="world">The world whose collectibles are searched.</param>
  internal static IEnumerable<string> Of(
    Job job,
    JobRegistry jobs,
    IWorldAccessor world
  ) {
    foreach (
      (string field, JobStack[] stacks) in new[]
      {
        ("inputs", job.Inputs),
        ("outputs", job.Outputs),
        ("byproducts", job.Byproducts),
      }
    )
      for (int i = 0; i < stacks.Length; i++) {
        JobStack stack = stacks[i];
        if (stack.IsMetal)
          continue;
        if (
          !Matching(world, stack.Code, stack.Type, stack.AllowedVariants).Any()
        )
          yield return $"{field}[{i}].code: no {stack.Type} matches '{stack.Code}'";
        else if (stack.Code.Contains('*') && stack.AllowedVariants == null)
          yield return $"{field}[{i}].allowedVariants: '{stack.Code}' names no variants, so no page lists the job";
      }

    if (job.Work?.Token is JObject work && work["steps"] is JArray steps)
      for (int i = 0; i < steps.Count; i++)
        foreach (string hand in new[] { "tool", "offhand" })
          if (
            steps[i][hand] is JValue { Type: JTokenType.String } tool
            && !Matching(world, (string)tool!, "item", null).Any()
          )
            yield return $"work.steps[{i}].{hand}: no item matches '{tool}'";
    if (
      job.Needs.Tool is { } needed
      && !Matching(world, needed, "item", null).Any()
    )
      yield return $"needs.tool: no item matches '{needed}'";

    if (
      job.Show.Pose == null
      && job.Show.Seat is { } seat
      && jobs.Machine(job.Machine)?.Seats.GetValueOrDefault(seat)?.Origin
        == null
      && !job.Piece.IsMetal
      && Matching(
          world,
          job.Piece.Code,
          job.Piece.Type,
          job.Piece.AllowedVariants
        )
        .FirstOrDefault()
        is { } piece
      && (piece is Block block ? block.Shape : ((Item)piece).Shape)?.Base
        == null
    )
      yield return $"show.pose: is missing, seat '{seat}' has none and '{piece.Code}' has no shape, so the piece is not drawn";
  }

  private static IEnumerable<CollectibleObject> Matching(
    IWorldAccessor world,
    string code,
    string type,
    string[]? variants
  ) {
    var wanted = new AssetLocation(code);
    EnumItemClass kind =
      type == "block" ? EnumItemClass.Block : EnumItemClass.Item;
    return world.Collectibles.Where(c =>
      c?.Code != null
      && c.ItemClass == kind
      && WildcardUtil.Match(wanted, c.Code, variants)
    );
  }
}
