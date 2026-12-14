using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ExpandedLib.Testing;

/// <summary>
/// Guards where chat is written from: <c>SendMessage</c>, <c>SendLocalisedMessage</c> and
/// <c>ShowChatMessage</c> may be called only in a command handler, a method that returns
/// <c>TextCommandResult</c> or takes <c>TextCommandCallingArgs</c>, or a lambda handed to
/// <c>HandleWith</c>. The source is read as text, as <see cref="LangCallSites"/> reads it.
/// </summary>
public static class ChatSource {
  private static readonly Regex Call = new(
    @"\G(SendLocalisedMessage|SendMessage|ShowChatMessage)\s*\(",
    RegexOptions.Compiled
  );
  private static readonly Regex Handler = new(
    @"\bTextCommandResult\b|\bTextCommandCallingArgs\b",
    RegexOptions.Compiled
  );
  private static readonly Regex Control = new(
    @"^\s*(?:if|for|foreach|while|switch|using|lock|catch|try|else|do|finally|unsafe|checked|fixed)\b",
    RegexOptions.Compiled
  );
  private static readonly Regex TypeHeader = new(
    @"\b(?:class|struct|interface|enum|record|namespace)\b",
    RegexOptions.Compiled
  );
  private static readonly Regex MethodName = new(
    @"([A-Za-z_]\w*)\s*(?:<[^>()]*>)?\s*\(",
    RegexOptions.Compiled
  );

  private enum Kind {
    Block,
    Lambda,
    Method,
    Type,
  }

  /// <summary>Finds every chat call outside a command handler in the <c>*.cs</c> files under
  /// <paramref name="srcDir"/>, outside <c>bin</c>, <c>obj</c> and generated files.</summary>
  /// <remarks>A call in a lambda counts as in the method around it unless the lambda is handed to
  /// <c>HandleWith</c> or takes <c>TextCommandCallingArgs</c> itself.</remarks>
  /// <param name="srcDir">The mod's source folder, read recursively.</param>
  /// <returns>One finding per file, method and chat call name, as
  /// <c>{file}: {method} calls {call}</c> with the file relative to <paramref name="srcDir"/>; no findings
  /// when every chat call is in a command handler.</returns>
  /// <exception cref="DirectoryNotFoundException"><paramref name="srcDir"/> does not exist.</exception>
  /// <exception cref="IOException">A file cannot be read.</exception>
  public static IReadOnlyList<string> Check(string srcDir) {
    var findings = new List<string>();
    foreach (
      string path in Directory
        .EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal)
    ) {
      string rel = Path.GetRelativePath(srcDir, path).Replace('\\', '/');
      if (
        rel.StartsWith("bin/", StringComparison.Ordinal)
        || rel.StartsWith("obj/", StringComparison.Ordinal)
        || rel.Contains("/bin/", StringComparison.Ordinal)
        || rel.Contains("/obj/", StringComparison.Ordinal)
        || rel.EndsWith(".g.cs", StringComparison.Ordinal)
      )
        continue;
      foreach (string finding in InText(File.ReadAllText(path)))
        findings.Add($"{rel}: {finding}");
    }
    return findings;
  }

  private static IEnumerable<string> InText(string source) {
    string code = Blanked(source);
    var stack = new List<(Kind Kind, string Header)>();
    int statement = 0;
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var found = new List<string>();
    for (int i = 0; i < code.Length; i++) {
      char c = code[i];
      if (c == '{') {
        string header = code[statement..i];
        stack.Add((Classify(header), header));
        statement = i + 1;
      } else if (c == '}') {
        if (stack.Count > 0)
          stack.RemoveAt(stack.Count - 1);
        statement = i + 1;
      } else if (c == ';') {
        statement = i + 1;
      } else if (char.IsLetter(c) && (i == 0 || !IsWord(code[i - 1]))) {
        Match call = Call.Match(code, i);
        if (call.Success && call.Index == i) {
          string method = InHandler(stack, code[statement..i], out string name)
            ? ""
            : name;
          if (
            method.Length > 0
            && seen.Add($"{method} calls {call.Groups[1].Value}")
          )
            found.Add($"{method} calls {call.Groups[1].Value}");
        }
      }
    }
    return found;
  }

  private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

  private static Kind Classify(string header) {
    if (TypeHeader.IsMatch(header) && !header.Contains('('))
      return Kind.Type;
    if (Control.IsMatch(header))
      return Kind.Block;
    if (header.Contains("=>"))
      return Kind.Lambda;
    if (
      header.Contains('(')
      && header.Contains(')')
      && !Regex.IsMatch(header, @"\bnew\b")
    )
      return Kind.Method;
    return Kind.Block;
  }

  private static bool InHandler(
    List<(Kind Kind, string Header)> stack,
    string statementHead,
    out string name
  ) {
    name = "(outside a method)";
    for (int i = stack.Count - 1; i >= 0; i--) {
      (Kind kind, string header) = stack[i];
      if (kind == Kind.Type)
        return false;
      if (kind is Kind.Lambda or Kind.Method) {
        if (Handler.IsMatch(header) || header.Contains("HandleWith"))
          return true;
        if (kind == Kind.Method) {
          Match m = MethodName.Match(header.Trim());
          name = m.Success ? m.Groups[1].Value : "(method)";
          return false;
        }
      }
    }
    return Handler.IsMatch(statementHead);
  }

  /// <summary>The source with comments and the contents of string and character literals
  /// replaced by spaces, newlines and length kept.</summary>
  private static string Blanked(string source) {
    var sb = new StringBuilder(source.Length);
    int i = 0;
    while (i < source.Length) {
      char c = source[i];
      if (c == '/' && i + 1 < source.Length && source[i + 1] == '/') {
        while (i < source.Length && source[i] != '\n') {
          sb.Append(' ');
          i++;
        }
      } else if (c == '/' && i + 1 < source.Length && source[i + 1] == '*') {
        int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
        end = end < 0 ? source.Length : end + 2;
        for (; i < end; i++)
          sb.Append(source[i] == '\n' ? '\n' : ' ');
      } else if (c == '"') {
        int quotes = 0;
        while (i + quotes < source.Length && source[i + quotes] == '"')
          quotes++;
        bool verbatim =
          i > 0
          && (
            source[i - 1] == '@'
            || (i > 1 && source[i - 2] == '@' && source[i - 1] == '$')
          );
        if (quotes >= 3) {
          string close = new('"', quotes);
          int end = source.IndexOf(close, i + quotes, StringComparison.Ordinal);
          end = end < 0 ? source.Length : end + quotes;
          for (; i < end; i++)
            sb.Append(source[i] == '\n' ? '\n' : ' ');
        } else {
          sb.Append(' ');
          i++;
          while (i < source.Length) {
            if (source[i] == '"') {
              if (verbatim && i + 1 < source.Length && source[i + 1] == '"') {
                sb.Append("  ");
                i += 2;
                continue;
              }
              sb.Append(' ');
              i++;
              break;
            }
            if (!verbatim && source[i] == '\\' && i + 1 < source.Length) {
              sb.Append("  ");
              i += 2;
              continue;
            }
            sb.Append(source[i] == '\n' ? '\n' : ' ');
            i++;
          }
        }
      } else if (c == '\'') {
        int end = i + 1;
        while (
          end < source.Length && source[end] != '\'' && source[end] != '\n'
        ) {
          if (source[end] == '\\')
            end++;
          end++;
        }
        end = Math.Min(end + 1, source.Length);
        for (; i < end; i++)
          sb.Append(' ');
      } else {
        sb.Append(c);
        i++;
      }
    }
    return sb.ToString();
  }
}
