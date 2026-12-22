using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace ExpandedLib.Config;

/// <summary>
/// A shared, mod-sectioned config file under <c>ModConfig</c> (e.g. <c>ex_values.json</c>): one file
/// whose top-level keys are mod ids, each holding that mod's config object. Each
/// <see cref="ExConfigRegister{TConfig}"/> reads and writes only its own section.
/// </summary>
public sealed class ExConfigDocument {
  private static readonly ConditionalWeakTable<
    ICoreAPI,
    Dictionary<string, ExConfigDocument>
  > _byApi = new();

  private readonly ICoreAPI _api;
  private readonly string _fileName;
  private readonly JObject _doc;

  private ExConfigDocument(ICoreAPI api, string fileName) {
    _api = api;
    _fileName = fileName;
    _doc = LoadOrEmpty();
  }

  /// <summary>Returns the shared document for <paramref name="fileName"/>, loading it once per API.</summary>
  public static ExConfigDocument ForFile(ICoreAPI api, string fileName) {
    var perApi = _byApi.GetValue(
      api,
      _ => new Dictionary<string, ExConfigDocument>(
        StringComparer.OrdinalIgnoreCase
      )
    );
    if (!perApi.TryGetValue(fileName, out var doc)) {
      doc = new ExConfigDocument(api, fileName);
      perApi[fileName] = doc;
    }
    return doc;
  }

  /// <summary>True if the document already carries a section for <paramref name="modId"/>.</summary>
  public bool HasSection(string modId) => _doc[modId] is JObject;

  /// <summary>Deserializes <paramref name="modId"/>'s section to <typeparamref name="TConfig"/>, or
  /// <c>null</c> if the section is absent or unreadable (the caller then uses coded defaults).</summary>
  public TConfig? GetSection<TConfig>(string modId)
    where TConfig : class =>
    _doc[modId] is JObject section ? Read<TConfig>(modId, section) : null;

  /// <summary>A detached copy of <paramref name="modId"/>'s section, or null if absent.</summary>
  internal JObject? CopySection(string modId) =>
    (_doc[modId] as JObject)?.DeepClone() as JObject;

  /// <summary><paramref name="section"/> as a <typeparamref name="TConfig"/>, or null if it cannot
  /// be read.</summary>
  internal TConfig? Read<TConfig>(string modId, JObject section)
    where TConfig : class {
    try {
      return section.ToObject<TConfig>(ExConfigDefaults.Serializer());
    } catch (Exception e) {
      _api.Logger.Warning(
        "[{0}] Config '{1}' section could not be read; using defaults. {2}",
        modId,
        _fileName,
        e
      );
      return null;
    }
  }

  /// <summary>Writes <paramref name="value"/> over <paramref name="modId"/>'s section in memory.
  /// A key of the section that <paramref name="value"/> does not serialize is kept.</summary>
  public void SetSection(string modId, object value) {
    var next = JObject.FromObject(value);
    if (_doc[modId] is JObject old)
      foreach (var prop in old.Properties())
        if (
          next.GetValue(prop.Name, StringComparison.OrdinalIgnoreCase) == null
        )
          next[prop.Name] = prop.Value;
    _doc[modId] = next;
  }

  /// <summary>Moves each of <paramref name="keys"/> found in the <paramref name="from"/> section to
  /// the <paramref name="to"/> section; a value already under <paramref name="to"/> wins.</summary>
  internal void MoveKeys(string from, string to, IEnumerable<string> keys) {
    if (_doc[from] is not JObject source)
      return;

    int moved = 0;
    foreach (var key in keys) {
      if (
        source.Property(key, StringComparison.OrdinalIgnoreCase)
        is not { } found
      )
        continue;
      if (_doc[to] is not JObject)
        _doc[to] = new JObject();
      var target = (JObject)_doc[to]!;
      if (target.GetValue(key, StringComparison.OrdinalIgnoreCase) == null)
        target[key] = found.Value;
      found.Remove();
      moved++;
    }

    if (moved > 0)
      _api.Logger.Notification(
        "[{0}] Moved {1} value(s) of '{2}' from the '{3}' section.",
        to,
        moved,
        _fileName,
        from
      );
  }

  /// <summary>Writes the whole document back to disk.</summary>
  public void Flush() => _api.StoreModConfig(_doc, _fileName);

  /// <summary>One-time migration of a legacy section this mod used to be keyed under, moving it to
  /// <paramref name="modId"/>'s section; first existing name wins.</summary>
  public void FoldLegacySections(
    string modId,
    IReadOnlyList<string> legacySectionIds
  ) {
    if (legacySectionIds == null || legacySectionIds.Count == 0)
      return;

    foreach (var legacy in legacySectionIds) {
      if (
        string.IsNullOrWhiteSpace(legacy)
        || string.Equals(legacy, modId, StringComparison.Ordinal)
        || _doc[legacy] is not JObject old
      )
        continue;

      if (_doc[modId] is JObject current) {
        // A later legacy section fills only the gaps: the survivor's own tuning is authoritative.
        foreach (var prop in old.Properties())
          if (current[prop.Name] == null)
            current[prop.Name] = prop.Value;
      } else {
        _doc[modId] = old;
      }

      _doc.Remove(legacy);
      _api.Logger.Notification(
        "[{0}] Carried the '{1}' section of '{2}' over to '{0}'.",
        modId,
        legacy,
        _fileName
      );
    }
  }

  /// <summary>One-time migration of a legacy per-mod file into <paramref name="modId"/>'s section;
  /// the old file is renamed to <c>&lt;name&gt;.migrated</c>. First existing name wins.</summary>
  public void FoldLegacy(string modId, IReadOnlyList<string> legacyFileNames) {
    if (
      legacyFileNames == null
      || legacyFileNames.Count == 0
      || HasSection(modId)
    )
      return;

    foreach (var legacy in legacyFileNames) {
      if (string.IsNullOrWhiteSpace(legacy))
        continue;
      string path = Path.Combine(GamePaths.ModConfig, legacy);
      if (!File.Exists(path))
        continue;

      try {
        _doc[modId] = JObject.Parse(File.ReadAllText(path));
        File.Move(path, path + ".migrated");
        _api.Logger.Notification(
          "[{0}] Folded legacy config '{1}' into the '{0}' section of '{2}'.",
          modId,
          legacy,
          _fileName
        );
      } catch (Exception e) {
        _api.Logger.Warning(
          "[{0}] Could not fold legacy config '{1}' into '{2}': {3}",
          modId,
          legacy,
          _fileName,
          e
        );
      }
      return;
    }
  }

  private JObject LoadOrEmpty() {
    try {
      return _api.LoadModConfig<JObject>(_fileName) ?? new JObject();
    } catch (Exception e) {
      // Backs the bad file up and starts from an empty document.
      _api.Logger.Warning(
        "[exlib] Config file '{0}' could not be parsed; backing it up to '{0}.corrupt' and starting fresh. {1}",
        _fileName,
        e
      );
      TryBackupCorrupt();
      return new JObject();
    }
  }

  private void TryBackupCorrupt() {
    try {
      string path = Path.Combine(GamePaths.ModConfig, _fileName);
      if (File.Exists(path))
        File.Copy(path, path + ".corrupt", overwrite: true);
    } catch {
      // Best effort - a failed backup must not stop the game from starting on defaults.
    }
  }
}
