using Vintagestory.API.MathTools;

namespace ExpandedLib.Helpers;

/// <summary>The reference numbers the view rule copies from vanilla items: hand scales, rotations, and the
/// grip each reference holds as fractions of its drawn box.</summary>
internal static class ViewReferences {
  /// <summary>What a kind's views copy: the reference box's axes (longest, middle, shortest, in its shape's
  /// frame) and shortest extent in voxels, its hand rotation, the grip as box fractions along those axes and
  /// its distance in voxels from the nearest drawn element, and the slot rotation and ground scale.</summary>
  internal sealed record HandReference(
    Vec3d[] Axes,
    double Thickness,
    Vec3d Rotation,
    double Scale,
    double[] Grip,
    double OffDrawn,
    Vec3d GuiRotation,
    double GroundScale
  );

  /// <summary>The hold of a pile, copied from the game's nails and strips: the hand rotation, origin and scale
  /// of the item's transform, and the grip as fractions of the drawn box from its low corner along the shape's x,
  /// y and z. <paramref name="GuiRotation"/> and <paramref name="GuiOrigin"/> lay the pile top-down in the slot.</summary>
  internal sealed record PileReference(
    Vec3d Rotation,
    Vec3d Origin,
    double Scale,
    double[] Grip,
    Vec3d GuiRotation,
    Vec3d GuiOrigin
  );

  private static readonly Vec3d X = new(1, 0, 0);
  private static readonly Vec3d Y = new(0, 1, 0);
  private static readonly Vec3d Z = new(0, 0, 1);

  internal static readonly HandReference Spear = new(
    [X, Y, Z],
    2.3478,
    new Vec3d(-90, 0, 0),
    0.80,
    [0.3842, 0.5325, 0.7043],
    0,
    new Vec3d(33, 0, -127),
    3.4
  );

  internal static readonly HandReference MetalPlate = new(
    [X, Z, Y],
    1,
    new Vec3d(94, 0, 0),
    0.75,
    [0.4407, 0.0692, -0.3209],
    0.3209,
    new Vec3d(-30, -44, -180),
    3.31
  );

  internal static readonly HandReference Ingot = new(
    [Z, X, Y],
    2,
    new Vec3d(0, -71, 18),
    0.75,
    [0.7432, 0.4847, 0.9476],
    0,
    new Vec3d(149, -36, 0),
    4.8
  );

  internal static readonly HandReference Rod = new(
    [X, Y, Z],
    2,
    new Vec3d(85, 0, 2),
    0.68,
    [0.2394, 0.4369, 0.8673],
    0,
    new Vec3d(-48, 134, 171),
    4
  );

  internal static readonly PileReference Pile = new(
    new Vec3d(94, 0, 0),
    new Vec3d(0.5, 0.1, 0.5),
    0.75,
    [0.2527, 0.3051, 0.4965],
    new Vec3d(60, 45, 0),
    new Vec3d(0.5, 0.05, 0.5)
  );

  /// <summary>The two-handed hold of a long item: the hand rotation that lays the long axis (the lay's first axis, z in
  /// the reference frame) level along the seraph's left-right at the box centre, at true size.</summary>
  internal static readonly HandReference LongHold = new(
    [Z, X, Y],
    0,
    new Vec3d(12.69, -165.82, 76.51),
    1,
    [0.5, 0.5, 0.5],
    0,
    new Vec3d(),
    1
  );

  /// <summary>A long item's carry clip and the length band it serves: <paramref name="Clip"/> holds items up to
  /// <paramref name="Longest"/> voxels long, with the hands <paramref name="Half"/> voxels either side of the
  /// centre line.</summary>
  internal readonly record struct LongCarry(
    string Clip,
    double Longest,
    double Half
  );

  /// <summary>The carries by band, shortest first: over 16 up to 24 voxels, over 24 up to 40, over 40.</summary>
  internal static readonly LongCarry[] LongCarries =
  [
    new("exlib-longcarry1", 24, 6),
    new("exlib-longcarry2", 40, 8),
    new("exlib-longcarry3", double.PositiveInfinity, 10),
  ];

