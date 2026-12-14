using System;

namespace ExpandedLib.Definitions;

/// <summary>Declares the release an assembly's domain ships and the order of its releases; a def
/// marked with a release later in the order than <see cref="Ships"/> is withheld.</summary>
/// <remarks>Read by <see cref="Registries.EntityRegistry.RegisterAll"/> for the assembly's domain,
/// before any of its definitions register. A domain with no declaration ships everything.</remarks>
/// <example><code>
/// [assembly: ExShips("alpha", Order = new[] { "alpha", "later" })]
/// </code></example>
/// <param name="ships">The release the domain ships; it should be named by <see cref="Order"/>.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class ExShipsAttribute(string ships) : Attribute {
  /// <summary>The release the domain ships.</summary>
  public string Ships { get; } = ships;

  /// <summary>Every release of the domain, earliest first. Null or empty orders only
  /// <see cref="Ships"/>.</summary>
  public string[]? Order { get; set; }
}
