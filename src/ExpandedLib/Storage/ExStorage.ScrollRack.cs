using System;
using ExpandedLib.Definitions;
using ExpandedLib.Registries;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ExpandedLib.Storage;

public static partial class ExStorage {
  /// <summary>Side of the square section of a scroll rack slot, in voxels; the slot is one block
  /// long.</summary>
  public const double ScrollSection = 4;

  /// <summary>The <c>onscrollrackTransform</c> that lays a mesh in a vanilla scroll rack slot: turned
  /// in quarter turns so its longest extent runs along X, then centred where the rack's slot
  /// matrix puts the slot's middle, (0, 0, 16) in the item's frame.</summary>
  /// <param name="bounds">The box of the mesh the rack draws, in voxels: the rolled shape for an
  /// item that rolls.</param>
  /// <returns>The transform, or null when the posed box is longer than one block or wider or
  /// taller than <see cref="ScrollSection"/>.</returns>
  public static ModelTransform? OnScrollRack(Cuboidf bounds) {
    (double rx, double ry, double rz) = (0, 0, 0);
    double bestLong = -1;
    foreach ((double x, double y, double z) in Turns()) {
      Cuboidf posed = Transformed(bounds, x, y, z, 1, 0, 0, 0);
      double along = posed.X2 - posed.X1;
      if (along > bestLong + Eps) {
        (rx, ry, rz) = (x, y, z);
        bestLong = along;
      }
    }
    Cuboidf at = Transformed(bounds, rx, ry, rz, 1, 0, 0, 0);
    if (
      at.X2 - at.X1 > Block + Eps
      || at.Y2 - at.Y1 > ScrollSection + Eps
      || at.Z2 - at.Z1 > ScrollSection + Eps
    )
      return null;
    return Build(
      rx,
      ry,
      rz,
      -(at.X1 + at.X2) / 2,
      -(at.Y1 + at.Y2) / 2,
      Block - (at.Z1 + at.Z2) / 2
    );
  }

  /// <summary>Lets the vanilla scroll rack take <paramref name="def"/> rolled: sets
  /// <c>scrollrackable</c> and the <see cref="OnScrollRack"/> transform of
  /// <paramref name="rolledBounds"/>, and adds <see cref="ExRolledSheet"/> drawing
  /// <paramref name="rolledShape"/> in the rack.</summary>
  /// <param name="def">The item.</param>
  /// <param name="rolledShape">The rolled shape's location, as vanilla's <c>rolledShape</c>
  /// attribute names it (<c>game:item/lore/scroll-unbound</c>).</param>
  /// <param name="rolledBounds">That shape's box, in voxels.</param>
  /// <returns><paramref name="def"/>.</returns>
  /// <exception cref="ArgumentException">The rolled shape does not fit a slot.</exception>
  public static ExItemDef ScrollRack(
    ExItemDef def,
    string rolledShape,
    Cuboidf rolledBounds
  ) {
    ModelTransform t =
      OnScrollRack(rolledBounds)
      ?? throw new ArgumentException(
        $"{rolledShape} does not fit a scroll rack slot.",
        nameof(rolledBounds)
      );
    return def.Attribute("scrollrackable", true)
      .Attribute("onscrollrackTransform", Json(t))
      .Behavior(
        EntityRegistry.KeyFor("exlib", typeof(ExRolledSheet)),
        new { rolledShape }
      );
  }

  private static JObject Json(ModelTransform t) =>
    new() {
      ["translation"] = Xyz(t.Translation.X, t.Translation.Y, t.Translation.Z),
      ["rotation"] = Xyz(t.Rotation.X, t.Rotation.Y, t.Rotation.Z),
      ["origin"] = Xyz(t.Origin.X, t.Origin.Y, t.Origin.Z),
      ["scale"] = t.ScaleXYZ.X,
    };

  private static JObject Xyz(float x, float y, float z) =>
    new() {
      ["x"] = Math.Round(x, 4),
      ["y"] = Math.Round(y, 4),
      ["z"] = Math.Round(z, 4),
    };
}
