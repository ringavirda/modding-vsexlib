using System;

namespace ExpandedLib.Definitions;

/// <summary>Marks asset files of an assembly's domain as belonging to a release; a process whose
/// domain ships an earlier release drops them from the asset manager before the game's patch
/// loader reads <c>patches/</c>.</summary>
/// <remarks>Read by <see cref="Registries.EntityRegistry.RegisterAll"/> for the assembly's domain.
/// The test harness's <c>TestWorld.LoadAsShipped</c> drops them as well; every other harness load
/// ships every release and keeps them.</remarks>
/// <example><code>
/// [assembly: ExReleaseAssets("later", "patches/vanilla/workitem-steel.json")]
/// </code></example>
/// <param name="release">The release the files belong to.</param>
/// <param name="paths">Paths relative to the domain's assets root, with the extension.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ExReleaseAssetsAttribute(
  string release,
  params string[] paths
) : Attribute {
  /// <summary>The release the files belong to.</summary>
  public string Release { get; } = release;

  /// <summary>The files' paths relative to the domain's assets root.</summary>
  public string[] Paths { get; } = paths;
}
