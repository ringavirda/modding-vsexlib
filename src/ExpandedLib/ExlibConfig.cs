using System.ComponentModel;
using ExpandedLib.Config;

namespace ExpandedLib;

/// <summary>
/// JSON-serializable gameplay tunables owned by the shared library (<c>exlib</c>), loaded from the
/// <c>exlib</c> section of <c>ModConfig/ex_values.json</c>. Gas and liquid volumes are litres; molten
/// flow is in canal units.
/// </summary>
[ExConfigRegister(
  "ex_values.json",
  "exlib",
  LegacyFileNames = new string[] { "exlib_values.json" },
  Manageable = true
)]
[EditorBrowsable(EditorBrowsableState.Never)]
public class ExlibConfig : IExVersionedConfig {
  /// <summary>Mod version that last wrote this file. Managed by the config store - do not set by hand.</summary>
  public string? ConfigVersion { get; set; }

  /// <summary>Version-driven default resets, for a tunable whose new default must replace a tuned
  /// value too.</summary>
  public static readonly ExConfigMigration[] Migrations = [];

  #region World
  /// <summary>World ambient reference temperature (C) used by machine heat models.</summary>
  public float AmbientTemperature { get; set; } = 20f;
  #endregion

  #region Fast-forward
  /// <summary>Milliseconds of real time one network listener call spends replaying the game time a group missed; every due group still gets one step a call. 0 replays the whole gap in one call.</summary>
  [ExConfigRange(0, 200)]
  public int FastForwardBudgetMs { get; set; } = 20;

  /// <summary>Machine seconds (120 to a game hour) of a gap a replay steps exactly; the rest of a longer gap is skipped.</summary>
  [ExConfigRange(1, 86_400)]
  public int FastForwardExactSeconds { get; set; } = 1440;
  #endregion

  #region Diagnostics
  /// <summary>Whether the server runs <c>ExpandedLib.Checks.ExlibChecks.All</c> at
  /// <c>EnumServerRunPhase.GameReady</c>, after every mod's <c>StartServerSide</c>, and logs the
  /// results.</summary>
  public bool RunChecksOnLoad { get; set; } = true;

  /// <summary>Whether <c>/exmod record start</c> may begin a recording on this server; off, only
  /// <c>.exmod record</c> (the client half alone) still starts one. Read at <c>start</c>. Off by
  /// default: a world that records sets it in <c>ex_values.json</c>.</summary>
  public bool AllowPlayRecorder { get; set; } = false;
  #endregion
}
