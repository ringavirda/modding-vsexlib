using System.Collections.Generic;
using Vintagestory.API.Common;

namespace ExpandedLib.Rendering;

/// <summary>What a surface file is checked against: the names the block's code supplies and reads, and the
/// shape's elements. Every name is checked both ways.</summary>
/// <param name="Values">The values the code supplies; a file that names another one fails, and so does one that
/// leaves one of these unnamed.</param>
/// <param name="Regions">The regions the code asks for.</param>
/// <param name="Elements">The element paths of the shape, or null to leave elements unchecked.</param>
/// <param name="Forms">The forms the code reads and their fields, or null for none.</param>
public sealed record SurfaceContext(
  IReadOnlyCollection<string> Values,
  IReadOnlyCollection<string> Regions,
  IReadOnlyCollection<string>? Elements = null,
  IReadOnlyDictionary<string, SurfaceFormFields>? Forms = null
) {
  /// <summary>The paths of every element of <paramref name="shape"/>, <c>Parent/Child</c>.</summary>
  public static IReadOnlyCollection<string> ElementsOf(Shape shape) {
    var paths = new HashSet<string>();
    Walk(shape.Elements, "", paths);
    return paths;
  }

  private static void Walk(
    ShapeElement[]? elements,
    string parent,
    HashSet<string> into
  ) {
    foreach (ShapeElement element in elements ?? []) {
      string path =
        parent.Length == 0 ? element.Name ?? "" : parent + "/" + element.Name;
      into.Add(path);
      Walk(element.Children, path, into);
    }
  }
}

/// <summary>The fields a block's code reads of one form.</summary>
/// <param name="Numbers">The numeric fields.</param>
/// <param name="Words">The text fields.</param>
public sealed record SurfaceFormFields(
  IReadOnlyCollection<string> Numbers,
  IReadOnlyCollection<string> Words
);
