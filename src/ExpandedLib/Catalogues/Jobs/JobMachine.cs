using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace ExpandedLib.Catalogues;

/// <summary>
/// What a machine offers other mods: the key its jobs name, the blocks that are the machine, its seats and the schema
/// its jobs' <see cref="Job.Work"/> blocks follow. Declared in <c>config/jobmachines/</c>.
/// </summary>
/// <param name="Key">The key jobs name in <see cref="Job.Machine"/>, such as <c>workbench-vice</c>.</param>
/// <param name="Blocks">Codes of the blocks that work the machine's jobs, wildcards allowed. At least one.</param>
/// <param name="Work">Id of the <see cref="IJobWorkSchema"/> its jobs' work blocks follow.</param>
/// <param name="Seats">The seats a job's <see cref="JobShow.Seat"/> may name; empty for any.</param>
public sealed record JobMachine(
  string Key,
  string[] Blocks,
  string Work,
  string[] Seats
) {
  /// <summary>Whether <paramref name="block"/> is one of the machine's blocks.</summary>
  public bool IsWorkedBy(CollectibleObject? block) =>
    block?.Code != null
    && Blocks.Any(b => WildcardUtil.Match(new AssetLocation(b), block.Code));
}
