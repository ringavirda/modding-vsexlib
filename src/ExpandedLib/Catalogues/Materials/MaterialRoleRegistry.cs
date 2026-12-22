using System;
using System.Collections.Generic;
using System.Linq;
using ExpandedLib.Registries;
using Vintagestory.API.Common;

namespace ExpandedLib.Catalogues;

/// <summary>
/// Process-wide catalogue of material-role assignments (<see cref="MaterialRoleDef"/>), consulted to
/// tell flux, fuel, ore, scrap and charge apart. A read before the load returns false rather than
/// throwing.
/// </summary>
public static class MaterialRoleRegistry {
  // A def with its code parsed once, at registration: a lookup runs for every charge band of a furnace tick.
  private readonly record struct Grant(
    MaterialRoleDef Def,
    AssetLocation? Code
  );

  // Role token (case-insensitive) -> the defs granting it. Several defs can grant one role.
  private static readonly Dictionary<string, List<Grant>> _byRole = new(
    StringComparer.OrdinalIgnoreCase
  );

  /// <summary>Code contributions to this registry, invoked by <see cref="MaterialRoleLoader"/> after
  /// its JSON overlay on every load; emptied when a world starts loading.</summary>
  public static CatalogueContributors Contributors { get; } = new();

  #region Registration
  /// <summary>Registers a role assignment. A def with no role, or with neither code nor path prefix,
  /// is ignored (it could never match).</summary>
  public static void Register(MaterialRoleDef def) {
    if (
      def == null
      || string.IsNullOrEmpty(def.Role)
      || (
        string.IsNullOrEmpty(def.Code) && string.IsNullOrEmpty(def.PathPrefix)
      )
    )
      return;
    if (!_byRole.TryGetValue(def.Role, out List<Grant>? list))
      _byRole[def.Role] = list = new List<Grant>();
    list.Add(
      new Grant(def, def.Code == null ? null : new AssetLocation(def.Code))
    );
  }

  /// <summary>Drops every registered role assignment. The loader clears before repopulating on each
  /// world load; contributors are kept and re-invoked after the clear.</summary>
  public static void Clear() => _byRole.Clear();

  /// <summary>Forwards to <see cref="Contributors"/>' <c>Register</c>. Call from the mod's
  /// <c>Start</c>, which runs once per world.</summary>
  public static void RegisterContributor(Action<ICoreAPI> contributor) =>
    Contributors.Register(contributor);

  /// <summary>Forwards to <see cref="Contributors"/>' <c>Clear</c>.</summary>
  public static void ClearContributors() => Contributors.Clear();

  /// <summary>Drops every role assignment and every contributor; run when a world starts
  /// loading.</summary>
  internal static void ResetForWorld() {
    Clear();
    ClearContributors();
  }

  /// <summary>Runs every registered contributor against <paramref name="api"/>. Called by the loader
  /// after clearing and overlaying the JSON.</summary>
  internal static void InvokeContributors(ICoreAPI api) =>
    Contributors.Invoke(api, api.Logger);
  #endregion

  #region Lookup
  /// <summary>True when <paramref name="loc"/> has role <paramref name="role"/>, by exact code or path
  /// prefix.</summary>
  public static bool IsRole(string role, AssetLocation loc) {
    if (
      loc == null
      || !_byRole.TryGetValue(role, out List<Grant>? list)
    )
      return false;
    foreach (Grant grant in list)
      if (Matches(grant, loc))
        return true;
    return false;
  }

  /// <summary>True when a stack's collectible has role <paramref name="role"/>. Null-safe.</summary>
  public static bool IsRole(string role, ItemStack? stack) =>
    stack?.Collectible?.Code != null && IsRole(role, stack.Collectible.Code);

  /// <summary>The <see cref="MaterialRoleDef.Value"/> of the first def of <paramref name="role"/> that
  /// matches <paramref name="loc"/> and carries a value, else <paramref name="fallback"/>.</summary>
  public static float ValueOf(
    string role,
    AssetLocation loc,
    float fallback = 1f
  ) {
    if (
      loc != null
      && _byRole.TryGetValue(role, out List<Grant>? list)
    ) {
      foreach (Grant grant in list)
        if (Matches(grant, loc) && grant.Def.Value.HasValue)
          return grant.Def.Value.Value;
    }
    return fallback;
  }

  /// <summary>The value of the role a stack's collectible carries. Null-safe.</summary>
  public static float ValueOf(
    string role,
    ItemStack? stack,
    float fallback = 1f
  ) =>
    stack?.Collectible?.Code != null
      ? ValueOf(role, stack.Collectible.Code, fallback)
      : fallback;

  /// <summary>Every def registered under <paramref name="role"/> (empty when none).</summary>
  public static IEnumerable<MaterialRoleDef> OfRole(string role) =>
    _byRole.TryGetValue(role, out List<Grant>? list)
      ? list.Select(grant => grant.Def)
      : Array.Empty<MaterialRoleDef>();
  #endregion

  #region Matching + normalisation (mirrors MetalRegistry)
  // Code is exact and domain-normalised; PathPrefix is a domain-blind StartsWith on the path segment.
  private static bool Matches(Grant grant, AssetLocation loc) =>
    (
      grant.Code != null
      && grant.Code.Path == loc.Path
      && grant.Code.Domain == loc.Domain
    )
    || (
      grant.Def.PathPrefix != null
      && loc.Path.StartsWith(grant.Def.PathPrefix, StringComparison.Ordinal)
    );
  #endregion
}
