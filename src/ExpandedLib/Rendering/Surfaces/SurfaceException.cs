using System;

namespace ExpandedLib.Rendering;

/// <summary>A surface file that fails its load check.</summary>
public sealed class SurfaceException : Exception {
  /// <summary>The file the check failed in: its asset location, or the name the caller gave.</summary>
  public string File { get; }

  /// <summary>The JSON path of the field that failed, such as <c>regions[1].fill.value</c>; empty for the
  /// file as a whole.</summary>
  public string Field { get; }

  /// <param name="file">The file name, non-empty.</param>
  /// <param name="field">The JSON path of the failing field, or empty.</param>
  /// <param name="problem">What is wrong, in a sentence.</param>
  public SurfaceException(string file, string field, string problem)
    : base(
      $"surfaces '{file}'{(field.Length > 0 ? $", {field}" : "")}: {problem}"
    ) {
    File = file;
    Field = field;
  }
}
