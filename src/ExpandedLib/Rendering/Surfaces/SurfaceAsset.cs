using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Rendering;

/// <summary>The surfaces of one shape, as its file holds them.</summary>
/// <param name="File">The file the surfaces came from.</param>
/// <param name="Regions">The regions in file order, their names unique.</param>
/// <param name="Forms">The forms by name; empty when the file has none.</param>
public sealed record SurfaceAsset(
  string File,
  IReadOnlyList<SurfaceRegion> Regions,
  IReadOnlyDictionary<string, SurfaceForm> Forms
) {
  /// <summary>The region named <paramref name="name"/>.</summary>
  /// <exception cref="SurfaceException">The file has no region of that name.</exception>
  public SurfaceRegion Region(string name) {
    foreach (SurfaceRegion region in Regions)
      if (region.Name == name)
        return region;
    throw new SurfaceException(File, "regions", $"no region is named '{name}'");
  }

  /// <summary>The form named <paramref name="name"/>.</summary>
  /// <exception cref="SurfaceException">The file has no form of that name.</exception>
  public SurfaceForm Form(string name) =>
    Forms.TryGetValue(name, out SurfaceForm? form)
      ? form
      : throw new SurfaceException(
        File,
        "forms",
        $"no form is named '{name}'"
      );
}

/// <summary>One surface of a shape: the elements or boxes it covers and what it varies with. It has elements
/// or boxes, not both.</summary>
/// <param name="Name">The name the block's code asks for it by.</param>
/// <param name="Elements">Element paths of the shape, a trailing <c>/*</c> for the children too; a path may
/// hold the index <c>{n}</c> once (<see cref="SurfaceLoader.Expand"/>), and the code then gives each value per
/// number. Empty for a region of boxes, or one whose fill names steps.</param>
/// <param name="Boxes">Footprint or volume boxes in sixteenths of a block, north frame; empty for a region of
/// elements.</param>
/// <param name="Fill">How the surface stands at a fill level, or null when it does not move.</param>
/// <param name="Material">The value name of the material that textures it, or null.</param>
/// <param name="Temperature">The value name of the temperature that lights it, or null.</param>
/// <param name="Axis">The upright axis the surface is narrowed and posed about, or null.</param>
/// <param name="Taper">The vessel wall the surface is narrowed to, or null.</param>
public sealed record SurfaceRegion(
  string Name,
  IReadOnlyList<string> Elements,
  IReadOnlyList<Cuboidf> Boxes,
  SurfaceFill? Fill,
  string? Material,
  string? Temperature,
  SurfaceAxis? Axis,
  SurfaceTaper? Taper
);

/// <summary>How a region's surface stands at a fill level of 0 to 1. Heights are in voxels, 16 to a block. A
/// fill uses one of <paramref name="Rise"/>, <paramref name="Travel"/>, <paramref name="Levels"/> and
/// <paramref name="Steps"/>; the others are 0 or empty.</summary>
/// <param name="Value">The value name of the fill level.</param>
/// <param name="From">With <paramref name="Rise"/>, the height at an empty fill.</param>
/// <param name="Rise">The height the surface gains from empty to full.</param>
/// <param name="Travel">How far below their drawn height the elements stand at an empty fill.</param>
/// <param name="Levels">Heights at equal fill steps from empty to full, at least two.</param>
/// <param name="Lift">Added to every height of <paramref name="Levels"/>.</param>
/// <param name="Steps">One element path for each equal share of the fill, the least full first.</param>
public sealed record SurfaceFill(
  string Value,
  float From,
  float Rise,
  float Travel,
  IReadOnlyList<float> Levels,
  float Lift,
  IReadOnlyList<string> Steps
);

/// <summary>A region's upright axis, in voxels.</summary>
/// <param name="X">The axis' x.</param>
/// <param name="Z">The axis' z.</param>
/// <param name="Pivot">The height the vessel is rolled about.</param>
/// <param name="Tilt">The height the surface is turned back about.</param>
public sealed record SurfaceAxis(float X, float Z, float Pivot, float Tilt);

/// <summary>A round vessel's inner wall, in voxels: the radius <paramref name="Radius"/> at its floor, widening
/// by <paramref name="PerVoxel"/> for each voxel above it.</summary>
public sealed record SurfaceTaper(float Radius, float PerVoxel);

/// <summary>A named set of numbers and words the block's code builds geometry from.</summary>
/// <param name="Numbers">The numeric fields; a single number is a list of one.</param>
/// <param name="Words">The text fields.</param>
public sealed record SurfaceForm(
  IReadOnlyDictionary<string, IReadOnlyList<double>> Numbers,
  IReadOnlyDictionary<string, IReadOnlyList<string>> Words
) {
  /// <summary>The first number of the field <paramref name="name"/>.</summary>
  /// <exception cref="KeyNotFoundException">The form has no numeric field of that name.</exception>
  public double Number(string name) => Numbers[name][0];
}
