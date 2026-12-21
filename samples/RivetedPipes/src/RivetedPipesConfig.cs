using ExpandedLib.Config;

namespace RivetedPipes;

/// <summary>The riveted tier's tunables, generated into a typed <c>RivetedPipesValues</c> accessor.</summary>
[ExConfigRegister("rivetedpipes.json", "rivetedpipes", Manageable = true)]
public class RivetedPipesConfig : IExVersionedConfig {
  /// <summary>Mod version that last wrote this file. Managed by the config store - do not set by hand.</summary>
  public string? ConfigVersion { get; set; }

  /// <summary>Pressure (atm) above which a plain riveted segment bursts; 0.1 to 50.</summary>
  [ExConfigRange(0.1f, 50f)]
  public float RivetedPipeBurstPressure { get; set; } = 2.5f;

  /// <summary>Litres per second a plain riveted segment will pass; 1 to 1000.</summary>
  [ExConfigRange(1f, 1000f)]
  public float RivetedPipeThroughput { get; set; } = 50f;
}
