using System.Collections.Generic;
using System.Text;

namespace ExpandedLib.Helpers;

/// <summary>Picks one concrete choice out of a wildcard code path, the way a rig or a scenario
/// fills a layout cell.</summary>
internal static class ExWildcards {
  /// <summary>Collapses every alternation group of <paramref name="path"/>, <c>@(a|b)</c> or a
  /// bare <c>(a|b)</c>, to its first branch, a branch's own nested alternation included. An
  /// unbalanced <c>(</c> is kept as written; <c>*</c> and every other character are kept.</summary>
  internal static string FirstAlternative(string path) {
    var sb = new StringBuilder();
    int i = 0;
    while (i < path.Length) {
      bool tagged = path[i] == '@' && i + 1 < path.Length && path[i + 1] == '(';
      if (!tagged && path[i] != '(') {
        sb.Append(path[i++]);
        continue;
      }

      int open = tagged ? i + 1 : i;
      int close = MatchingParen(path, open);
      if (close < 0) {
        sb.Append(path[i++]);
        continue;
      }

      sb.Append(
        FirstAlternative(
          FirstBranch(path.Substring(open + 1, close - open - 1))
        )
      );
      i = close + 1;
    }
    return sb.ToString();
  }

  /// <summary>The branches of the regex <paramref name="pattern"/> with its alternation groups,
  /// <c>(a|b)</c> and <c>@(a|b)</c>, multiplied out in the order the pattern writes them. A group a
  /// quantifier follows, a <c>(?</c> group and an unbalanced <c>(</c> are kept as written.</summary>
  internal static IEnumerable<string> Alternatives(string pattern) {
    int depth = 0;
    int start = 0;
    for (int i = 0; i <= pattern.Length; i++) {
      if (i < pattern.Length && pattern[i] == '(')
        depth++;
      else if (i < pattern.Length && pattern[i] == ')')
        depth--;
      else if (i == pattern.Length || (pattern[i] == '|' && depth == 0)) {
        foreach (string expanded in Expand(pattern[start..i]))
          yield return expanded;
        start = i + 1;
      }
    }
  }

  // One branch with no top-level |, expanded from its first expandable group on.
  private static IEnumerable<string> Expand(string branch) {
    for (
      int open = branch.IndexOf('(');
      open >= 0;
      open = branch.IndexOf('(', open + 1)
    ) {
      int close = MatchingParen(branch, open);
      if (close < 0)
        break;
      bool quantified =
        close + 1 < branch.Length && "?*+{".IndexOf(branch[close + 1]) >= 0;
      if (quantified || branch[open + 1] == '?') {
        open = close;
        continue;
      }

      int tag = open > 0 && branch[open - 1] == '@' ? open - 1 : open;
      foreach (
        string head in Alternatives(
          branch.Substring(open + 1, close - open - 1)
        )
      )
        foreach (string tail in Expand(branch[(close + 1)..]))
          yield return branch[..tag] + head + tail;
      yield break;
    }
    yield return branch;
  }

  // Index of the ) closing the ( at open, or -1 when unbalanced.
  private static int MatchingParen(string s, int open) {
    int depth = 0;
    for (int i = open; i < s.Length; i++) {
      if (s[i] == '(')
        depth++;
      else if (s[i] == ')' && --depth == 0)
        return i;
    }
    return -1;
  }

  // The part of an alternation body before its first top-level |.
  private static string FirstBranch(string inner) {
    int depth = 0;
    for (int i = 0; i < inner.Length; i++) {
      if (inner[i] == '(')
        depth++;
      else if (inner[i] == ')')
        depth--;
      else if (inner[i] == '|' && depth == 0)
        return inner[..i];
    }
    return inner;
  }
}
