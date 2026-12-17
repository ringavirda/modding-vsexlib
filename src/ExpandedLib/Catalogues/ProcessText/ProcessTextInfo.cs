using System.ComponentModel;
using System.Linq;
using System.Text;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Prints <see cref="ProcessText.Shared"/>'s lines at the top of a stack's tooltip. Attached at
/// <c>AssetsFinalize</c> to every collectible an edge or a progress reader names, ahead of its other
/// behaviours so the lines come first.
/// </summary>
[CollectibleBehaviorRegister("ExProcessTextInfo", PrefixModId = false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public class ProcessTextInfo(CollectibleObject collObj)
  : CollectibleBehavior(collObj) {
  /// <inheritdoc />
  public override void GetHeldItemInfo(
    ItemSlot inSlot,
    StringBuilder dsc,
    IWorldAccessor world,
    bool withDebugInfo
  ) {
    if (inSlot.Itemstack is not { } stack)
      return;
    foreach (
      string line in ProcessText.Shared.Lines(stack, ProcessWords.Of(world))
    )
      dsc.AppendLine(line);
  }

  /// <summary>Gives every collectible of <paramref name="api"/>'s world that <paramref name="text"/> names, and
  /// that has none, the behaviour, first in its list. Run once the edges are built, from <c>AssetsFinalize</c>,
  /// on either side.</summary>
  /// <returns>How many collectibles gained the behaviour.</returns>
  internal static int Attach(ICoreAPI api, ProcessText text) {
    int attached = 0;
    foreach (CollectibleObject collectible in api.World.Collectibles) {
      if (
        collectible is not { Code: not null }
        || collectible.GetCollectibleBehavior<ProcessTextInfo>(false) != null
        || !text.Names(collectible)
      )
        continue;
      var info = new ProcessTextInfo(collectible);
      info.Initialize(new JsonObject(new JObject()));
      collectible.CollectibleBehaviors =
      [
        info,
        .. collectible.CollectibleBehaviors,
      ];
      attached++;
    }
    return attached;
  }
}
