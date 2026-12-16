using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Catalogues;

/// <summary>The three lookups <see cref="ProcessText"/> prints with: translation, a collectible's name and a stack's name.</summary>
/// <param name="Say">Translates a full lang key with its arguments.</param>
/// <param name="ItemName">The display name of the collectible with the given full code; the code itself when none is loaded.</param>
/// <param name="StackName">The display name of a stack.</param>
/// <param name="SayIf">Translates a full lang key with its arguments, or null when the key is not translated; null for a set of words that cannot tell.</param>
public sealed record ProcessWords(
  System.Func<string, object[], string> Say,
  System.Func<string, string> ItemName,
  System.Func<ItemStack, string> StackName,
  System.Func<string, object[], string?>? SayIf = null
) {
  /// <summary>The words of <paramref name="world"/>: the game's language and the collectibles it loaded.</summary>
  public static ProcessWords Of(IWorldAccessor world) =>
    new(
      (key, args) => Lang.Get(key, args),
      code => {
        var location = new AssetLocation(code);
        CollectibleObject? found =
          (CollectibleObject?)world.GetItem(location)
          ?? world.GetBlock(location);
        return found == null ? code : new ItemStack(found).GetName();
      },
      stack => stack.GetName(),
      (key, args) => Lang.GetIfExists(key, args)
    );
}
