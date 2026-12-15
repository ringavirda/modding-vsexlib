using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Blocks;

/// <summary>The construction's bound texture codes as drawn now, with the mesh cache key they
/// imply. Immutable; replaced whole when the stored variants change.</summary>
internal sealed class PaidTextures {
  internal static readonly PaidTextures None = new(
    new Dictionary<string, string>(),
    ""
  );

  internal IReadOnlyDictionary<string, string> Drawn { get; }

  internal string Key { get; }

  private PaidTextures(IReadOnlyDictionary<string, string> drawn, string key) {
    Drawn = drawn;
    Key = key;
  }

  /// <summary>Fills each binding's template from <paramref name="stored"/> and keeps the ones whose
  /// filled name is a texture of <paramref name="block"/>. Returns <see cref="None"/> when
  /// <paramref name="bindings"/> is empty or none is kept.</summary>
  internal static PaidTextures Of(
    IReadOnlyDictionary<string, string> bindings,
    IReadOnlyDictionary<string, string> stored,
    Block block
  ) {
    var drawn = new Dictionary<string, string>();
    foreach ((string code, string template) in bindings) {
      string filled = template;
      foreach ((string key, string value) in stored)
        filled = filled.Replace("{" + key + "}", value);
      if (block.Textures != null && block.Textures.ContainsKey(filled))
        drawn[code] = filled;
    }
    if (drawn.Count == 0)
      return None;
    string joined = string.Join(
      ",",
      drawn
        .OrderBy(p => p.Key, StringComparer.Ordinal)
        .Select(p => p.Key + "=" + p.Value)
    );
    return new PaidTextures(drawn, joined);
  }
}

/// <summary>Answers a bound code with its filled texture and every other code as the inner
/// source does.</summary>
internal sealed class PaidTextureSourceOver(
  ITexPositionSource inner,
  IReadOnlyDictionary<string, string> drawn
) : ITexPositionSource {
  public TextureAtlasPosition? this[string textureCode] =>
    inner[drawn.TryGetValue(textureCode, out string? t) ? t : textureCode];

  public Size2i? AtlasSize => inner.AtlasSize;
}
