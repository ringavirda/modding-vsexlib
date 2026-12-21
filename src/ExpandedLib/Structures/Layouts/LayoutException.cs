using System;

namespace ExpandedLib.Structures;

/// <summary>A layout file that fails its load check.</summary>
public sealed class LayoutException : Exception {
  /// <summary>The file the check failed in: its asset location, or the name the caller gave.</summary>
  public string File { get; }

  /// <summary>The JSON path of the field that failed, such as <c>cells[2].selection[0].box</c>; empty
  /// for the file as a whole.</summary>
  public string Field { get; }

  /// <param name="file">The file name, non-empty.</param>
  /// <param name="field">The JSON path of the failing field, or empty.</param>
  /// <param name="problem">What is wrong, in a sentence.</param>
  public LayoutException(string file, string field, string problem)
    : base(
      $"layout '{file}'{(field.Length > 0 ? $", {field}" : "")}: {problem}"
    ) {
    File = file;
    Field = field;
  }
}
