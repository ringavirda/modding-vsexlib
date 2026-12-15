using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Helpers;

/// <summary>Helpers for reading values a block entity persisted into its attribute tree.</summary>
public static class ExTree {
  /// <summary>Writes a string array as the tree's own <see cref="StringArrayAttribute"/> rather than as JSON text under a string key.</summary>
  public static void SetStrings(
    this ITreeAttribute tree,
    string key,
    string[] values
  ) => tree[key] = new StringArrayAttribute(values);

  /// <summary>Reads back a <see cref="SetStrings"/> array, or <paramref name="fallback"/> when the key holds nothing of that shape.</summary>
  public static string[]? GetStrings(
    this ITreeAttribute tree,
    string key,
    string[]? fallback = null
  ) => (tree[key] as StringArrayAttribute)?.value ?? fallback;

  /// <summary>Reads the stack saved under <paramref name="key"/> and resolves its block or item.</summary>
  /// <param name="tree">The tree a block entity or stack persisted.</param>
  /// <param name="key">The stack's key in <paramref name="tree"/>; named in the log line of a dropped stack.</param>
  /// <param name="world">The world whose id mappings resolve the stack.</param>
  /// <returns>The resolved stack, or null when <paramref name="key"/> holds none or its block or item no longer
  /// exists (a removed mod, a renamed code). A dropped stack is logged as a warning on
  /// <paramref name="world"/>'s logger, as vanilla's inventories drop an unknown slot stack.</returns>
  public static ItemStack? GetResolvedStack(
    this ITreeAttribute tree,
    string key,
    IWorldAccessor world
  ) => tree.GetItemstack(key).ResolvedOrDropped(world, key);

  /// <summary>Resolves the block or item of <paramref name="stack"/>, a stack read off a save.</summary>
  /// <param name="stack">The stack; null passes through.</param>
  /// <param name="world">The world whose id mappings resolve the stack.</param>
  /// <param name="key">Where the stack was saved, named in the log line when it is dropped.</param>
  /// <returns><paramref name="stack"/>, resolved in place, or null when it is null or its block or item no longer
  /// exists; a dropped stack is logged as a warning on <paramref name="world"/>'s logger.</returns>
  public static ItemStack? ResolvedOrDropped(
    this ItemStack? stack,
    IWorldAccessor world,
    string key
  ) {
    if (stack == null || stack.ResolveBlockOrItem(world))
      return stack;
    world.Logger?.Warning(
      "Dropped the saved stack under {0}: {1} id {2} (size {3}) no longer resolves",
      key,
      stack.Class,
      stack.Id,
      stack.StackSize
    );
    return null;
  }

  /// <summary>Checks <paramref name="code"/>, an item or block code read off a save, against the registered
  /// items and blocks.</summary>
  /// <param name="code">The saved code; null or empty passes through.</param>
  /// <param name="world">The world whose items and blocks are asked, items first.</param>
  /// <param name="key">Where the code was saved, named in the log line when it is dropped.</param>
  /// <returns><paramref name="code"/>, or null when it is null or empty or names neither an item nor a block any
  /// more (a removed mod, a renamed code); a dropped code is logged as a warning on <paramref name="world"/>'s
  /// logger.</returns>
  public static string? ResolvedCodeOrDropped(
    this string? code,
    IWorldAccessor world,
    string key
  ) {
    if (string.IsNullOrEmpty(code))
      return null;
    var location = new AssetLocation(code);
    if (world.GetItem(location) != null || world.GetBlock(location) != null)
      return code;
    world.Logger?.Warning(
      "Dropped the saved code under {0}: {1} no longer resolves",
      key,
      code
    );
    return null;
  }

  /// <summary>A filter for the many codes one load reads under one key: <see cref="ResolvedCodeOrDropped"/>
  /// asked once per distinct code, so a dropped code is logged once however many entries carry it.</summary>
  /// <param name="world">The world whose items and blocks are asked; null keeps every code unchecked, for a read
  /// made before the block entity has a world.</param>
  /// <param name="key">Where the codes were saved, named in the log line of each dropped code.</param>
  /// <returns>A predicate true for a code that still resolves and false for a null, empty or dropped one. It
  /// caches its answers and is not thread-safe; use it for one load only.</returns>
  public static System.Func<string?, bool> CodeFilter(
    IWorldAccessor? world,
    string key
  ) {
    if (world == null)
      return code => !string.IsNullOrEmpty(code);
    var known = new Dictionary<string, bool>();
    return code => {
      if (string.IsNullOrEmpty(code))
        return false;
      if (!known.TryGetValue(code, out bool kept))
        known[code] = kept = code.ResolvedCodeOrDropped(world, key) != null;
      return kept;
    };
  }

  /// <summary>Deserializes a JSON string a block entity wrote into its tree, returning <paramref name="fallback"/> instead of throwing when the stored text is missing or malformed.</summary>
  public static T SafeDeserialize<T>(string? json, T fallback) {
    if (string.IsNullOrEmpty(json))
      return fallback;

    try {
      return JsonSerializer.Deserialize<T>(json) ?? fallback;
    } catch (JsonException) {
      return fallback;
    }
  }

  /// <summary>What a block entity lost over a save and reload: every key of
  /// <paramref name="saved"/> that <paramref name="reloaded"/> lacks, holds as another attribute
  /// type, or holds at <paramref name="fresh"/>'s value although <paramref name="saved"/>'s value
  /// differed from it. Subtrees are compared key by key.</summary>
  /// <param name="saved">The live instance's tree, written before the reload.</param>
  /// <param name="reloaded">The tree the reloaded instance writes.</param>
  /// <param name="fresh">The tree a newly constructed instance writes; a key it lacks is not
  /// checked for a return to it.</param>
  /// <returns>One line per difference, the key path joined with <c>/</c>, in
  /// <paramref name="saved"/>'s key order; empty when the reload kept everything.</returns>
  internal static IReadOnlyList<string> Differences(
    ITreeAttribute saved,
    ITreeAttribute reloaded,
    ITreeAttribute fresh
  ) {
    var lines = new List<string>();
    Compare(saved, reloaded, fresh, "", lines);
    return lines;
  }

  private static void Compare(
    ITreeAttribute saved,
    ITreeAttribute reloaded,
    ITreeAttribute? fresh,
    string prefix,
    List<string> lines
  ) {
    foreach (KeyValuePair<string, IAttribute> entry in saved) {
      string path = prefix + entry.Key;
      IAttribute? after = reloaded[entry.Key];
      IAttribute? initial = fresh?[entry.Key];
      if (after == null) {
        lines.Add($"{path}: missing after the reload");
        continue;
      }
      if (after.GetType() != entry.Value.GetType()) {
        lines.Add(
          $"{path}: saved as {entry.Value.GetType().Name}, reloaded as {after.GetType().Name}"
        );
        continue;
      }
      if (entry.Value is ITreeAttribute subtree) {
        Compare(
          subtree,
          (ITreeAttribute)after,
          initial as ITreeAttribute,
          path + "/",
          lines
        );
        continue;
      }
      if (
        initial != null
        && !SameValue(entry.Value, initial)
        && SameValue(after, initial)
      )
        lines.Add($"{path}: back at a fresh instance's value after the reload");
    }
  }

  private static bool SameValue(IAttribute a, IAttribute b) =>
    a.GetType() == b.GetType() && Bytes(a).SequenceEqual(Bytes(b));

  private static byte[] Bytes(IAttribute attribute) {
    using var stream = new MemoryStream();
    using (var writer = new BinaryWriter(stream))
      attribute.ToBytes(writer);
    return stream.ToArray();
  }
}
