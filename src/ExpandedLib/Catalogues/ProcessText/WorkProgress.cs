using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>
/// The attributes a piece taken out of a station part worked carries, the same on every station: the route or job it
/// was on, the steps it had finished, how far its current step had gone and the diagram that fixed its job. A station
/// that takes the piece again resumes from them.
/// </summary>
public static class WorkProgress {
  /// <summary>Steps of the route already done, a whole number.</summary>
  public const string StepKey = "workStep";

  /// <summary>How far the current step had gone, a float: hits done or seconds held on a bench route, strokes
  /// turned or joules delivered on a machine job.</summary>
  public const string WithinKey = "workWithin";

  /// <summary>The route or job: a grid recipe's name on a bench, <see cref="MachineRoute"/> on a machine.</summary>
  public const string RouteKey = "workRoute";

  /// <summary>The code of the diagram that fixed the job among several on one input; absent for none.</summary>
  public const string FixtureKey = "workFixture";

  /// <summary>True on a piece turned over for the second part of its machine job; absent otherwise.</summary>
  public const string TurnedKey = "workTurned";

  /// <summary>The step attribute of saves made before the attributes were shared; read, never written.</summary>
  public const string LegacyStepKey = "viceStep";

  /// <summary>The within attribute of saves made before the attributes were shared; read, never written.</summary>
  public const string LegacyWithinKey = "viceWithin";

  /// <summary>The route attribute of saves made before the attributes were shared; read, never written.</summary>
  public const string LegacyRouteKey = "viceRoute";

  private const string MachinePrefix = "machine:";

  /// <summary>The route of a job a machine kind does.</summary>
  /// <param name="kindCode">Domain-qualified code of the machine kind.</param>
  /// <param name="step">The kind's step the job runs under.</param>
  /// <returns>The value of <see cref="RouteKey"/> for that job.</returns>
  public static string MachineRoute(string kindCode, string step) =>
    MachinePrefix + kindCode + ":" + step;

  /// <summary>Splits a route made by <see cref="MachineRoute"/>.</summary>
  /// <param name="route">A route; null for none.</param>
  /// <param name="kindCode">The machine kind's code, when the route is a machine's.</param>
  /// <param name="step">The kind's step, when the route is a machine's.</param>
  /// <returns>False for a null route, a bench's recipe name or a malformed route.</returns>
  public static bool TryParseMachine(
    string? route,
    out string kindCode,
    out string step
  ) {
    kindCode = step = "";
    if (
      route is null
      || !route.StartsWith(MachinePrefix, System.StringComparison.Ordinal)
    )
      return false;
    string rest = route[MachinePrefix.Length..];
    int cut = rest.LastIndexOf(':');
    if (cut <= 0 || cut == rest.Length - 1)
      return false;
    kindCode = rest[..cut];
    step = rest[(cut + 1)..];
    return true;
  }

  /// <summary>Steps of the route already done.</summary>
  /// <param name="attributes">A stack's attributes; null for none.</param>
  /// <returns>The step count, the legacy attribute when the current one is absent; 0 for none.</returns>
  public static int Step(ITreeAttribute? attributes) =>
    attributes is null ? 0
    : attributes.HasAttribute(StepKey) ? attributes.GetInt(StepKey)
    : attributes.GetInt(LegacyStepKey);

  /// <summary>How far the current step had gone.</summary>
  /// <param name="attributes">A stack's attributes; null for none.</param>
  /// <returns>As <see cref="WithinKey"/>, the legacy attribute when the current one is absent; 0 for none.</returns>
  public static float Within(ITreeAttribute? attributes) =>
    attributes is null ? 0f
    : attributes.HasAttribute(WithinKey) ? attributes.GetFloat(WithinKey)
    : attributes.GetFloat(LegacyWithinKey);

  /// <summary>The route or job the piece was on.</summary>
  /// <param name="attributes">A stack's attributes; null for none.</param>
  /// <returns>The route, the legacy attribute when the current one is absent; null for none.</returns>
  public static string? Route(ITreeAttribute? attributes) =>
    attributes is null ? null
    : attributes.HasAttribute(RouteKey) ? attributes.GetString(RouteKey)
    : attributes.GetString(LegacyRouteKey);

  /// <summary>Removes every progress attribute, current and legacy.</summary>
  /// <param name="attributes">A stack's attributes; null for none.</param>
  public static void Clear(ITreeAttribute? attributes) {
    if (attributes is null)
      return;
    attributes.RemoveAttribute(StepKey);
    attributes.RemoveAttribute(WithinKey);
    attributes.RemoveAttribute(RouteKey);
    attributes.RemoveAttribute(FixtureKey);
    attributes.RemoveAttribute(TurnedKey);
    attributes.RemoveAttribute(LegacyStepKey);
    attributes.RemoveAttribute(LegacyWithinKey);
    attributes.RemoveAttribute(LegacyRouteKey);
  }
}
