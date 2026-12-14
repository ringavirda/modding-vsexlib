using System.Collections.Generic;
using System.ComponentModel;
using Vintagestory.API.Common;

namespace ExpandedLib.Definitions;

/// <summary>Drops the handbook descriptors and the marked asset files of releases a domain does
/// not ship from the asset manager, on both sides.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class ExReleaseAssetsModSystem : ModSystem {
  // Below the game's patch loader (0.05) and the handbook read of config/handbook at level finalize.
  public override double ExecuteOrder() => 0.04;

  public override void AssetsLoaded(ICoreAPI api) {
    int dropped = Drop(api.Assets.AllAssets);
    if (dropped > 0)
      api.Logger.Notification(
        "[exlib] Dropped {0} handbook page(s) and asset file(s) of withheld releases.",
        dropped
      );
  }

  /// <summary>Removes every withheld descriptor and marked asset from <paramref name="assets"/>;
  /// returns how many it held.</summary>
  internal static int Drop(IDictionary<AssetLocation, IAsset> assets) {
    int dropped = 0;
    foreach (AssetLocation location in ExReleases.WithheldPages())
      if (assets.Remove(location))
        dropped++;
    foreach (AssetLocation location in ExReleases.WithheldAssets())
      if (assets.Remove(location))
        dropped++;
    return dropped;
  }
}
