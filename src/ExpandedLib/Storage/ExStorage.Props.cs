using System;
using System.Collections.Generic;
using ExpandedLib.Definitions;
using Newtonsoft.Json.Linq;

namespace ExpandedLib.Storage;

public static partial class ExStorage {
  /// <summary>The sound a stored item makes going down and coming up when its caller names
  /// none.</summary>
  public const string DefaultSound = "game:sounds/player/build";

  /// <summary>The item attribute naming why an item is never stored. An item variant is either
  /// GroundStorable or carries this attribute with a reason.</summary>
  public const string ExemptKey = "exlibStorageExempt";

  /// <summary>The properties of the vanilla <c>GroundStorable</c> behaviour for an item of
  /// <paramref name="spec"/>: layout, sound, <c>upSolid</c> and collision box for every class; a
  /// <see cref="StorageClass.Lean"/> tool adds the wall keys and the thin selection box vanilla's
  /// tools carry; a <see cref="StorageClass.Pile"/> adds its model, capacity, transfer counts and
  /// layer scale.</summary>
  /// <param name="spec">A spec with a layout.</param>
  /// <param name="sound">The place and remove sound, a qualified asset location; null for
  /// <see cref="DefaultSound"/>.</param>
  /// <param name="stackingModel">The pile model's shape location; required for a pile, unread
  /// otherwise.</param>
  /// <param name="stackingTextures">The pile model's texture codes bound to textures; read with
  /// <paramref name="stackingModel"/>, null for none.</param>
  /// <returns>A fresh object, the <c>properties</c> of the behaviour.</returns>
  /// <exception cref="ArgumentException"><paramref name="spec"/> has no layout, or is a pile and
  /// <paramref name="stackingModel"/> is null.</exception>
  public static JObject GroundProps(
    StorageSpec spec,
    string? sound = null,
    string? stackingModel = null,
    IReadOnlyDictionary<string, string>? stackingTextures = null
  ) {
    if (spec.Layout == null)
      throw new ArgumentException(
        $"A {spec.Class} item has no ground layout.",
        nameof(spec)
      );
    var props = new JObject {
      ["layout"] = spec.Layout,
      ["placeRemoveSound"] = sound ?? DefaultSound,
      ["upSolid"] = spec.UpSolid,
    };
    if (spec.Class == StorageClass.Lean) {
      props["wallOffY"] = 1;
      props["ctrlKey"] = true;
      props["selectionBox"] = Box(1, 0.1, 1);
      props["collisionBox"] = Box(0, 0, 0);
      return props;
    }
    if (spec.Class == StorageClass.Pile) {
      if (stackingModel == null)
        throw new ArgumentException(
          "A pile needs its stacking model.",
          nameof(stackingModel)
        );
      props["stackingModel"] = stackingModel;
      if (stackingTextures != null)
        props["stackingTextures"] = JObject.FromObject(stackingTextures);
      props["stackingCapacity"] = spec.Capacity;
      props["transferQuantity"] = 1;
      props["bulkTransferQuantity"] = 4;
      props["cbScaleYByLayer"] = spec.CbScaleYByLayer;
    }
    props["collisionBox"] = Box(1, spec.CollisionY2, 1);
    return props;
  }

  private static JObject Box(double x2, double y2, double z2) =>
    new() {
      ["x1"] = 0,
      ["y1"] = 0,
      ["z1"] = 0,
      ["x2"] = x2,
      ["y2"] = y2,
      ["z2"] = z2,
    };

  /// <summary>Marks <paramref name="def"/> as never stored, for <paramref name="reason"/>: sets the
  /// <see cref="ExemptKey"/> attribute.</summary>
  /// <param name="def">The item.</param>
  /// <param name="reason">Why, as a reader of the law's findings needs it; not blank.</param>
  /// <returns><paramref name="def"/>.</returns>
  /// <exception cref="ArgumentException"><paramref name="reason"/> is blank.</exception>
  public static ExItemDef Exempt(ExItemDef def, string reason) {
    if (string.IsNullOrWhiteSpace(reason))
      throw new ArgumentException(
        "An exemption names its reason.",
        nameof(reason)
      );
    return def.Attribute(ExemptKey, reason);
  }

  /// <summary>The pile model of the item <paramref name="facts"/> describe, as a shape: one box an
  /// item, <see cref="StorageSpec.Capacity"/> boxes in order of placing, layer by layer from the
  /// floor. A layer is a grid centred on the cell, the item's length along Z and its width across
  /// X with a 2% gap each side; the layers stand evenly spaced from the floor to the top of the
  /// block, the last box's top at 16 voxels when the pile has more than one layer. A crossed pile
  /// turns every second layer a quarter turn.</summary>
  /// <param name="facts">An item <see cref="Classify"/> puts in <see cref="StorageClass.Pile"/>.</param>
  /// <param name="textureCode">The texture code every face names, bound by the item's
  /// <c>stackingTextures</c>.</param>
  /// <param name="texture">The texture the shape binds the code to by default.</param>
  /// <returns>A fresh shape object, 16 x 16 texture units.</returns>
  /// <exception cref="ArgumentException"><paramref name="facts"/> is not a pile.</exception>
  public static JObject PileModel(
    StorageFacts facts,
    string textureCode,
    string texture
  ) {
    StorageSpec spec = Classify(facts);
    if (spec.Class != StorageClass.Pile)
      throw new ArgumentException(
        $"A {spec.Class} item has no pile model.",
        nameof(facts)
      );
    double length = facts.A;
    double width = facts.B;
    double height = facts.C;
    double pitch = spec.Layers > 1 ? (Block - height) / (spec.Layers - 1) : 0;
    int cols = Whole(Block / width);
    int rows = spec.ItemsPerLayer / cols;
    var boxes = new JArray();
    for (int i = 0; i < spec.Capacity; i++) {
      int layer = i / spec.ItemsPerLayer;
      int col = i % spec.ItemsPerLayer % cols;
      int row = i % spec.ItemsPerLayer / cols;
      bool turned = spec.Crossed && layer % 2 == 1;
      double across = Block / 2 - cols * width / 2 + col * width + width * 0.02;
      double wide = width * 0.96;
      double along = Block / 2 - rows * length / 2 + row * length;
      (double x, double z, double dx, double dz) = turned
        ? (along, across, length, wide)
        : (across, along, wide, length);
      double y = layer * pitch;
      boxes.Add(
        new JObject {
          ["name"] = $"Piece{i + 1}",
          ["from"] = Vector(x, y, z),
          ["to"] = Vector(x + dx, y + height, z + dz),
          ["faces"] = new JObject {
            ["north"] = Face(textureCode, dx, height),
            ["east"] = Face(textureCode, dz, height),
            ["south"] = Face(textureCode, dx, height),
            ["west"] = Face(textureCode, dz, height),
            ["up"] = Face(textureCode, dx, dz),
            ["down"] = Face(textureCode, dx, dz),
          },
        }
      );
    }
    return new JObject {
      ["textureWidth"] = 16,
      ["textureHeight"] = 16,
      ["textures"] = new JObject { [textureCode] = texture },
      ["elements"] = boxes,
    };
  }

  private static JArray Vector(double x, double y, double z) =>
    new(Math.Round(x, 4), Math.Round(y, 4), Math.Round(z, 4));

  private static JObject Face(string code, double u, double v) =>
    new() {
      ["texture"] = "#" + code,
      ["uv"] = new JArray(0.0, 0.0, Math.Round(u, 4), Math.Round(v, 4)),
    };
}
