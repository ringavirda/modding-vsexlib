using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace ExpandedLib.Catalogues;

/// <summary>A place on a machine that holds a piece.</summary>
/// <param name="Origin">Where the centre of a piece that declares no pose stands, voxels of the machine's frame facing
/// north; null when each job poses its own.</param>
/// <param name="Rotation">That piece's turn about X, then Y, then Z, degrees; null for none.</param>
/// <param name="Clamp">Name of the part that closes on the piece; null for none.</param>
/// <param name="Boxes">Selection boxes of the empty seat, voxels of the machine's frame; null for none.</param>
public sealed record JobSeat(
  float[]? Origin = null,
  float[]? Rotation = null,
  string? Clamp = null,
  float[][]? Boxes = null
);

/// <summary>
/// What a machine offers other mods: the key its jobs name, its words, the blocks that are the machine, its seats and
/// the schema its jobs' <see cref="Job.Work"/> blocks follow. Declared by one file in <c>config/jobmachines/</c>.
/// </summary>
/// <param name="Key">The domain-qualified key jobs name in <see cref="Job.Machine"/>, such as
/// <c>iiex:workbench-vice</c>.</param>
/// <param name="Name">Lang key of the machine's name as a process line says it, with its domain.</param>
/// <param name="Action">Lang key of the line that tells a player to work a piece there, with its domain; argument 0 is
/// the number of steps.</param>
/// <param name="Blocks">Codes of the blocks that work the machine's jobs, wildcards allowed. At least one. The first is
/// the one a bill draws.</param>
/// <param name="Work">Id of the <see cref="IJobWorkSchema"/> its jobs' work blocks follow.</param>
/// <param name="Department">The bill's department the machine's work is listed under.</param>
/// <param name="Seats">The seats a job's <see cref="JobShow.Seat"/> may name, by name; empty for none.</param>
/// <param name="Parts">Names of the parts a clip of another mod may move; empty for none.</param>
/// <param name="Data">The machine's own values for its work schema; null for none.</param>
public sealed record JobMachine(
  string Key,
  string Name,
  string Action,
  string[] Blocks,
  string Work,
  string Department,
  IReadOnlyDictionary<string, JobSeat> Seats,
  string[] Parts,
  JsonObject? Data = null
) {
  /// <summary>Whether <paramref name="block"/> is one of the machine's blocks.</summary>
  public bool IsWorkedBy(CollectibleObject? block) =>
    block?.Code != null
    && Blocks.Any(b => WildcardUtil.Match(new AssetLocation(b), block.Code));
}
