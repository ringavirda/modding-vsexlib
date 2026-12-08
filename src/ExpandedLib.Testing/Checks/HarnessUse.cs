using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ExpandedLib.Testing;

/// <summary>Guards how tests use the harness: forced completion, a block double <c>GetBehavior</c>
/// cannot see, a generic helper constrained on a game type (which can stop xUnit discovering the
/// assembly), a guard never calling a check it names or asserting nothing about its corpus, a
/// planted-defect test never reaching its member, and a hand-made substitute logger.</summary>
/// <remarks>Each rule reads C# source text with comments blanked; a <c>//</c> inside a string literal
/// blanks the rest of its line, except in <see cref="UncalledGuards"/> and
/// <see cref="UncalledPlants"/>, which blank string literals too.</remarks>
public static class HarnessUse {
  private static readonly Regex ReflectiveWrite = new(
    @"\b(SetProperty|SetField|SetValue)\s*\(|<StructureComplete>k__BackingField",
    RegexOptions.Compiled
  );

  // A PropertyInfo or FieldInfo local bound to StructureComplete by name.
  private static readonly Regex CompletionMemberLocal = new(
    @"\b(?<local>\w+)\s*=(?!=)[^;]*\bGet(?:Property|Field)\s*\([^;]*StructureComplete",
    RegexOptions.Compiled
  );

  // Only a subclass reaches the protected setter.
  private static readonly Regex CompletionSetterWrite = new(
    @"\bStructureComplete\s*=(?![=>])",
    RegexOptions.Compiled
  );

  private static readonly Regex BlockBehaviorsWrite = new(
    @"(?<![\w.])(?:(?<receiver>[\w\[\]]+)!?\s*\.\s*)?BlockBehaviors\s*=(?!=)",
    RegexOptions.Compiled
  );

  private static readonly Regex TestAttribute = new(
    @"\[\s*(Fact|Theory)\b",
    RegexOptions.Compiled
  );

  private static readonly Regex WhereClause = new(
    @"\bwhere\s+(?<param>\w+)\s*:\s*(?<constraints>[^{;]+?)(?=\s*(\bwhere\b|\{|=>|;))",
    RegexOptions.Compiled
  );

  private static readonly Regex StaticTupleField = new(
    @"\bstatic\s+(?:readonly\s+)?(?<type>\((?>[^()]+|\((?<d>)|\)(?<-d>))*(?(d)(?!))\)"
      + @"|(?:System\s*\.\s*)?ValueTuple\s*<(?>[^<>]+|<(?<d>)|>(?<-d>))*(?(d)(?!))>)"
      + @"\s*\??\s+(?<name>\w+)\s*(?==(?!>)|;)",
    RegexOptions.Compiled
  );

  private static readonly Regex TupleElement = new(
    @"^(?<type>.+?)(?:\s+\w+)?$",
    RegexOptions.Compiled | RegexOptions.Singleline
  );

  private static readonly Regex GuardOfMark = new(
    @"\bGuardOf\s*\(\s*typeof\s*\(\s*(?<type>[\w.]+)\s*\)\s*,\s*"
      + @"(?:nameof\s*\(\s*(?:[\w.]+\.)?(?<m1>\w+)\s*\)|""(?<m2>\w+)"")\s*\)",
    RegexOptions.Compiled
  );

  private static readonly Regex PlantedDefectMark = new(
    @"\bPlantedDefect\s*\(\s*typeof\s*\(\s*(?<type>[\w.]+)\s*\)\s*,\s*"
      + @"(?:nameof\s*\(\s*(?:[\w.]+\.)?(?<m1>\w+)\s*\)|""(?<m2>\w+)"")\s*\)",
    RegexOptions.Compiled
  );

  private static readonly Regex NameofExpression = new(
    @"\bnameof\s*\([^()]*\)",
    RegexOptions.Compiled
  );

