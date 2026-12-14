using System;

namespace ExpandedLib.Definitions;

/// <summary>Marks handbook descriptors of an assembly's domain as belonging to a release; a client
/// whose domain ships an earlier release drops them before the handbook reads them.</summary>
/// <remarks>Read by <see cref="Registries.EntityRegistry.RegisterAll"/> for the assembly's domain.
/// The handbook's <c>reloadhandbook</c> command reloads the descriptors and brings them back for
/// the session.</remarks>
/// <example><code>
/// [assembly: ExReleasePages("later", "05-steampower", "06-lathe")]
/// </code></example>
/// <param name="release">The release the pages belong to.</param>
/// <param name="names">File names of <c>config/handbook/{name}.json</c>, without folder or
/// extension.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ExReleasePagesAttribute(
  string release,
  params string[] names
) : Attribute {
  /// <summary>The release the pages belong to.</summary>
  public string Release { get; } = release;

  /// <summary>The descriptors' file names.</summary>
  public string[] Names { get; } = names;
}
