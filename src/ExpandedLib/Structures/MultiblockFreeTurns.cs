using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Structures;

/// <summary>
/// Reads the <c>multiblockFreeTurns</c> attribute: the authored (north-frame) cells whose part may stand turned a
/// quarter, half or three quarters about a named cell of the same layout. A layout with none gets <see cref="None"/>.
/// </summary>
internal sealed class MultiblockFreeTurns {
  /// <summary>A layout that declares no free-turn part.</summary>
  public static readonly MultiblockFreeTurns None = new([]);

  /// <summary>A part's authored cell and the authored X and Z of the cell it turns about.</summary>
  internal readonly record struct Turn(
    (int X, int Y, int Z) Cell,
    (int X, int Z) About
  );

  private MultiblockFreeTurns(List<Turn> turns) => Turns = turns;

  /// <summary>Every free-turn cell in file order.</summary>
  public IReadOnlyList<Turn> Turns { get; }

  /// <summary>True when the layout declares no free-turn part.</summary>
  public bool IsEmpty => Turns.Count == 0;

  /// <summary>Reads the <c>multiblockFreeTurns</c> attribute, or <see cref="None"/> when absent. Never throws.</summary>
  public static MultiblockFreeTurns FromAttributes(JsonObject? attributes) {
    JsonObject? node = attributes?["multiblockFreeTurns"];
    if (node?.Exists != true || node.Token is not JArray entries)
      return None;

    var turns = new List<Turn>();
    foreach (JToken entry in entries)
      if (
        entry is JObject o
        && LayoutAttribute.Coord(o["x"]) is int x
        && LayoutAttribute.Coord(o["y"]) is int y
        && LayoutAttribute.Coord(o["z"]) is int z
        && LayoutAttribute.Coord(o["aboutX"]) is int ax
        && LayoutAttribute.Coord(o["aboutZ"]) is int az
      )
        turns.Add(new Turn((x, y, z), (ax, az)));
    return turns.Count == 0 ? None : new MultiblockFreeTurns(turns);
  }
}
