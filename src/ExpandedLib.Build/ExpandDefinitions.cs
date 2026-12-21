using System;
using System.IO;
using System.Linq;
using ExpandedLib.Assets;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

namespace ExpandedLib.Build;

/// <summary>MSBuild task: expands a mod's compact definitions into the vanilla JSON files of its
/// assets folder. A file that already stands as expanded is not touched; one that differs is
/// overwritten and named in the build output. Each place a definition breaks is one build error
/// at its line.</summary>
public sealed class ExpandDefinitions : Task {
  /// <summary>The mod's asset domain.</summary>
  [Required]
  public string Domain { get; set; } = "";

  /// <summary>The mod's <c>defs</c> folder.</summary>
  [Required]
  public string DefsRoot { get; set; } = "";

  /// <summary>The mod's <c>assets</c> folder, the parent of the domain's folder.</summary>
  [Required]
  public string AssetsRoot { get; set; } = "";

  /// <summary>The path of <c>def.1.json</c>.</summary>
  [Required]
  public string SchemaFile { get; set; } = "";

  /// <summary>The full paths of the files that did not exist before.</summary>
  [Output]
  public ITaskItem[] Created { get; private set; } = [];

  /// <inheritdoc/>
  public override bool Execute() {
    try {
      var written = DefTree
        .Read(
          Domain,
          Path.GetFullPath(DefsRoot),
          Path.GetFullPath(AssetsRoot),
          SchemaFile
        )
        .Write();
      foreach (var (path, _) in written)
        Log.LogMessage(
          MessageImportance.High,
          "Expanded definition written: {0}",
          path
        );
      Created =
      [
        .. written.Where(w => w.Created).Select(w => new TaskItem(w.Path)),
      ];
    } catch (DefException e) {
      foreach (var f in e.Findings)
        Log.LogError(
          null,
          null,
          null,
          e.File,
          f.Line,
          f.Column,
          0,
          0,
          "{0}: {1}",
          f.Pointer,
          f.Message
        );
    } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
      Log.LogErrorFromException(e);
    }
    return !Log.HasLoggedErrors;
  }
}