  private static readonly Regex PremiseCall = new(
    @"\bPremise\s*\.\s*(NotEmpty|Covers)\b",
    RegexOptions.Compiled
  );

  private static readonly Regex SubstituteLogger = new(
    @"\bSubstitute\s*\.\s*For\s*<\s*(?:[\w.]+\.)?ILogger\s*[,>]",
    RegexOptions.Compiled
  );

  private static readonly HashSet<string> GameAssemblies = new(
    StringComparer.Ordinal
  )
  {
    "VintagestoryAPI",
    "VintagestoryLib",
    "VSSurvivalMod",
    "VSEssentials",
    "VSCreativeMod",
  };

  /// <summary>Every statement in <paramref name="sourceFiles"/> that writes a structure's
  /// <c>StructureComplete</c> by reflection (<c>SetProperty</c>, <c>SetField</c>,
  /// <c>SetValue</c>, its backing field by name, or <c>SetValue</c> on a <c>PropertyInfo</c> or
  /// <c>FieldInfo</c> local bound to it by name), or through its setter from a test subclass,
  /// whatever the value.</summary>
  /// <remarks>Completion reached this way skips the monitor that sets it in game; the guard in each
  /// suite holds the files allowed to do it. A reflection local is matched by name across the whole
  /// file.</remarks>
  /// <param name="sourceFiles">C# files to read; each is read whole.</param>
  /// <returns>One line per statement, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> CompletionWrites(
    IEnumerable<string> sourceFiles
  ) {
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = Uncommented(File.ReadAllText(file));
      string[] locals =
      [
        .. CompletionMemberLocal
          .Matches(text)
          .Select(m => m.Groups["local"].Value)
          .Distinct(),
      ];
      int start = 0;
      foreach (string statement in text.Split(';')) {
        string? reason = null;
        int at = Lead(statement);
        Match? local = locals
          .Select(name =>
            Regex.Match(
              statement,
              @"(?<![\w.])" + Regex.Escape(name) + @"!?\s*\.\s*SetValue\s*\("
            )
          )
          .FirstOrDefault(m => m.Success);
        Match setter = CompletionSetterWrite.Match(statement);
        if (
          statement.Contains("StructureComplete", StringComparison.Ordinal)
          && ReflectiveWrite.IsMatch(statement)
        )
          reason = "StructureComplete written by reflection";
        else if (local != null) {
          reason = "StructureComplete written by reflection through a local";
          at = local.Index;
        } else if (setter.Success) {
          reason = "StructureComplete written through its setter by a subclass";
          at = setter.Index;
        }
        if (reason != null)
          offenders.Add(
            $"{Path.GetFileName(file)}:{LineOf(text, start + at)}: "
              + reason
              + "; build or break the structure instead"
          );
        start += statement.Length + 1;
      }
    }
    return offenders;
  }

  /// <summary>Every assignment to <c>BlockBehaviors</c> in <paramref name="sourceFiles"/> whose
  /// receiver is never assigned <c>CollectibleBehaviors</c> in the same file.
  /// <c>Block.GetBehavior</c> reads <c>CollectibleBehaviors</c>, so a double that fills only
  /// <c>BlockBehaviors</c> answers null to every lookup by type.</summary>
  /// <remarks>Receivers compare as written, ignoring a null-forgiving <c>!</c>; an object
  /// initializer's bare <c>BlockBehaviors =</c> pairs with a bare
  /// <c>CollectibleBehaviors =</c>.</remarks>
  /// <param name="sourceFiles">C# files to read; each is read whole.</param>
  /// <returns>One line per assignment, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> HalfBehaviours(
    IEnumerable<string> sourceFiles
  ) {
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = Uncommented(File.ReadAllText(file));
      foreach (Match write in BlockBehaviorsWrite.Matches(text)) {
        string receiver = write.Groups["receiver"].Value;
        string pair =
          receiver.Length == 0
            ? @"(?<![\w.])CollectibleBehaviors\s*=(?!=)"
            : @"(?<![\w.])"
              + Regex.Escape(receiver)
              + @"!?\s*\.\s*CollectibleBehaviors\s*=(?!=)";
        if (Regex.IsMatch(text, pair))
          continue;
        string who = receiver.Length == 0 ? "an initializer" : receiver;
        offenders.Add(
          $"{Path.GetFileName(file)}:{LineOf(text, write.Index)}: {who} sets BlockBehaviors "
            + "but not CollectibleBehaviors, which GetBehavior reads"
        );
      }
    }
    return offenders;
  }

  /// <summary>Every <c>where</c> clause in a file of <paramref name="sourceFiles"/> that declares a
  /// <c>[Fact]</c> or <c>[Theory]</c> whose constraint names a game type, or a type deriving from or
  /// implementing one, and every static field in any of the files whose type is a tuple
  /// (<c>(A, B)</c> or <c>ValueTuple&lt;A, B&gt;</c>) naming such a type.</summary>
  /// <remarks>Either can load a game type before the harness resolves the game, and vstest then
  /// skips the whole assembly, reporting a missing game assembly.</remarks>
  /// <param name="sourceFiles">C# files to read; each is read whole.</param>
  /// <param name="testAssembly">The assembly the files compile into; constraint names resolve
  /// against it and the assemblies it references. A name that resolves to no type there is not
  /// named.</param>
  /// <returns>One line per clause or field, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> GameConstrainedGenerics(
    IEnumerable<string> sourceFiles,
    Assembly testAssembly
  ) {
    ILookup<string, Type> types = VisibleTypes(testAssembly);
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = Uncommented(File.ReadAllText(file));
      foreach (Match field in StaticTupleField.Matches(text)) {
        string type = field.Groups["type"].Value;
        string inner = type[(type.IndexOfAny(['(', '<']) + 1)..^1];
        string? game = TopLevel(inner)
          .Select(e => TupleElement.Match(e).Groups["type"].Value)
          .SelectMany(t => Word.Matches(t).Select(w => w.Value))
          .FirstOrDefault(w => types[w].Any(IsGameType));
        if (game == null)
          continue;
        offenders.Add(
          $"{Path.GetFileName(file)}:{LineOf(text, field.Index)}: "
            + $"the static field {field.Groups["name"].Value} is a tuple holding the game type "
            + $"{game}; return the tuple from a method"
        );
      }
      if (!TestAttribute.IsMatch(text))
        continue;
      foreach (Match clause in WhereClause.Matches(text)) {
        foreach (
          string constraint in TopLevel(clause.Groups["constraints"].Value)
        ) {
          string name = constraint.Split('<')[0].Split('.')[^1].Trim();
          if (!types[name].Any(IsGameType))
            continue;
          offenders.Add(
            $"{Path.GetFileName(file)}:{LineOf(text, clause.Index)}: "
              + $"{clause.Groups["param"].Value} is constrained on the game type {name}; "
              + "write one helper per type"
          );
        }
      }
    }
    return offenders;
  }

  /// <summary>Every <see cref="GuardOfAttribute"/> in <paramref name="sourceFiles"/> whose file
  /// never writes <c>Type.Member</c> for the check it names, outside the attribute itself.</summary>
  /// <remarks>The member counts as called when <c>Type.Member</c> appears anywhere else in the
  /// file's code, a method group included, but not inside a comment, a string literal or a
  /// <c>nameof</c>; the type is compared by its last name segment. A mark inside a comment or a
  /// string literal is not read.</remarks>
  /// <param name="sourceFiles">C# files to read; each is read whole.</param>
  /// <returns>One line per mark, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> UncalledGuards(
    IEnumerable<string> sourceFiles
  ) {
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = File.ReadAllText(file);
      string code = CodeOnly(text);
      Match[] marks =
      [
        .. GuardOfMark
          .Matches(text)
          .Where(m =>
            string.CompareOrdinal(code, m.Index, "GuardOf", 0, "GuardOf".Length)
            == 0
          ),
      ];
      if (marks.Length == 0)
        continue;
      var rest = new StringBuilder(code);
      foreach (Match mark in marks)
        for (int i = mark.Index; i < mark.Index + mark.Length; i++)
          if (rest[i] != '\n')
            rest[i] = ' ';
      string body = NameofExpression.Replace(
        rest.ToString(),
        m => new string(' ', m.Length)
      );
      foreach (Match mark in marks) {
        string type = mark.Groups["type"].Value.Split('.')[^1];
        string member = mark.Groups["m1"].Success
          ? mark.Groups["m1"].Value
          : mark.Groups["m2"].Value;
        string call =
          @"\b"
          + Regex.Escape(type)
          + @"\s*\.\s*"
          + Regex.Escape(member)
          + @"\b";
        if (Regex.IsMatch(body, call))
          continue;
        offenders.Add(
          $"{Path.GetFileName(file)}:{LineOf(text, mark.Index)}: [GuardOf] names "
            + $"{type}.{member}, which the file never calls"
        );
      }
    }
    return offenders;
  }

  /// <summary>Every <see cref="PlantedDefectAttribute"/> in <paramref name="sourceFiles"/> whose
  /// test never reaches the member it claims to prove: neither its body nor the body of a method of
  /// the same file it names, followed through further such methods, names the member.</summary>
  /// <remarks>The body is the method the mark decorates, a block or an expression body. Bodies are
  /// read with comments and string literals blanked; a name counts when it appears as a whole word,
  /// bare, qualified or as a method group. Methods are matched by name alone, overloads together. A
  /// member reached only through another file, or through a type's dispatch that never names it,
  /// is named. A mark inside a comment or a string literal is not read.</remarks>
  /// <param name="sourceFiles">C# files to read; each is read whole.</param>
  /// <returns>One line per mark, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> UncalledPlants(
    IEnumerable<string> sourceFiles
  ) {
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = File.ReadAllText(file);
      string code = CodeOnly(text);
      ILookup<string, string>? methods = null;
      foreach (Match mark in PlantedDefectMark.Matches(text)) {
        if (
          string.CompareOrdinal(
            code,
            mark.Index,
            "PlantedDefect",
            0,
            "PlantedDefect".Length
          ) != 0
        )
          continue;
        string member = mark.Groups["m1"].Success
          ? mark.Groups["m1"].Value
          : mark.Groups["m2"].Value;
        (string test, string body) = Decorated(code, mark.Index + mark.Length);
        methods ??= MethodBodies(code);
        if (Reaches(body, test, member, methods))
          continue;
        offenders.Add(
          $"{Path.GetFileName(file)}:{LineOf(text, mark.Index)}: [PlantedDefect] on {test} names "
            + $"{mark.Groups["type"].Value.Split('.')[^1]}.{member}, which it never reaches"
        );
      }
    }
    return offenders;
  }

  /// <summary>Every file of <paramref name="guardFiles"/> that never calls <see cref="Premise"/>,
  /// so nothing asserts that the corpus its guard reads is there.</summary>
  /// <remarks>Reads presence in the file: one <see cref="Premise"/> call anywhere in it passes every
  /// guard it holds, whatever corpus the call names.</remarks>
  /// <param name="guardFiles">The guard files of a suite's <c>Invariants</c> folder; each is read
  /// whole.</param>
  /// <returns>One line per file, <c>file: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> Unpremised(
    IEnumerable<string> guardFiles
  ) =>
    [
      .. guardFiles
        .Where(f => !PremiseCall.IsMatch(Uncommented(File.ReadAllText(f))))
        .Select(f =>
          $"{Path.GetFileName(f)}: calls no Premise, so an empty corpus passes"
        ),
    ];

  /// <summary>Every <c>Substitute.For&lt;ILogger&gt;</c> in <paramref name="sourceFiles"/>, the
  /// type written bare or namespace-qualified, alone or first of several.</summary>
  /// <remarks>Under <see cref="FailOnWarningsAttribute"/> a substitute logger's entries reach the
  /// check through a <see cref="RecordingLogger"/> no test can reach, so none can be declared with
  /// <see cref="RecordingLogger.Expect"/>. A <see cref="RecordingLogger"/>, standalone or a
  /// <see cref="TestWorld"/>'s <c>Log</c>, takes the declaration.</remarks>
  /// <param name="sourceFiles">C# files to read; each is read whole.</param>
  /// <returns>One line per substitute, <c>file:line: reason</c>; empty when clean.</returns>
  /// <exception cref="IOException">A file cannot be read, or does not exist.</exception>
  /// <exception cref="UnauthorizedAccessException">A file may not be read.</exception>
  public static IReadOnlyList<string> SubstituteLoggers(
    IEnumerable<string> sourceFiles
  ) {
    var offenders = new List<string>();
    foreach (string file in sourceFiles) {
      string text = Uncommented(File.ReadAllText(file));
      foreach (Match use in SubstituteLogger.Matches(text))
        offenders.Add(
          $"{Path.GetFileName(file)}:{LineOf(text, use.Index)}: a substitute ILogger's entries "
            + "cannot be declared with Expect; log into a RecordingLogger"
        );
    }
    return offenders;
  }

  private static bool IsGameType(Type type) {
    for (Type? t = type; t != null; t = t.BaseType)
      if (GameAssemblies.Contains(t.Assembly.GetName().Name ?? ""))
        return true;
    try {
      return type.GetInterfaces()
        .Any(i => GameAssemblies.Contains(i.Assembly.GetName().Name ?? ""));
    } catch (TypeLoadException) {
      return false;
    }
  }

  private static ILookup<string, Type> VisibleTypes(Assembly testAssembly) {
    var assemblies = new List<Assembly> { testAssembly };
    foreach (AssemblyName reference in testAssembly.GetReferencedAssemblies()) {
      try {
        assemblies.Add(Assembly.Load(reference));
      } catch (Exception e)
          when (e
              is FileNotFoundException
                or FileLoadException
                or BadImageFormatException
          ) { }
    }
    return assemblies
      .SelectMany(LoadableTypes)
      .ToLookup(
        t => t.IsGenericType ? t.Name.Split('`')[0] : t.Name,
        StringComparer.Ordinal
      );
  }

  private static IEnumerable<Type> LoadableTypes(Assembly assembly) {
    try {
      return assembly.GetTypes();
    } catch (ReflectionTypeLoadException e) {
      return e.Types.Where(t => t != null)!;
    }
  }

  // Comma-separated items outside angle brackets and parentheses, trimmed.
  private static IEnumerable<string> TopLevel(string list) {
    int depth = 0,
      from = 0;
    for (int i = 0; i < list.Length; i++) {
      char c = list[i];
      if (c is '<' or '(')
        depth++;
      else if (c is '>' or ')')
        depth--;
      else if (c == ',' && depth == 0) {
        yield return list[from..i].Trim();
        from = i + 1;
      }
    }
    yield return list[from..].Trim();
  }

  private static readonly Regex MethodDeclaration = new(
    @"(?<type>[\w>\]?]+)\s+(?<name>\w+)\s*(?:<[^<>()]*>)?\s*\(",
    RegexOptions.Compiled
  );

  private static readonly Regex Word = new(@"\w+", RegexOptions.Compiled);

  private static readonly HashSet<string> NotATypeOrName = new(
    StringComparer.Ordinal
  )
  {
    "new",
    "return",
    "else",
    "await",
    "throw",
    "yield",
    "in",
    "is",
    "as",
    "case",
    "goto",
    "if",
    "for",
    "foreach",
    "while",
    "switch",
    "using",
    "lock",
    "catch",
    "fixed",
    "when",
    "nameof",
    "typeof",
    "sizeof",
    "default",
  };

  // Every method declared in code, by name, with its body; a match followed by no block or
  // expression body (a call, an abstract member) is left out.
  private static ILookup<string, string> MethodBodies(string code) =>
    MethodDeclaration
      .Matches(code)
      .Where(m =>
        !NotATypeOrName.Contains(m.Groups["type"].Value)
        && !NotATypeOrName.Contains(m.Groups["name"].Value)
      )
      .Select(m => (m.Groups["name"].Value, Body(code, m.Index + m.Length)))
      .Where(d => d.Item2.Length > 0)
      .ToLookup(d => d.Item1, d => d.Item2, StringComparer.Ordinal);

  // Whether body, or a method of the file it names, followed transitively, names member.
  private static bool Reaches(
    string body,
    string test,
    string member,
    ILookup<string, string> methods
  ) {
    var seen = new HashSet<string>(StringComparer.Ordinal) { test };
    var queue = new Queue<string>([body]);
    while (queue.Count > 0) {
      foreach (Match word in Word.Matches(queue.Dequeue())) {
        if (word.Value == member)
          return true;
        if (seen.Add(word.Value))
          foreach (string callee in methods[word.Value])
            queue.Enqueue(callee);
      }
    }
    return false;
  }

  // The name and body of the method whose attribute list holds position from, read from code with
  // comments and literals blanked; the body is empty when none follows.
  private static (string Name, string Body) Decorated(string code, int from) {
    int i = Close(code, from, ']');
    while (true) {
      while (i < code.Length && char.IsWhiteSpace(code[i]))
        i++;
      if (i < code.Length && code[i] == '[')
        i = Close(code, i + 1, ']');
      else
        break;
    }
    int open = code.IndexOf('(', i);
    if (open < 0)
      return ("", "");
    Match name = Regex.Match(code[i..open], @"(\w+)\s*$");
    return (name.Groups[1].Value, Body(code, open + 1));
  }

  // The block or expression body after the parameter list opened before position from; empty
  // when none follows.
  private static string Body(string code, int from) {
    (int start, int end) = BodySpan(code, from);
    return code[start..end];
  }

  // Where Body's text starts and ends in code; an empty span when no body follows.
  internal static (int Start, int End) BodySpan(string code, int from) {
    int start = Close(code, from, ')');
    while (start < code.Length && char.IsWhiteSpace(code[start]))
      start++;
    int end =
      start < code.Length && code[start] == '{' ? Close(code, start + 1, '}')
      : string.CompareOrdinal(code, start, "=>", 0, 2) == 0
        ? Close(code, start + 2, ';')
      : start;
    return (start, end);
  }

  // The index just past the closer that ends the bracket opened before position from, counting
  // ( [ { pairs; a ';' closes only at depth zero. The text's end when none does.
  internal static int Close(string code, int from, char closer) {
    int depth = 0;
    for (int i = from; i < code.Length; i++) {
      char c = code[i];
      if (depth == 0 && c == closer)
        return i + 1;
      if (c is '(' or '[' or '{')
        depth++;
      else if (c is ')' or ']' or '}')
        depth--;
    }
    return code.Length;
  }

  // The text with every comment and every string or char literal (regular, verbatim, interpolated
  // with its holes, raw) replaced by spaces, line breaks kept.
  internal static string CodeOnly(string text) {
    var sb = new StringBuilder(text);
    int i = 0;
    while (i < sb.Length) {
      int end = LiteralOrCommentEnd(text, i);
      if (end == i) {
        i++;
        continue;
      }
      for (int j = i; j < end; j++)
        if (sb[j] != '\n')
          sb[j] = ' ';
      i = end;
    }
    return sb.ToString();
  }

  // The index past the comment or literal starting at i, or i when none starts there.
  private static int LiteralOrCommentEnd(string s, int i) {
    if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/') {
      int nl = s.IndexOf('\n', i);
      return nl < 0 ? s.Length : nl;
    }
    if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*') {
      int close = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
      return close < 0 ? s.Length : close + 2;
    }
    if (s[i] == '\'') {
      for (int j = i + 1; j < s.Length && s[j] != '\n'; j++) {
        if (s[j] == '\\')
          j++;
        else if (s[j] == '\'')
          return j + 1;
      }
      return i + 1;
    }
    int q = i;
    while (q < s.Length && s[q] is '@' or '$')
      q++;
    if (
      q >= s.Length
      || s[q] != '"'
      || (q > i && i > 0 && IsWordChar(s[i - 1]))
    )
      return i;
    string prefix = s[i..q];
    bool verbatim = prefix.Contains('@'),
      interpolated = prefix.Contains('$');
    if (string.CompareOrdinal(s, q, "\"\"\"", 0, 3) == 0) {
      int quotes = q;
      while (quotes < s.Length && s[quotes] == '"')
        quotes++;
      string fence = new('"', quotes - q);
      int close = s.IndexOf(fence, quotes, StringComparison.Ordinal);
      return close < 0 ? s.Length : close + fence.Length;
    }
    for (int j = q + 1; j < s.Length; j++) {
      char c = s[j];
      if (!verbatim && c == '\n')
        return j;
      if (!verbatim && c == '\\')
        j++;
      else if (c == '"') {
        if (verbatim && j + 1 < s.Length && s[j + 1] == '"')
          j++;
        else
          return j + 1;
      } else if (interpolated && c == '{') {
        if (j + 1 < s.Length && s[j + 1] == '{')
          j++;
        else
          j = Hole(s, j + 1) - 1;
      }
    }
    return s.Length;
  }

  // The index past the } that closes an interpolation hole opened before position from.
  private static int Hole(string s, int from) {
    int depth = 0;
    for (int j = from; j < s.Length; j++) {
      int end = LiteralOrCommentEnd(s, j);
      if (end != j) {
        j = end - 1;
        continue;
      }
      if (s[j] == '{')
        depth++;
      else if (s[j] == '}') {
        if (depth == 0)
          return j + 1;
        depth--;
      }
    }
    return s.Length;
  }

  private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

  // The text with every // and /* */ comment replaced by spaces, line breaks kept; a comment mark inside a string or
  // char literal opens none.
  private static string Uncommented(string text) {
    var sb = new StringBuilder(text);
    for (int i = 0; i + 1 < sb.Length; i++) {
      if (sb[i] == '"' || sb[i] == '\'') {
        bool verbatim = sb[i] == '"' && i > 0 && sb[i - 1] == '@';
        char quote = sb[i];
        for (i++; i < sb.Length && (verbatim || sb[i] != '\n'); i++) {
          if (!verbatim && sb[i] == '\\')
            i++;
          else if (sb[i] == quote) {
            if (verbatim && i + 1 < sb.Length && sb[i + 1] == quote)
              i++;
            else
              break;
          }
        }
      } else if (sb[i] == '/' && sb[i + 1] == '/') {
        for (; i < sb.Length && sb[i] != '\n'; i++)
          sb[i] = ' ';
      } else if (sb[i] == '/' && sb[i + 1] == '*') {
        for (
          ;
          i < sb.Length
            && !(sb[i] == '*' && i + 1 < sb.Length && sb[i + 1] == '/');
          i++
        )
          if (sb[i] != '\n')
            sb[i] = ' ';
        if (i + 1 < sb.Length) {
          sb[i] = ' ';
          sb[i + 1] = ' ';
        }
      }
    }
    return sb.ToString();
  }

  private static int Lead(string statement) =>
    statement.Length - statement.TrimStart().Length;

  internal static int LineOf(string text, int index) =>
    text.Take(Math.Min(index, text.Length)).Count(c => c == '\n') + 1;
}
