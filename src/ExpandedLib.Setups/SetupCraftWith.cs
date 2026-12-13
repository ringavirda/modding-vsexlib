using Newtonsoft.Json.Linq;

namespace ExpandedLib.Scenarios;

/// <summary>The picks of a <c>craft</c> step's <c>with</c>, shared by the harness and the live runner: an input's
/// pick is a code, or an object <c>{ code, grade? }</c> that lays a stack of that code at that grade.</summary>
internal static class SetupCraftWith {
  /// <summary>Checks one pick of <c>with</c>.</summary>
  /// <param name="pick">The pick's value.</param>
  /// <param name="at">Where the pick sits in the file, for a refusal.</param>
  /// <exception cref="SetupFileException">The pick is neither a string nor an object of a string
  /// <c>code</c> and an optional whole <c>grade</c> of at least 1.</exception>
  public static void Validate(JToken? pick, SetupJson.Where at) {
    if (pick is not JObject o) {
      SetupJson.String(pick, at);
      return;
    }
    SetupJson.RefuseUnknown(o, at, "code", "grade");
    SetupJson.String(o["code"], at.In("code"));
    if (o["grade"] != null && SetupJson.Integer(o["grade"], at.In("grade")) < 1)
      throw at.In("grade").Fail("takes a whole number of at least 1.");
  }

  /// <summary>The grade the pick for <paramref name="input"/> asks for.</summary>
  /// <param name="with">The step's <c>with</c>; null for none.</param>
  /// <param name="input">The input's name.</param>
  /// <returns>The grade, or null when the pick names none or the input has no pick.</returns>
  public static int? Grade(JObject? with, string input) =>
    with?[input] is JObject o ? (int?)o["grade"] : null;
}
