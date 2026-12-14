#if GAME_GE_1_22
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.DevTools;

/// <summary>A block position, absolute or relative to a recording's origin.</summary>
internal readonly record struct RecorderPos(int X, int Y, int Z);

/// <summary>A held stack: item code, count, and temperature in degrees C.</summary>
internal readonly record struct RecorderStack(
  string Code,
  int Count,
  double Temperature
);

/// <summary>A point inside a block, each axis 0 to 1.</summary>
internal readonly record struct RecorderHit(double X, double Y, double Z);

/// <summary>Builds the setup step an action is written as, from plain facts. Every key it writes is one the
/// setup format accepts for that step kind.</summary>
internal static class RecorderSteps
{
  /// <summary>Held stacks cooler than this (degrees C) are written without a temperature.</summary>
  public const double MinTemperature = 30;

  /// <summary>An interact held shorter than this (seconds) is written without <c>seconds</c>.</summary>
  public const double MinSeconds = 0.25;

  /// <summary><c>{"place":{code, at}}</c>; <c>by</c> is left out.</summary>
  public static JObject Place(
    RecorderPos at,
    RecorderPos origin,
    string code
  ) =>
    Step(
      "place",
      new JObject { ["code"] = code, ["at"] = Relative(at, origin) }
    );

  /// <summary><c>{"assemble":{gesture, at, code?, result}}</c>: one hand-assembly gesture, with the code of the part
  /// it was done with (null leaves it out) and <c>ok</c> or the refusal code as the result.</summary>
  public static JObject Assemble(
    RecorderPos at,
    RecorderPos origin,
    string gesture,
    string? code,
    string result
  )
  {
    var body = new JObject
    {
      ["gesture"] = gesture,
      ["at"] = Relative(at, origin),
    };
    if (code != null)
      body["code"] = code;
    body["result"] = result;
    return Step("assemble", body);
  }

  /// <summary><c>{"break":{at, with?, sneak?}}</c>; <c>sneak</c> is written only when true.</summary>
  public static JObject Break(
    RecorderPos at,
    RecorderPos origin,
    RecorderStack? held,
    bool sneak
  )
  {
    var body = new JObject { ["at"] = Relative(at, origin) };
    With(body, held);
    if (sneak)
      body["sneak"] = true;
    return Step("break", body);
  }

  /// <summary><c>{"interact":{at, with?, keys?, face?, seconds?, control?, hit?}}</c>. <c>hit</c> is
  /// written only with <paramref name="control"/>, in block units to 3 decimals; <c>seconds</c> only at or
  /// above <see cref="MinSeconds"/>, to 2 decimals.</summary>
  /// <param name="face">The one-letter face code, or null.</param>
  /// <param name="control">The selected <c>SelectionBoxId</c>, or null.</param>
  public static JObject Interact(
    RecorderPos at,
    RecorderPos origin,
    RecorderStack? held,
    IReadOnlyList<string> keys,
    string? face,
    double seconds,
    string? control,
    RecorderHit? hit
  )
  {
    var body = new JObject { ["at"] = Relative(at, origin) };
    With(body, held);
    Keys(body, keys);
    if (face != null)
      body["face"] = face;
    if (seconds >= MinSeconds)
      body["seconds"] = Math.Round(seconds, 2);
    if (control != null)
    {
      body["control"] = control;
      if (hit is { } h)
        body["hit"] = new JArray(
          Math.Round(h.X, 3),
          Math.Round(h.Y, 3),
          Math.Round(h.Z, 3)
        );
    }
    return Step("interact", body);
  }

  /// <summary><c>{"use":{at, with?, keys?, seconds, hit?}}</c>. <c>seconds</c> is always written, to 2
  /// decimals. <paramref name="hit"/> is written, in whole sixteenths, only when a box
  /// <paramref name="control"/> was selected; the step has no <c>control</c> key, so it is not written.</summary>
  public static JObject Use(
    RecorderPos at,
    RecorderPos origin,
    RecorderStack? held,
    IReadOnlyList<string> keys,
    string? face,
    double seconds,
    string? control,
    RecorderHit? hit
  )
  {
    var body = new JObject { ["at"] = Relative(at, origin) };
    With(body, held);
    Keys(body, keys);
    if (face != null)
      body["face"] = face;
    body["seconds"] = Math.Round(seconds, 2);
    if (control != null && hit is { } h)
      body["hit"] = new JArray(
        (int)Math.Round(h.X * 16),
        (int)Math.Round(h.Y * 16),
        (int)Math.Round(h.Z * 16)
      );
    return Step("use", body);
  }

  /// <summary><c>{"select":{slot}}</c>.</summary>
  public static JObject Select(int slot) =>
    Step("select", new JObject { ["slot"] = slot });

  /// <summary><c>{"window":{at, put:{slot, stack, count?}}}</c>; <c>count</c> is written only above 1.</summary>
  public static JObject WindowPut(
    RecorderPos at,
    RecorderPos origin,
    int slot,
    string code,
    int count
  )
  {
    var put = new JObject { ["slot"] = slot, ["stack"] = code };
    if (count != 1)
      put["count"] = count;
    return Step(
      "window",
      new JObject { ["at"] = Relative(at, origin), ["put"] = put }
    );
  }

  /// <summary><c>{"window":{at, take:{slot}}}</c>.</summary>
  public static JObject WindowTake(
    RecorderPos at,
    RecorderPos origin,
    int slot
  ) =>
    Step(
      "window",
      new JObject
      {
        ["at"] = Relative(at, origin),
        ["take"] = new JObject { ["slot"] = slot },
      }
    );

  /// <summary>The one-letter face code for a facing code such as <c>north</c> or <c>up</c>; null for an
  /// unknown one.</summary>
  public static string? FaceLetter(string? facingCode) =>
    facingCode switch
    {
      "north" => "n",
      "east" => "e",
      "south" => "s",
      "west" => "w",
      "up" => "u",
      "down" => "d",
      _ => null,
    };

  private static JObject Step(string kind, JObject body) =>
    new() { [kind] = body };

  private static JArray Relative(RecorderPos at, RecorderPos origin) =>
    new(at.X - origin.X, at.Y - origin.Y, at.Z - origin.Z);

  private static void Keys(JObject body, IReadOnlyList<string> keys)
  {
    if (keys.Count > 0)
      body["keys"] = new JArray(keys);
  }

  private static void With(JObject body, RecorderStack? held)
  {
    if (held is not { } s)
      return;
    var with = new JObject { ["stack"] = s.Code };
    if (s.Count != 1)
      with["count"] = s.Count;
    if (s.Temperature >= MinTemperature)
      with["temperature"] = (int)Math.Round(s.Temperature);
    body["with"] = with;
  }
}
#endif
