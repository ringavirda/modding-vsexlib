using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.Common;

namespace ExpandedLib.Definitions;

/// <summary>Drops the handbook descriptors of releases a domain does not ship from the client's
/// asset manager.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class ExReleasePagesModSystem : ModSystem {
  public override bool ShouldLoad(EnumAppSide side) =>
    side == EnumAppSide.Client;

  // The survival handbook reads config/handbook when the level finalizes; assets are loaded
  // before any mod system's AssetsLoaded, and the declarations before that, at Start.
  public override double ExecuteOrder() => 0.04;

  public override void AssetsLoaded(ICoreAPI api) {
    int dropped = Drop(api.Assets.AllAssets);
    if (dropped > 0)
      api.Logger.Notification(
        "[exlib] Dropped {0} handbook page(s) of withheld releases.",
        dropped
      );
  }

  /// <summary>Removes every withheld descriptor from <paramref name="assets"/>; returns how many
  /// it held.</summary>
  internal static int Drop(IDictionary<AssetLocation, IAsset> assets) {
    int dropped = 0;
    foreach (AssetLocation location in ExReleases.WithheldPages())
      if (assets.Remove(location))
        dropped++;
    return dropped;
  }
}
