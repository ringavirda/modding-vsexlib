using Newtonsoft.Json.Linq;

namespace ExpandedLib.Storage;

/// <summary>
/// What <see cref="ExStorage.Store"/> writes for one variant of an item: the properties of its
/// GroundStorable behaviour, the reason it is never stored, or neither.
/// </summary>
/// <param name="Path">The variant's code path, as the item's <c>*ByType</c> keys match it (no
/// domain).</param>
/// <param name="Props">The behaviour's properties, as <see cref="ExStorage.GroundProps"/> gives
/// them, or null.</param>
/// <param name="Reason">The exemption's reason, or null. Not set together with
/// <paramref name="Props"/>; a variant with neither is left as the def has it.</param>
public sealed record StorageVariant(
  string Path,
  JObject? Props = null,
  string? Reason = null
);
