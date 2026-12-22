using Newtonsoft.Json.Linq;

namespace ExpandedLib.Scenarios;

/// <summary>The picks of a <c>craft</c> step's <c>with</c>, shared by the harness and the live runner: an input's
/// pick is a code, an object <c>{ code, grade? }</c> that lays a stack of that code at that grade, or an array of
/// either, one for each input of that name in the order's slot order.</summary>
internal static class SetupCraftWith
{
  /// <summary>Checks one pick of <c>with</c>.</summary>
  /// <param name="pick">The pick's value.</param>
  /// <param name="at">Where the pick sits in the file, for a refusal.</param>
  /// <exception cref="SetupFileException">The pick is neither a string, an object of a string <c>code</c> and
  /// an optional whole <c>grade</c> of at least 1, nor a non-empty array of those.</exception>
  public static void Validate(JToken? pick, SetupJson.Where at)
  {
    if (pick is JArray list)
    {
      if (list.Count == 0)
        throw at.Fail("takes at least one pick.");
      for (int i = 0; i < list.Count; i++)
        ValidateOne(list[i], at.In($"[{i}]"));
      return;
    }
    ValidateOne(pick, at);
  }

  private static void ValidateOne(JToken? pick, SetupJson.Where at)
  {
    if (pick is not JObject o)
    {
      SetupJson.String(pick, at);
      return;
    }
    SetupJson.RefuseUnknown(o, at, "code", "grade");
    SetupJson.String(o["code"], at.In("code"));
    if (o["grade"] != null && SetupJson.Integer(o["grade"], at.In("grade")) < 1)
      throw at.In("grade").Fail("takes a whole number of at least 1.");
  }

  /// <summary>The grade the pick for an input asks for.</summary>
  /// <param name="pick">The input's pick from <see cref="Pick"/>.</param>
  /// <returns>The grade, or null when the pick names none.</returns>
  public static int? Grade(JToken? pick) =>
    pick is JObject o ? (int?)o["grade"] : null;
}
