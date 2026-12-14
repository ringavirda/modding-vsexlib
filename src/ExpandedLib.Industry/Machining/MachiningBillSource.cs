#if GAME_GE_1_22
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Bills;
using Vintagestory.API.Common;

namespace ExpandedLib.Industry.Machining;

/// <summary>The machining jobs as edges under Machine shop: for each machine block whose kind offers
/// a job, one edge for the output and one for each byproduct code, the fixture and the machine kept.
/// Seconds are the job at its kind's rated step power.</summary>
internal sealed class MachiningBillSource : IBillSource {
  public IEnumerable<BillEdge> Edges(IWorldAccessor world) {
    var machines = new List<(Block Block, MachineKind Kind)>();
    foreach (Block block in world.Blocks)
      if (MachineKind.Of(block) is { } kind)
        machines.Add((block, kind));
    foreach (MachiningJob job in MachiningJobRegistry.Shared.All)
    foreach ((Block block, MachineKind kind) in machines) {
      if (!MachineCut.OffersTo(job, kind))
        continue;
      MachineKindStep? step = kind.StepOf(job.Step);
      double seconds =
        step == null
          ? 0
          : MachineCut.JobSeconds(
            MachineCut.Energy(job, step.Motion),
            step.Power
          );
      var kept = new List<BillInput>();
      if (job.Fixture is { } fixture)
        kept.Add(new BillInput(fixture, 1, BillUse.Kept));
      kept.Add(new BillInput(block.Code.ToString(), 1, BillUse.Kept));
      BillInput[] inputs = [new BillInput(job.Input, 1), .. kept];
      var made = new List<(string Code, int Count)> { (job.Output, job.Count) };
      made.AddRange(job.Byproducts.Select(b => (b.Code, b.Count)));
      foreach ((string code, int count) in made)
        yield return new BillEdge(
          code,
          count,
          BillDepartment.MachineShop,
          inputs,
          [
            .. made
              .Where(m => m.Code != code)
              .Select(m => new BillInput(m.Code, m.Count)),
          ],
          block.Code.ToString(),
          "machining job",
          seconds
        );
    }
  }
}
#endif