  /// <summary>The player's left direction in the anchor frame of the long hold, which the hands' midpoint moves along
  /// by the carry's half spread, in voxels.</summary>
  internal static readonly Vec3d LongHandsAxis = new(
    0.2449051073902919,
    -0.2129157722241732,
    0.9458796764453361
  );

  /// <summary>The player's up direction in the anchor frame of the long hold, which a long item's box centre lies above
  /// the hands' midpoint along.</summary>
  internal static readonly Vec3d LongUp = new(
    -0.9428172527290073,
    0.1752006950152712,
    0.28354954491709694
  );

  /// <summary>The game item whose hold a declared tip copies for the kinds a handle holds.</summary>
  internal const string TipHoldCode = "game:knife-generic-iron";

  /// <summary>The hand scale of a tipped lump, a handled tool: the true size at which the game's hammer, saw and knife are held.</summary>
  internal const double ToolHeldScale = 1.0;

  /// <summary>The working end of <see cref="TipHoldCode"/> as a sign and an axis letter in its shape's frame.</summary>
  internal const string TipHoldEnd = "+x";

  /// <summary>The rotation about Y in degrees that the seraph's right-hand attachment point carries and a hand rotation adds to.</summary>
  internal const double HandYaw = 180;

  /// <summary>A fraction of the last stretch of a longtool's length that decides which end works.</summary>
  internal const double TipFraction = 0.1;

  /// <summary>The slot's item size in pixels at GUI scale 1, and the slot's own size.</summary>
  internal const double SlotItemPixels = 25.6;

  internal const double SlotPixels = 48;

  /// <summary>The share of the slot the largest projected extent of an item fills.</summary>
  internal const double SlotSpan = 0.8;

  /// <summary>The pixels the game shifts an item from the slot centre along x and y.</summary>
  internal const double SlotShiftX = 3;

  internal const double SlotShiftY = 1;

  /// <summary>The depth, in item sizes in front of the slot, at which the game draws the centre of a block whose
  /// gui origin is its own centre.</summary>
  internal const double SlotCentreDepth = 0.5;

  /// <summary>The spear's slot scale and the length in voxels of the spear it was authored on; a longtool's
  /// slot scale is this close-up scaled by the ratio of lengths.</summary>
  internal const double SpearSlotScale = 2.26;

  internal const double SpearLength = 46.7475;

  /// <summary>How far along a longtool's length, from the butt, its slot origin lies.</summary>
  internal const double SpearSlotOrigin = 0.8394;

  /// <summary>Blocks per mesh unit of a ground scale of 1.</summary>
  internal const double GroundUnit = 0.2;

  internal const string SpearIdle = "spearidle";
  internal const string SpearHit = "spearhit";
  internal const string BulkHold = "holdbothhandslarge";

  /// <summary>A partial block's reference extents: the slot span as a share of the slot, and the longest
  /// extent in blocks on the ground and in the hand.</summary>
  internal const double PartialSlotSpan = 0.7101;

  internal const double PartialGroundLong = 0.300;
  internal const double PartialHeldLong = 0.400;

  /// <summary>A multicell block's reference extents, as for a partial block.</summary>
  internal const double MulticellSlotSpan = 0.8884;

  internal const double MulticellGroundLong = 0.8629;
  internal const double MulticellHeldLong = 1.200;

  /// <summary>A bar, longtool or multicell block is long when its longest extent is over this many voxels and at least
  /// <see cref="LongRatio"/> times its middle. A longest extent within <see cref="LongTolerance"/> of the minimum
  /// is not over it.</summary>
  internal const double LongMinimum = 16;

  /// <summary>Voxels a longest extent must exceed <see cref="LongMinimum"/> by to count as over it, in voxels.</summary>
  internal const double LongTolerance = 0.01;

  internal const double LongRatio = 3;

  /// <summary>A block lies on its largest face on the ground when its shortest extent is at most this
  /// fraction of its longest.</summary>
  internal const double LeafRatio = 4;

  /// <summary>The game's hit and use clips, which a collectible keeps when it sets none.</summary>
  internal const string DefaultHit = "breakhand";

  internal const string DefaultUse = "interactstatic";

  internal const string DefaultReady = "helditemready";

  internal const string BlockReady = "heldblockready";
  internal const string BlockUse = "twohandplaceblock";
}
