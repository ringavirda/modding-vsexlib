#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ExpandedLib.Catalogues;
using ExpandedLib.Checks;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Bills;

/// <summary>The process jobs and route stops of each declared runner, the products a machine
/// declares and the drafts of a declared drawing table, as edges. Jobs and stops are listed under Mill; a declared product is a
/// <see cref="BillDepartment.Stores"/> edge, read as made by its machine, or by the text of its
/// source when it names no block.</summary>
internal sealed class ProcessBillSource : IBillSource
{
  public IEnumerable<BillEdge> Edges(IWorldAccessor world)
  {
    foreach (ExlibChecks.Runner runner in ExlibChecks.Runners())
    {
      foreach (ProcessJob job in ProcessJobRegistry.Shared.Jobs(runner.Machine))
        yield return new BillEdge(
          job.Output,
          job.Count,
          BillDepartment.Mill,
          [
            new BillInput(job.Input, job.InputCount),
            new BillInput(runner.BlockCode, 1, BillUse.Kept),
          ],
          [],
          runner.BlockCode,
          "process job",
          job.Seconds
        );
      foreach (string family in ProcessRouteRegistry.Shared.Families)
      {
        ProcessRoute? route = ProcessRouteRegistry.Shared.Route(family);
        if (route == null)
          continue;
        var stops = route
          .Stages.Where(s =>
            s.IsStoppingPoint && !s.HalfStep && s.IsAcceptedBy(runner.Machine)
          )
          .Select(s => (Code: s.Code!, s.Thickness))
          .ToList();
        foreach (var stop in stops)
        {
          var thicker = stops.Where(p => p.Thickness > stop.Thickness).ToList();
          if (thicker.Count == 0)
            continue;
          var prior = thicker.MinBy(p => p.Thickness);
          yield return new BillEdge(
            stop.Code,
            1,
            BillDepartment.Mill,
            [
              new BillInput(prior.Code, 1),
              new BillInput(runner.BlockCode, 1, BillUse.Kept),
            ],
            [],
            runner.BlockCode,
            "route"
          );
        }
      }
    }
    foreach (ExlibChecks.Declaration declared in ExlibChecks.Produced())
    {
      var pattern = new AssetLocation(
        Regex.Replace(declared.Code, @"\{[^}]*\}", "*")
      );
      foreach (
        CollectibleObject made in world.Collectibles.Where(c =>
          c?.Code != null && WildcardUtil.Match(pattern, c.Code)
        )
      )
        yield return new BillEdge(
          made.Code.ToString(),
          1,
          BillDepartment.Stores,
          [
            .. declared.At == null
              ? Enumerable.Empty<BillInput>()
              : [new BillInput(declared.At, 1, BillUse.Kept)],
            .. declared.From.Select(f => new BillInput(f, 1)),
          ],
          [],
          declared.Source,
          "machine product"
        );
    }
    foreach (ExlibChecks.Drafting table in ExlibChecks.Drafted())
    {
      foreach (
        CollectibleObject made in world.Collectibles.Where(c =>
          c?.Code != null
          && c.Attributes?[ExlibChecks.DesignAttribute].Exists == true
        )
      )
        yield return new BillEdge(
          made.Code.ToString(),
          1,
          BillDepartment.Stores,
          [
            new BillInput(table.At, 1, BillUse.Kept),
            .. table.From.Select(f => new BillInput(f, 1)),
          ],
          [],
          "the design table",
          "machine product"
        );
    }
  }
}
#endif
