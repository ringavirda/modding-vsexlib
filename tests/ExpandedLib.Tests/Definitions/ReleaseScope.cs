using System;
using ExpandedLib.Definitions;

namespace ExpandedLib.Tests;

/// <summary>Empties the definition registry and clears the release override and environment for a
/// test, restoring both when disposed.</summary>
internal sealed class ReleaseScope : IDisposable {
  private readonly string? _override = ExReleases.Override;
  private readonly string? _env = ExReleases.Env;

  internal ReleaseScope() {
    ExDefinitions.Clear();
    ExDefinitions.Logger = null;
    ExReleases.Override = null;
    ExReleases.Env = null;
  }

  public void Dispose() {
    ExDefinitions.Clear();
    ExDefinitions.Logger = null;
    ExReleases.Override = _override;
    ExReleases.Env = _env;
  }
}
