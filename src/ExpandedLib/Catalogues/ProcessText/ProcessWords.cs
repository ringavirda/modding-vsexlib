using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Catalogues;

/// <summary>The three lookups <see cref="ProcessText"/> prints with: translation, a collectible's name and a stack's name.</summary>
/// <param name="Say">Translates a full lang key with its arguments.</param>
/// <param name="ItemName">The display name of the collectible with the given full code; the code itself when none is loaded.</param>
/// <param name="StackName">The display name of a stack.</param>
/// <param name="SayIf">Translates a full lang key with its arguments, or null when the key is not translated; null for a set of words that cannot tell.</param>
/// <param name="Layout">The name of the collectible with the given full code without its variant, as the lang entry of its code gives it, wildcard entries included; the display name when the lang has none; null for a set of words that cannot tell.</param>
public sealed record ProcessWords(
  System.Func<string, object[], string> Say,
  System.Func<string, string> ItemName,
  System.Func<ItemStack, string> StackName,
  System.Func<string, object[], string?>? SayIf = null,
  System.Func<string, string>? Layout = null
) {
  /// <summary>The words of <paramref name="world"/>: the game's language and the collectibles it loaded.</summary>
  public static ProcessWords Of(IWorldAccessor world) {
    string Name(string code) {
      var location = new AssetLocation(code);
      CollectibleObject? found =
        (CollectibleObject?)world.GetItem(location) ?? world.GetBlock(location);
      return found == null ? code : new ItemStack(found).GetName();
    }
    return new(
      (key, args) => Lang.Get(key, args),
      Name,
      stack => stack.GetName(),
      (key, args) => Lang.GetIfExists(key, args),
      code => {
        var location = new AssetLocation(code);
        string key =
          location.Domain
          + (world.GetItem(location) != null ? ":item-" : ":block-")
          + location.Path;
        string named = Lang.GetMatching(key);
        return named == key ? Name(code) : named;
      }
    );
  }
}
