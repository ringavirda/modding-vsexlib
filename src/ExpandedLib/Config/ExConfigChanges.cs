using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.Config;

/// <summary>One config value whose formatted text changed.</summary>
/// <param name="Section">The register's mod id.</param>
/// <param name="Key">The value's canonical name.</param>
/// <param name="Old">The value before, as the register formats it.</param>
/// <param name="New">The value after, as the register formats it.</param>
/// <param name="Side">The half that holds the changed value.</param>
internal readonly record struct ExConfigChange(
  string Section,
  string Key,
  string Old,
  string New,
  EnumAppSide Side
);

/// <summary>The notice every <see cref="ExConfigRegister{TConfig}"/> raises when a value changes, by any cause.
/// Handlers run on the thread that changed the value.</summary>
internal static class ExConfigChanges {
  public static event Action<ExConfigChange>? Changed;

  public static void Raise(ExConfigChange change) => Changed?.Invoke(change);

  /// <summary>The targets of the handlers now subscribed.</summary>
  public static IReadOnlyList<object?> Subscribers() =>
    [.. Changed?.GetInvocationList().Select(d => d.Target) ?? []];
}
