using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace ExpandedLib.Testing;

/// <summary>Guards the frame time of render-frame handlers: a handler reads its <c>deltaTime</c> only
/// through <c>ClientFrame.Dt</c>, so nothing it advances moves while the game is paused.</summary>
public static class RenderFrameTime {
  private static readonly Regex Handler = new(
    @"void\s+OnRenderFrame\s*\(\s*float\s+(?<dt>\w+)\s*,\s*EnumRenderStage\s+\w+\s*\)\s*(?<open>=>|\{)",
    RegexOptions.Compiled
  );

  private static readonly Regex Comment = new(
    @"//[^\n]*|/\*.*?\*/",
    RegexOptions.Compiled | RegexOptions.Singleline
  );

  /// <summary>Every read of a render-frame handler's frame-time parameter that is not the second
  /// argument of <c>ClientFrame.Dt</c>.</summary>
  /// <param name="sourceFiles">C# files to read; each is read whole, comments blanked.</param>
  /// <returns>One line per read, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> Unguarded(IEnumerable<string> sourceFiles) {
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = Comment.Replace(
        File.ReadAllText(file),
        m => Regex.Replace(m.Value, @"[^\n]", " ")
      );
      foreach (Match handler in Handler.Matches(text)) {
        string dt = handler.Groups["dt"].Value;
        int end = BodyEnd(
          text,
          handler.Index + handler.Length,
          handler.Groups["open"].Value == "{"
        );
        var use = new Regex(@"\b" + dt + @"\b");
        var guarded = new Regex(
          @"ClientFrame\s*\.\s*Dt\s*\(\s*[\w.?!]+\s*,\s*$"
        );
        foreach (
          Match read in use.Matches(text, handler.Index + handler.Length)
        ) {
          if (read.Index >= end)
            break;
          if (
            guarded.IsMatch(
              text.Substring(0, read.Index)[^Math.Min(read.Index, 80)..]
            )
          )
            continue;
          int line = 1 + text.AsSpan(0, read.Index).Count('\n');
          offenders.Add(
            $"{Path.GetFileName(file)}:{line}: OnRenderFrame reads {dt} outside ClientFrame.Dt"
          );
        }
      }
    }
    return offenders;
  }

  private static int BodyEnd(string text, int from, bool block) {
    if (!block)
      return text.IndexOf(';', from) is var semi and >= 0 ? semi : text.Length;
    int depth = 1;
    int i = from;
    for (; i < text.Length && depth > 0; i++)
      depth +=
        text[i] == '{' ? 1
        : text[i] == '}' ? -1
        : 0;
    return i;
  }
}
