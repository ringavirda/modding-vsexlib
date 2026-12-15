using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>Reads one family of process data into <see cref="ProcessEdge"/>s for <see cref="ProcessText"/>.</summary>
public interface IProcessTextSource {
  /// <summary>Stable name of the source. A second source registered under a name already held is ignored.</summary>
  string Id { get; }

  /// <summary>The edges of this source, in declaration order. Called once per build, after every
  /// registry the source reads has loaded.</summary>
  /// <param name="world">The world whose recipes and collectibles are read.</param>
  IEnumerable<ProcessEdge> Edges(IWorldAccessor world);
}
