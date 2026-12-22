using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Config;

/// <summary>Shared loader and saver for a mod's JSON gameplay tunables. <see cref="Load"/> reads
/// this mod's own section of the shared <see cref="ExConfigDocument"/>, falls back to defaults when
/// absent or invalid, and applies any crossed <see cref="ExConfigMigration"/>.</summary>
/// <typeparam name="TConfig">The mod's config POCO; needs a parameterless constructor whose property
/// initialisers define the defaults.</typeparam>
public sealed class ExConfigRegister<TConfig> : IExConfigAccess
  where TConfig : class, IExVersionedConfig, new() {
  private readonly string _fileName;
  private readonly string _modId;
  private readonly ExConfigMigration[] _migrations;
  private ICoreAPI? _api;
  private PropertyInfo[]? _editableProps;
  private JObject? _record;
  private JObject? _stored;

  /// <summary>The live config; holds the coded defaults until <see cref="Load"/> runs.</summary>
  public TConfig Config { get; private set; } = new();

  /// <summary>The owning mod id (also the code typed in <c>/exmod config &lt;mod&gt;</c>).</summary>
  public string ModId => _modId;

  /// <summary>The config file this store reads/writes under <c>ModConfig</c>.</summary>
  public string FileName => _fileName;

  /// <summary>Former per-mod file names this config was carried over from; on <see cref="Load"/>, if
  /// absent, one of these is folded in and renamed to <c>&lt;name&gt;.migrated</c>.</summary>
  public IReadOnlyList<string> LegacyFileNames { get; init; } = [];

  /// <summary>Mod ids whose section of <see cref="FileName"/> this store now owns - the mods it was
  /// renamed from or absorbed.</summary>
  public IReadOnlyList<string> LegacySectionIds { get; init; } = [];

  /// <summary>Another section of <see cref="FileName"/> that used to hold some of this config's
  /// values; on <see cref="Load"/> each of them found there moves to this store's section.</summary>
  public string? MovedKeysFrom { get; init; }

  /// <summary>Whether <see cref="Load"/> on the server replaces a section that records no defaults
  /// with the coded ones; false keeps its values.</summary>
  public bool ResetUnrecorded { get; init; }

  /// <param name="fileName">Shared config document under the game's <c>ModConfig</c> folder (e.g.
  /// <c>"ex_values.json"</c>); this store owns the <paramref name="modId"/> section of it.</param>
  /// <param name="modId">Section key and log tag: the owning mod id, or <c>modid.module</c>. The
  /// mod id resolves the running version.</param>
  /// <param name="migrations">Version-driven default resets (see <see cref="ExConfigMigration"/>).</param>
  public ExConfigRegister(
    string fileName,
    string modId,
    params ExConfigMigration[] migrations
  ) {
    _fileName = fileName;
    _modId = modId;
    _migrations = migrations ?? [];
  }

  /// <summary>Loads the config, applies version-change resets and stamps the current mod version;
  /// call once during mod startup. Only the server writes the file back. On the server a value
  /// still equal to the default it was written with takes the coded one.</summary>
  public void Load(ICoreAPI api) {
    _api = api;
    var doc = ExConfigDocument.ForFile(api, _fileName);
    // One-time carry-over of the old per-mod file into this mod's section (no-op once it exists).
    doc.FoldLegacy(_modId, LegacyFileNames);
    // Runs after FoldLegacy, merging into whatever section that fold produced.
    doc.FoldLegacySections(_modId, LegacySectionIds);

    if (MovedKeysFrom != null)
      doc.MoveKeys(
        MovedKeysFrom,
        _modId,
        typeof(TConfig)
          .GetProperties(BindingFlags.Public | BindingFlags.Instance)
          .Select(p => p.Name)
          .Where(n => n != nameof(IExVersionedConfig.ConfigVersion))
      );
    TConfig config = Read(doc, api);

    string current =
      api.ModLoader.GetMod(_modId.Split('.')[0])?.Info?.Version
      ?? string.Empty;
    ApplyMigrations(config, current, api.Logger);
    Sanitize(config, api.Logger);
    config.ConfigVersion = current;

    var before = Snapshot();
    Config = config;
    RaiseChanges(before, api.Side);
    // Server only: both sides load this register in singleplayer and would race writing the file.
    if (api.Side == EnumAppSide.Server)
      Save();
  }

  private TConfig Read(ExConfigDocument doc, ICoreAPI api) {
    _record = null;
    _stored = null;
    if (doc.CopySection(_modId) is not { } section)
      return new TConfig();

    var record = section[ExConfigDefaults.Key] as JObject;
    section.Remove(ExConfigDefaults.Key);
    if (api.Side == EnumAppSide.Server) {
      if (record != null)
        ExConfigDefaults.Follow(
          section,
          record,
          JObject.FromObject(new TConfig())
        );
      else if (ResetUnrecorded) {
        api.Logger.Notification(
          "[{0}] Config {1}: no recorded defaults; reset all values.",
          _modId,
          _fileName
        );
        return new TConfig();
      }
    }

    TConfig? config = doc.Read<TConfig>(_modId, section);
    if (config == null)
      return new TConfig();
    _record = record;
    _stored = section;
    return config;
  }

  /// <summary>Resets any numeric tunable outside its <see cref="ExConfigRangeAttribute"/> bounds and
  /// any nulled reference-typed value to its coded default.</summary>
  private void Sanitize(TConfig config, ILogger logger) {
    var defaults = new TConfig();
    var reset = new List<string>();

    foreach (
      var p in typeof(TConfig).GetProperties(
        BindingFlags.Public | BindingFlags.Instance
      )
    ) {
      if (
        !p.CanRead
        || !p.CanWrite
        || p.Name == nameof(IExVersionedConfig.ConfigVersion)
      )
        continue;

      object? value = p.GetValue(config);
      bool bad = AsNumber(value) is double n
        ? !InNumericRange(p, n)
        // A null reference value would NRE its reader; guarded on a non-null default.
        : value is null
          && !p.PropertyType.IsValueType
          && p.GetValue(defaults) != null;

      if (bad) {
        p.SetValue(config, p.GetValue(defaults));
        reset.Add(p.Name);
      }
    }

    if (reset.Count > 0)
      logger.Warning(
        "[{0}] Config {1}: reset invalid value(s) to defaults: {2}.",
        _modId,
        _fileName,
        string.Join(", ", reset)
      );
  }

  /// <summary>Resets the fields named by every migration whose <see cref="ExConfigMigration.ToVersion"/>
  /// is crossed by the upgrade from the file's stamped version to the running build.</summary>
  private void ApplyMigrations(TConfig config, string current, ILogger logger) {
    string stored = config.ConfigVersion ?? string.Empty;
    if (stored == current)
      return; // same build, nothing to migrate

    var defaults = new TConfig();
    foreach (var m in _migrations.OrderBy(m => ParseVersion(m.ToVersion))) {
      bool crossed =
        CompareVersions(m.ToVersion, stored) > 0
        && CompareVersions(m.ToVersion, current) <= 0
        && (
          m.FromVersion == null || CompareVersions(stored, m.FromVersion) >= 0
        );
      if (crossed)
        ResetFields(config, defaults, m, logger);
    }
  }

  private void ResetFields(
    TConfig config,
    TConfig defaults,
    ExConfigMigration m,
    ILogger logger
  ) {
    var writable = typeof(TConfig)
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p =>
        p.CanRead
        && p.CanWrite
        && p.Name != nameof(IExVersionedConfig.ConfigVersion)
      );

    IEnumerable<PropertyInfo> toReset;
    if (m.ResetFields is { Length: > 0 }) {
      var wanted = new HashSet<string>(m.ResetFields, StringComparer.Ordinal);
      var byName = writable.ToDictionary(p => p.Name);
      foreach (var name in wanted.Where(n => !byName.ContainsKey(n)))
        logger.Warning(
          "[{0}] Config migration to {1} names unknown field '{2}'; skipped.",
          _modId,
          m.ToVersion,
          name
        );
      toReset = byName.Values.Where(p => wanted.Contains(p.Name));
    } else {
      toReset = writable;
    }

    var reset = toReset.ToList();
    foreach (var p in reset)
      p.SetValue(config, p.GetValue(defaults));

    if (reset.Count == 0)
      return;
    logger.Notification(
      "[{0}] Config: reset {1} to defaults on upgrade to {2}.",
      _modId,
      m.ResetFields is { Length: > 0 }
        ? string.Join(", ", reset.Select(p => p.Name))
        : "all values",
      m.ToVersion
    );
  }

  /// <summary>Writes the live <see cref="Config"/> back to <c>ModConfig/&lt;fileName&gt;</c>; called
  /// at the end of <see cref="Load"/> and by a runtime command persisting an edit.</summary>
  public void Save() {
    if (_api == null)
      return;
    try {
      var doc = ExConfigDocument.ForFile(_api, _fileName);
      var section = JObject.FromObject(Config);
      _record = ExConfigDefaults.Record(
        section,
        _record,
        JObject.FromObject(new TConfig()),
        _stored
      );
      _record.Remove(nameof(IExVersionedConfig.ConfigVersion));
      section[ExConfigDefaults.Key] = _record.DeepClone();
      doc.SetSection(_modId, section);
      doc.Flush();
    } catch (Exception e) {
      _api.Logger.Warning(
        "[{0}] Could not write {1}. {2}",
        _modId,
        _fileName,
        e
      );
    }
  }

  #region IExConfigAccess (runtime /exmod config editing)
  /// <summary>The read-write simple-typed tunables this store exposes to the generic config
  /// command; cached after first use.</summary>
  private PropertyInfo[] EditableProps =>
    _editableProps ??= typeof(TConfig)
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p =>
        p.CanRead
        && p.CanWrite
        && p.Name != nameof(IExVersionedConfig.ConfigVersion)
        && IsEditableType(p.PropertyType)
      )
      .ToArray();

  /// <inheritdoc/>
  public IReadOnlyList<string> ValueNames =>
    EditableProps.Select(p => p.Name).ToArray();

  /// <inheritdoc/>
  public bool TryGet(string name, out string canonicalName, out string value) {
    var p = FindProp(name);
    if (p == null) {
      canonicalName = name;
      value = string.Empty;
      return false;
    }

    canonicalName = p.Name;
    value = Format(p.GetValue(Config));
    return true;
  }

  /// <inheritdoc/>
  public ExConfigEditResult Set(string name, string raw) {
    var p = FindProp(name);
    if (p == null)
      return new ExConfigEditResult {
        Status = ExConfigEditStatus.UnknownValue,
        Name = name,
      };

    string oldValue = Format(p.GetValue(Config));

    if (!TryParse(p.PropertyType, raw, out object? parsed, out string expected))
      return new ExConfigEditResult {
        Status = ExConfigEditStatus.ParseFailed,
        Name = p.Name,
        OldValue = oldValue,
        Expected = expected,
      };

    if (AsNumber(parsed) is double n && !InNumericRange(p, n))
      return new ExConfigEditResult {
        Status = ExConfigEditStatus.OutOfRange,
        Name = p.Name,
        OldValue = oldValue,
        Range = FormatRange(p),
      };

    p.SetValue(Config, parsed);
    Save();
    string newValue = Format(parsed);
    if (newValue != oldValue)
      ExConfigChanges.Raise(
        new ExConfigChange(
          _modId,
          p.Name,
          oldValue,
          newValue,
          EnumAppSide.Server
        )
      );
    return new ExConfigEditResult {
      Status = ExConfigEditStatus.Ok,
      Name = p.Name,
      OldValue = oldValue,
      NewValue = newValue,
    };
  }

  /// <inheritdoc/>
  public string ExportJson() => JsonConvert.SerializeObject(Config);

  /// <inheritdoc/>
  public void ImportJson(string json) {
    TConfig? imported;
    try {
      imported = JObject
        .Parse(json)
        .ToObject<TConfig>(ExConfigDefaults.Serializer());
    } catch (Exception e) {
      (_api?.Logger ?? _noopLogger).Warning(
        "[{0}] Could not import synced config '{1}'. {2}",
        _modId,
        _fileName,
        e
      );
      return;
    }
    if (imported == null)
      return;

    Sanitize(imported, _api?.Logger ?? _noopLogger);
    var before = Snapshot();
    Config = imported;
    RaiseChanges(before, EnumAppSide.Client);
  }

  private Dictionary<string, string> Snapshot() =>
    EditableProps.ToDictionary(p => p.Name, p => Format(p.GetValue(Config)));

  private void RaiseChanges(Dictionary<string, string> before, EnumAppSide side) {
    foreach (var p in EditableProps) {
      string now = Format(p.GetValue(Config));
      if (before[p.Name] != now)
        ExConfigChanges.Raise(
          new ExConfigChange(_modId, p.Name, before[p.Name], now, side)
        );
    }
  }

  // Discards log lines when Sanitize runs before Load has set _api.
  private static readonly NoopLogger _noopLogger = new();

  private sealed class NoopLogger : LoggerBase {
    protected override void LogImpl(
      EnumLogType logType,
      string format,
      params object[] args
    ) { }
  }

  private PropertyInfo? FindProp(string name) =>
    EditableProps.FirstOrDefault(p =>
      string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
    );

  private static bool IsEditableType(Type t) =>
    t == typeof(string)
    || t == typeof(bool)
    || t == typeof(int)
    || t == typeof(long)
    || t == typeof(float)
    || t == typeof(double);

  private static string Format(object? v) =>
    v switch {
      float f => f.ToString(CultureInfo.InvariantCulture),
      double d => d.ToString(CultureInfo.InvariantCulture),
      bool b => b ? "true" : "false",
      null => string.Empty,
      _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty,
    };

  /// <summary>Parses <paramref name="raw"/> into <paramref name="type"/>, with lenient boolean words
  /// (true/on/yes/1, false/off/no/0). <paramref name="expected"/> labels the accepted input.</summary>
  private static bool TryParse(
    Type type,
    string raw,
    out object? value,
    out string expected
  ) {
    value = null;

    if (type == typeof(string)) {
      expected = "text";
      value = raw;
      return true;
    }
    if (type == typeof(bool)) {
      expected = "true/false";
      switch (raw.Trim().ToLowerInvariant()) {
        case "true" or "on" or "yes" or "1":
          value = true;
          return true;
        case "false" or "off" or "no" or "0":
          value = false;
          return true;
        default:
          return false;
      }
    }
    if (type == typeof(int)) {
      expected = "whole number";
      if (
        int.TryParse(
          raw,
          NumberStyles.Integer,
          CultureInfo.InvariantCulture,
          out int i
        )
      ) {
        value = i;
        return true;
      }
      return false;
    }
    if (type == typeof(long)) {
      expected = "whole number";
      if (
        long.TryParse(
          raw,
          NumberStyles.Integer,
          CultureInfo.InvariantCulture,
          out long l
        )
      ) {
        value = l;
        return true;
      }
      return false;
    }
    if (type == typeof(float)) {
      expected = "number";
      if (
        float.TryParse(
          raw,
          NumberStyles.Float,
          CultureInfo.InvariantCulture,
          out float f
        )
      ) {
        value = f;
        return true;
      }
      return false;
    }
    if (type == typeof(double)) {
      expected = "number";
      if (
        double.TryParse(
          raw,
          NumberStyles.Float,
          CultureInfo.InvariantCulture,
          out double d
        )
      ) {
        value = d;
        return true;
      }
      return false;
    }

    expected = "value";
    return false;
  }

  /// <summary>The numeric value of <paramref name="v"/> as a <see cref="double"/>, or <c>null</c> for a
  /// non-numeric (string/bool) property.</summary>
  private static double? AsNumber(object? v) =>
    v switch {
      float f => f,
      double d => d,
      int i => i,
      long l => l,
      _ => null,
    };

  /// <summary>The inclusive <c>[min, max]</c> a numeric property accepts: its
  /// <see cref="ExConfigRangeAttribute"/> when present, else the baseline non-negative range
  /// <c>[0, +infinity)</c>.</summary>
  private static (double Min, double Max) RangeOf(PropertyInfo p) {
    var attr = p.GetCustomAttribute<ExConfigRangeAttribute>();
    return attr != null ? (attr.Min, attr.Max) : (0d, double.PositiveInfinity);
  }

  /// <summary>Whether <paramref name="n"/> is finite and within the property's accepted range.</summary>
  private static bool InNumericRange(PropertyInfo p, double n) {
    if (double.IsNaN(n) || double.IsInfinity(n))
      return false;
    var (min, max) = RangeOf(p);
    return n >= min && n <= max;
  }

  /// <summary>A compact range description for the edit error: <c>"0..1"</c> bounded, <c>"0+"</c> for
  /// a floor only. Avoids <c>&lt;</c>/<c>&gt;</c> for VTML safety.</summary>
  private static string FormatRange(PropertyInfo p) {
    var (min, max) = RangeOf(p);
    string lo = min.ToString(CultureInfo.InvariantCulture);
    return double.IsPositiveInfinity(max)
      ? $"{lo}+"
      : $"{lo}..{max.ToString(CultureInfo.InvariantCulture)}";
  }
  #endregion

  /// <summary>Parses a mod version (e.g. <c>"0.9.1"</c>, tolerating a <c>-prerelease</c> suffix) into a
  /// comparable <see cref="Version"/>; unparseable or empty versions sort lowest.</summary>
  private static Version ParseVersion(string? v) {
    if (string.IsNullOrWhiteSpace(v))
      return new Version(0, 0);
    int dash = v.IndexOf('-');
    if (dash >= 0)
      v = v[..dash];
    return Version.TryParse(v, out var parsed) ? parsed : new Version(0, 0);
  }

  private static int CompareVersions(string? a, string? b) =>
    ParseVersion(a).CompareTo(ParseVersion(b));
}
