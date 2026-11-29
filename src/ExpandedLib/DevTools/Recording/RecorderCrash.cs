#if GAME_GE_1_22
using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;

namespace ExpandedLib.DevTools;

/// <summary>Reads a crash out of one log call, as the game's exception logging and crash reporter format it.</summary>
internal static class RecorderCrash
{
  /// <summary>The longest stack text kept, in characters; the rest is cut and <c>stackCut</c> set.</summary>
  public const int StackChars = 16000;

  private const string ExceptionFormat = "Exception: {0}\n{1}{2}";
  private const string ReportMark = ": Critical error occurred";
  private const string ModsMark = " in the following mod";
  private const string LoadedMark = "Loaded Mods:";
  private const string HarmonyMark = "Involved Harmony IDs:";
  private const string WrittenMark = "Crash written to file";

  /// <summary>The crash a log call reports.</summary>
  /// <param name="type">The log line's level; only Fatal is read.</param>
  /// <param name="format">The format string as passed to the logger.</param>
  /// <param name="args">Its arguments; may be null or short.</param>
  /// <returns>The entry's fields (error, stack, optional mods and stackCut) without kind, t, side, thread or costMs;
  /// null when the call is not one of the two crash shapes. Never throws.</returns>
  public static JObject? Read(EnumLogType type, string format, object?[]? args)
  {
    if (type != EnumLogType.Fatal)
      return null;
    try
    {
      if (format == ExceptionFormat && args is { Length: >= 3 })
        return Fields(
          args[0]?.ToString() ?? "",
          (args[1]?.ToString() ?? "") + (args[2]?.ToString() ?? ""),
          null
        );
      if (
        format == "{0}"
        && args is { Length: >= 1 }
        && args[0] is string report
      )
        return Report(report);
    }
    catch (Exception)
    {
      return null;
    }
    return null;
  }

  private static JObject? Report(string report)
  {
    string[] lines = report.Replace("\r", "").Split('\n');
    int head = Array.FindIndex(lines, l => l.Contains(ReportMark));
    if (head < 0)
      return null;
    JArray? mods = null;
    int mark = lines[head].IndexOf(ModsMark, StringComparison.Ordinal);
    int colon =
      mark < 0
        ? -1
        : lines[head]
          .IndexOf(": ", mark + ModsMark.Length, StringComparison.Ordinal);
    if (colon >= 0)
      mods = new JArray(
        lines[head]
          [(colon + 2)..]
          .Split(
            ',',
            StringSplitOptions.TrimEntries
              | StringSplitOptions.RemoveEmptyEntries
          )
      );
    int at = head + 1;
    while (
      at < lines.Length
      && (
        lines[at].StartsWith(LoadedMark, StringComparison.Ordinal)
        || lines[at].StartsWith(HarmonyMark, StringComparison.Ordinal)
      )
    )
      at++;
    if (at >= lines.Length)
      return null;
    string[] rest = lines
      .Skip(at + 1)
      .TakeWhile(l => !l.StartsWith(WrittenMark, StringComparison.Ordinal))
      .ToArray();
    return Fields(lines[at], string.Join("\n", rest), mods);
  }

  private static JObject Fields(string error, string stack, JArray? mods)
  {
    var fields = new JObject { ["error"] = error };
    if (stack.Length > StackChars)
    {
      fields["stack"] = stack[..StackChars];
      fields["stackCut"] = true;
    }
    else
      fields["stack"] = stack;
    if (mods is { Count: > 0 })
      fields["mods"] = mods;
    return fields;
  }
}
#endif
