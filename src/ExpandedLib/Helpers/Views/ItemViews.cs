using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using static ExpandedLib.Helpers.CollectibleViews;
using static ExpandedLib.Helpers.ViewReferences;
#if !GAME_GE_1_21
using FastVec3f = Vintagestory.API.MathTools.Vec3f;
#endif

namespace ExpandedLib.Helpers;

/// <summary>Computes the views of an item from its shape: the slot, third-person hand and ground transforms and
/// the held clips of the kind its drawn box gives it, copied from the vanilla item that kind follows.</summary>
public static class ItemViews {
  /// <summary>Computes the views of <paramref name="collectible"/>: the kind is its declared
  /// <c>attributes.itemViews.kind</c> or the one its drawn box gives. A block takes the game's block rotations.</summary>
  /// <remarks><c>attributes.itemViews.tip</c> names the working end of an item as a sign and an axis letter ("+y"); a
  /// tipped lump is held at true size, scale 1.0, and a tipped item is boxed along its shape's axes.
  /// <c>attributes.itemViews.grip</c> names the point of a tipped lump, bar, plate or bulk item that the right hand
  /// closes on, in voxels; the axis across the working end along which it lies off the box centre then points up out
  /// of the fist, as the knife's back does. A mod item or block with no <c>attributes.itemViews</c> key that draws a
  /// game item's or block's shape takes its shipped views.</remarks>
  /// <param name="api">The api of the side whose world is loaded.</param>
  /// <param name="collectible">The collectible to compute.</param>
  /// <returns>The views; null for kind <c>none</c>, no drawn box, or a kind of the other of item and block. A
  /// <c>held</c> of <c>hidden</c> gives the slot and ground views, a hand scale of 0 and no clips.</returns>
  /// <exception cref="InvalidOperationException">The declared kind is not a kind name in lower case, the declared
  /// <c>held</c> is not <c>hidden</c>, or a workpiece is computed in a world with no vanilla work item.</exception>
  /// <exception cref="ArgumentException">The declared tip is not a sign and one of x, y, z, or the declared
  /// <c>guiRotation</c> or <c>grip</c> is not an array of three numbers.</exception>
  public static ItemViewSet? Compute(
    ICoreAPI api,
    CollectibleObject collectible
  ) => Compute(api, collectible, true);

  // allowLong false keeps an item off the long carries, held on its kind's clips.
  internal static ItemViewSet? Compute(
    ICoreAPI api,
    CollectibleObject collectible,
    bool allowLong
  ) {
    bool hidden = HiddenHold(collectible);
    ItemViewSet? views = ComputeHeld(api, collectible, allowLong);
    return hidden && views != null ? Hide(views) : views;
  }

  // The views of a collectible held as nothing: the slot and ground stay, the hand scales to nothing, no clips.
  internal static ItemViewSet Hide(ItemViewSet views) =>
    views with {
      TpHand = HiddenHand,
      IdleClip = null,
      ReadyClip = null,
      HitClip = null,
      UseClip = null,
      Hidden = true,
    };

  // Scale 0 draws nothing in either hand; the game reads the hand transforms and leaves the pose to the idle clip.
  internal static ModelTransform HiddenHand {
    get {
      ModelTransform hand = new ModelTransform().EnsureDefaultValues();
      hand.Scale = 0;
      return hand;
    }
  }

  private static ItemViewSet? ComputeHeld(
    ICoreAPI api,
    CollectibleObject collectible,
    bool allowLong
  ) {
    if (OptedOut(collectible))
      return null;
    ItemViewKind? kind = KindOf(api, collectible);
    ViewBox? box = BoxOf(api, collectible);
    if (collectible is Block block) {
      if (
        kind != null
        && box != null
        && VanillaShape(api, block) is { } blockTwin
      )
        return ShippedBlock(blockTwin, kind.Value, box);
      return
        kind
          is ItemViewKind.Cube
            or ItemViewKind.Partial
            or ItemViewKind.Multicell
        && box != null
        ? ViewBlocks.Compute(kind.Value, box, GuiRotationOf(collectible))
        : null;
    }
    if (collectible is not Item item)
      return null;
    if (kind == ItemViewKind.Workpiece)
      return Workpiece(api);
    if (kind == null || box == null)
      return null;
    if (VanillaShape(api, item) is { } twin)
      return Shipped(api, item, twin, box);

    if (kind == ItemViewKind.Pile)
      return Pile(box);

    allowLong &= item.Code.Domain != "game";
    string? tip = item.Attributes?["itemViews"]?["tip"]?.AsString();
    Vec3d? guiRotation = GuiRotationOf(item);
    Vec3d? handGrip = HandGripOf(item);
    if (kind == ItemViewKind.Tool) {
      Item? carrier = CarrierOf(api, item);
      HandReference? carried =
        carrier == null ? null : FromCarrier(api, carrier);
      if (carried != null)
        return Held(
          api,
          kind.Value,
          box,
          tip,
          carried,
          guiRotation,
          allowLong,
          handGrip
        );
      kind = ByBox(box.Extents(), false, false);
    }
    HandReference? reference = ReferenceOf(kind.Value);
    return reference == null
      ? null
      : Held(
        api,
        kind.Value,
        box,
        tip,
        reference,
        guiRotation,
        allowLong,
        handGrip
      );
  }

  /// <summary>Computes the views of an item drawn as <paramref name="shape"/> and laid out as
  /// <paramref name="kind"/>, for a mod that wants the numbers without a collectible.</summary>
  /// <param name="api">The api of the side whose world is loaded.</param>
  /// <param name="shape">The shape's base, selectiveElements and rotateX/Y/Z are read.</param>
  /// <param name="kind">Longtool, Plate, Bulk, Bar, Lump or Pile.</param>
  /// <param name="tip">The working end as a sign and an axis letter ("+y"), or null; ignored for a pile.</param>
  /// <param name="guiRotation">The slot rotation in degrees about x, y and z, or null for the kind's; the slot
  /// origin is computed for it, and its scale too except for a longtool's, which keeps the spear's close-up. Ignored
  /// for a pile, whose slot keeps the nails' rotation.</param>
  /// <returns>The views, as the collectible overload gives an item of that shape and kind.</returns>
  /// <exception cref="ArgumentException"><paramref name="kind"/> is None, Tool, Workpiece or a block kind,
  /// whose reference is a collectible or a block; or, for a kind other than Pile, <paramref name="tip"/> is not a sign
  /// and one of x, y, z.</exception>
  /// <exception cref="InvalidOperationException">The shape does not load or has no drawn face.</exception>
  public static ItemViewSet Compute(
    ICoreAPI api,
    CompositeShape shape,
    ItemViewKind kind,
    string? tip = null,
    Vec3d? guiRotation = null
  ) {
    HandReference? reference = ReferenceOf(kind);
    if (reference == null && kind != ItemViewKind.Pile)
      throw new ArgumentException(
        $"kind {kind} has no fixed reference to lay a shape out against",
        nameof(kind)
      );
    ViewBox box =
      ItemBox(api, shape)
      ?? throw new InvalidOperationException(
        $"shape {shape.Base} does not load or has no drawn face"
      );
    if (kind == ItemViewKind.Pile)
      return Pile(box);
    return Held(api, kind, box, tip, reference!, guiRotation, true);
  }

  private static HandReference? ReferenceOf(ItemViewKind kind) =>
    kind switch {
      ItemViewKind.Longtool => Spear,
      ItemViewKind.Plate => MetalPlate,
      ItemViewKind.Bulk or ItemViewKind.Lump => Ingot,
      ItemViewKind.Bar => Rod,
      _ => null,
    };

  /// <summary>The views of a pile: one hand with the rotation, origin and scale of the game's nails and strips, solved so
  /// that the grip, at <see cref="ViewReferences.PileReference.Grip"/> of the drawn box from its low corner, lands on the
  /// hand; the slot top-down at the plate's slot span with the box centred; the ground at the plate's scale with the box resting on it.</summary>
  private static ItemViewSet Pile(ViewBox box) {
    PileReference pile = ViewReferences.Pile;
    double[] lo = [box.From.X, box.From.Y, box.From.Z];
    double[] hi = [box.To.X, box.To.Y, box.To.Z];
    var lay = new Lay(box.Axes, lo, hi);
    Vec3d[] corners =
    [
      .. Enumerable
        .Range(0, 8)
        .Select(c =>
          lay.Point([
            (c & 1) == 0 ? lo[0] : hi[0],
            (c & 2) == 0 ? lo[1] : hi[1],
            (c & 4) == 0 ? lo[2] : hi[2],
          ])
        ),
    ];

    double Along(double low, double high, double fraction) =>
      low + fraction * (high - low);
    Vec3d[] drawn = [.. box.Drawn.SelectMany(element => element)];
    var low = new Vec3d(
      drawn.Min(c => c.X),
      drawn.Min(c => c.Y),
      drawn.Min(c => c.Z)
    );
    var high = new Vec3d(
      drawn.Max(c => c.X),
      drawn.Max(c => c.Y),
      drawn.Max(c => c.Z)
    );
    var grip = new Vec3d(
      Along(low.X, high.X, pile.Grip[0]),
      Along(low.Y, high.Y, pile.Grip[1]),
      Along(low.Z, high.Z, pile.Grip[2])
    );

    double s = pile.Scale;
    double[,] hand = Rotation(
      new Vec3d(pile.Rotation.X, pile.Rotation.Y - HandYaw, pile.Rotation.Z)
    );
    Vec3d held = Mul(
      hand,
      new Vec3d(
        grip.X / 16 - pile.Origin.X,
        grip.Y / 16 - pile.Origin.Y,
        grip.Z / 16 - pile.Origin.Z
      )
    );
    var tp = new ModelTransform {
      Translation = new FastVec3f(
        (float)(-held.X - pile.Origin.X / s),
        (float)(-held.Y - pile.Origin.Y / s),
        (float)(-held.Z - pile.Origin.Z / s)
      ),
      Rotation = new FastVec3f(
        (float)pile.Rotation.X,
        (float)pile.Rotation.Y,
        (float)pile.Rotation.Z
      ),
      Origin = new FastVec3f(
        (float)pile.Origin.X,
        (float)pile.Origin.Y,
        (float)pile.Origin.Z
      ),
      Scale = (float)s,
      Rotate = true,
    };

    double[,] turn = Rotation(pile.GuiRotation);
    Vec3d[] flat =
    [
      .. corners.Select(c =>
        Mul(
          turn,
          new Vec3d(
            c.X / 16 - pile.GuiOrigin.X,
            c.Y / 16 - pile.GuiOrigin.Y,
            c.Z / 16 - pile.GuiOrigin.Z
          )
        )
      ),
    ];
    double width = flat.Max(c => c.X) - flat.Min(c => c.X);
    double height = flat.Max(c => c.Y) - flat.Min(c => c.Y);
    double guiScale =
      SlotSpan * SlotPixels / (SlotItemPixels * Math.Max(width, height));
    double size = SlotItemPixels * guiScale;
    var gui = new ModelTransform {
      Translation = new FastVec3f(
        (float)(
          SlotShiftX
          - pile.GuiOrigin.X
          - size * (flat.Max(c => c.X) + flat.Min(c => c.X)) / 2
        ),
        (float)(
          SlotShiftY
          - pile.GuiOrigin.Y
          - size * (flat.Max(c => c.Y) + flat.Min(c => c.Y)) / 2
        ),
        0
      ),
      Rotation = new FastVec3f(
        (float)pile.GuiRotation.X,
        (float)pile.GuiRotation.Y,
        (float)pile.GuiRotation.Z
      ),
      Origin = new FastVec3f(
        (float)pile.GuiOrigin.X,
        (float)pile.GuiOrigin.Y,
        (float)pile.GuiOrigin.Z
      ),
      Scale = (float)guiScale,
      Rotate = true,
    };

    double groundScale = MetalPlate.GroundScale;
    var centre = new Vec3d(
      (low.X + high.X) / 2,
      (low.Y + high.Y) / 2,
      (low.Z + high.Z) / 2
    );
    var ground = new ModelTransform {
      Translation = new FastVec3f(
        0,
        (float)(GroundUnit * groundScale * (centre.Y - low.Y) / 16),
        0
      ),
      Rotation = new FastVec3f(0, 0, 0),
      Origin = new FastVec3f(
        (float)(centre.X / 16),
        (float)(centre.Y / 16),
        (float)(centre.Z / 16)
      ),
      Scale = (float)groundScale,
      Rotate = true,
    };

    return new ItemViewSet(
      ItemViewKind.Pile,
      gui,
      tp,
      ground,
      null,
      null,
      null,
      null,
      new Vec3d(lo[0], lo[1], lo[2]),
      new Vec3d(hi[0], hi[1], hi[2]),
      box.Axes,
      grip
    );
  }

  /// <summary>The vanilla item whose views a tool follows: among the game's items carrying the same <c>tool</c>
  /// value, the shortest code beginning with the value and a dash, else the first code; null when none carries it.</summary>
  internal static Item? CarrierOf(ICoreAPI api, Item item) =>
    CarrierOf(api, item.Tool, item);

  /// <summary>The vanilla item whose views the tool value <paramref name="tool"/> follows, as
  /// <see cref="CarrierOf(ICoreAPI, Item)"/> picks it, leaving <paramref name="except"/> out of the choice.</summary>
  internal static Item? CarrierOf(ICoreAPI api, EnumTool? tool, Item? except) {
    if (tool is not { } value)
      return null;
    string prefix = value.ToString().ToLowerInvariant() + "-";
    Item[] carriers =
    [
      .. api.World.Items.Where(i =>
        i?.Code != null
        && i != except
        && i.Code.Domain == "game"
        && i.Tool == value
      ),
    ];
    Item[] named =
    [
      .. carriers.Where(i =>
        i.Code.Path.StartsWith(prefix, StringComparison.Ordinal)
      ),
    ];
    return (named.Length > 0 ? named : carriers)
      .OrderBy(i => named.Length > 0 ? i.Code.Path.Length : 0)
      .ThenBy(i => i.Code.Path, StringComparer.Ordinal)
      .FirstOrDefault();
  }

  // The game item that draws the same shape as a mod item with no itemViews key other than held; the first by
  // ordinal code. A game item has none.
  internal static Item? VanillaShape(ICoreAPI api, Item item) {
    if (
      item.Code?.Domain == "game"
      || item.Shape?.Base == null
      || DeclaresViews(item)
    )
      return null;
    string[] keep = item.Shape.SelectiveElements ?? [];
    return api
      .World.Items.Where(i =>
        i?.Code?.Domain == "game"
        && i.Shape?.Base != null
        && i.Shape.Base.Equals(item.Shape.Base)
        && keep.SequenceEqual(i.Shape.SelectiveElements ?? [])
      )
      .OrderBy(i => i.Code.ToString(), StringComparer.Ordinal)
      .FirstOrDefault();
  }

  // The game block that draws a mod block's shape, an exact base before one ending in * (see SameShape), then by
  // ordinal code. A game block has none, nor has one drawing a generic shape under game:block/basic/.
  internal static Block? VanillaShape(ICoreAPI api, Block block) {
    if (
      block.Code?.Domain == "game"
      || block.Shape?.Base == null
      || block.Shape.Base.Domain == "game"
        && block.Shape.Base.Path.StartsWith(
          "block/basic/",
          StringComparison.Ordinal
        )
      || DeclaresViews(block)
    )
      return null;
    string[] keep = block.Shape.SelectiveElements ?? [];
    return api
      .World.Blocks.Where(b =>
        b?.Code?.Domain == "game"
        && b.Shape?.Base != null
        && SameShape(b.Shape.Base, block.Shape.Base)
        && keep.SequenceEqual(b.Shape.SelectiveElements ?? [])
      )
      .OrderBy(b => b.Shape.Base.Equals(block.Shape.Base) ? 0 : 1)
      .ThenBy(b => b.Code.ToString(), StringComparer.Ordinal)
      .FirstOrDefault();
  }

  // A game base ending in * matches a mod base in its directory that starts with the text before the star.
  private static bool SameShape(AssetLocation game, AssetLocation mod) {
    if (game.Equals(mod))
      return true;
    if (game.Domain != mod.Domain || !game.Path.EndsWith('*'))
      return false;
    string prefix = game.Path[..^1];
    return mod.Path.StartsWith(prefix, StringComparison.Ordinal)
      && mod.Path.IndexOf('/', prefix.Length) < 0;
  }

  private static bool DeclaresViews(CollectibleObject item) =>
    item.Attributes?["itemViews"]?.Token is JObject views
    && views.Properties().Any(p => p.Name != "held");

  // The shipped views of a game item, for a mod item that draws its shape.
  private static ItemViewSet Shipped(
    ICoreAPI api,
    Item item,
    Item twin,
    ViewBox box
  ) {
    ModelTransform hand =
      twin.TpHandTransform?.Clone() ?? ModelTransform.ItemDefaultTp();
    Lay lay = Lay.Of(box, true, null);
    return new ItemViewSet(
      ByBox(box.Extents(), false, false),
      twin.GuiTransform?.Clone() ?? ModelTransform.ItemDefaultGui(),
      hand,
      twin.GroundTransform?.Clone() ?? ModelTransform.ItemDefaultGround(),
      twin.HeldRightTpIdleAnimation,
      twin.HeldRightReadyAnimation == DefaultReady
        ? null
        : twin.HeldRightReadyAnimation,
      twin.HeldTpHitAnimation == DefaultHit ? null : twin.HeldTpHitAnimation,
      twin.HeldTpUseAnimation == DefaultUse ? null : twin.HeldTpUseAnimation,
      new Vec3d(lay.Lo[0], lay.Lo[1], lay.Lo[2]),
      new Vec3d(lay.Hi[0], lay.Hi[1], lay.Hi[2]),
      lay.Axes,
      HandGrip(hand)
    );
  }

  // The shipped transforms of a game block, for a mod block that draws its shape.
  private static ItemViewSet ShippedBlock(
    Block twin,
    ItemViewKind kind,
    ViewBox box
  ) =>
    new(
      kind,
      twin.GuiTransform?.Clone() ?? ModelTransform.BlockDefaultGui(),
      twin.TpHandTransform?.Clone() ?? ModelTransform.BlockDefaultTp(),
      twin.GroundTransform?.Clone() ?? ModelTransform.BlockDefaultGround(),
      null,
      null,
      null,
      null,
      new Vec3d(box.From.X, box.From.Y, box.From.Z),
      new Vec3d(box.To.X, box.To.Y, box.To.Z),
      box.Axes,
      null
    );

  private static ItemViewSet Workpiece(ICoreAPI api) {
    Item reference = api
      .World.Items.Where(i => i is ItemWorkItem && i.Code?.Domain == "game")
      .OrderBy(i => i.Code.ToString(), StringComparer.Ordinal)
      .First();
    return new ItemViewSet(
      ItemViewKind.Workpiece,
      reference.GuiTransform?.Clone() ?? ModelTransform.ItemDefaultGui(),
      reference.TpHandTransform?.Clone() ?? ModelTransform.ItemDefaultTp(),
      reference.GroundTransform?.Clone() ?? ModelTransform.ItemDefaultGround(),
      null,
      null,
      null,
      null,
      null,
      null,
      null,
      null
    );
  }

  // The point of the shape, in voxels, that a hand transform puts on the hand.
  private static Vec3d HandGrip(ModelTransform tf) {
    double s = tf.ScaleXYZ.X;
    double[,] r = Rotation(
      new Vec3d(tf.Rotation.X, tf.Rotation.Y - HandYaw, tf.Rotation.Z)
    );
    var back = new double[3, 3];
    for (int i = 0; i < 3; i++)
      for (int j = 0; j < 3; j++)
        back[i, j] = r[j, i];
    Vec3d o = new(tf.Origin.X, tf.Origin.Y, tf.Origin.Z);
    Vec3d q = Mul(
      back,
      new Vec3d(
        -o.X / s - tf.Translation.X,
        -o.Y / s - tf.Translation.Y,
        -o.Z / s - tf.Translation.Z
      )
    );
    return new Vec3d((o.X + q.X) * 16, (o.Y + q.Y) * 16, (o.Z + q.Z) * 16);
  }

  // The hand reference a carrier's shipped views make: its grip is the point of its shape that its hand
  // transform puts on the hand.
  private static HandReference? FromCarrier(
    ICoreAPI api,
    Item carrier,
    string? tip = null
  ) {
    ModelTransform? tf = carrier.TpHandTransform;
    ViewBox? box = BoxOf(api, carrier);
    if (tf == null || box == null)
      return null;
    Lay lay = Lay.Of(box, true, tip);
    double s = tf.ScaleXYZ.X;
    Vec3d grip = HandGrip(tf);
    double[] u = lay.Coords(grip);
    box.Nearest(grip, out double off);
    return new HandReference(
      lay.Axes,
      lay.Extent(2),
      new Vec3d(tf.Rotation.X, tf.Rotation.Y, tf.Rotation.Z),
      s,
      [.. u.Select((v, k) => (v - lay.Lo[k]) / lay.Extent(k))],
      off,
      carrier.GuiTransform == null
        ? new Vec3d()
        : new Vec3d(
          carrier.GuiTransform.Rotation.X,
          carrier.GuiTransform.Rotation.Y,
          carrier.GuiTransform.Rotation.Z
        ),
      carrier.GroundTransform?.ScaleXYZ.X
        ?? ModelTransform.ItemDefaultGround().ScaleXYZ.X
    );
  }

  // The game item whose hold a tipped item copies, with its working end up and out of the fist; null when
  // the world has none.
  private static Item? TipCarrier(ICoreAPI api) =>
    api.World.GetItem(new AssetLocation(TipHoldCode));

  private static ItemViewSet Held(
    ICoreAPI api,
    ItemViewKind kind,
    ViewBox box,
    string? tip,
    HandReference reference,
    Vec3d? guiRotation,
    bool allowLong,
    Vec3d? handGrip = null
  ) {
    bool longHeld = kind is ItemViewKind.Longtool or ItemViewKind.Tool;
    bool isLong = allowLong && IsLong(kind, box.Extents());
    Lay slotLay = Lay.Of(box, longHeld, tip);
    if (kind is ItemViewKind.Bulk or ItemViewKind.Lump && tip == null)
      slotLay = Upright(slotLay, reference, guiRotation);
    Lay lay = LongLay(kind, box, tip);
    double[,] slotTurn = Turn(slotLay, reference, out _);
    ModelTransform hand;
    Vec3d grip;
    Item? knife = null;
    HandReference? hold = null;
    string? carry = null;
    if (isLong) {
      hand = LongHand(lay, box, out grip, out carry);
    } else {
      knife = tip != null && !longHeld ? TipCarrier(api) : null;
      hold = knife == null ? null : FromCarrier(api, knife, TipHoldEnd);
      HandReference grasp =
        hold == null
          ? reference
          : hold with {
            Scale = kind == ItemViewKind.Lump ? ToolHeldScale : reference.Scale,
          };
      Vec3d? declared = hold == null ? null : handGrip;
      double[,] turn = Turn(
        declared == null ? lay : GripUp(lay, declared),
        grasp,
        out bool mirrored
      );
      double[,] r = Mul(
        Rotation(
          new Vec3d(
            grasp.Rotation.X,
            grasp.Rotation.Y - HandYaw,
            grasp.Rotation.Z
          )
        ),
        turn
      );
      Vec3d euler = Euler(r);
      grip =
        declared
        ?? (
          kind == ItemViewKind.Bulk && tip == null
            ? BulkGrip(lay, box)
            : Grip(lay, box, grasp, mirrored)
        );
      double s = grasp.Scale;
      hand = new ModelTransform {
        Translation = new FastVec3f(
          (float)(-grip.X / 16 / s),
          (float)(-grip.Y / 16 / s),
          (float)(-grip.Z / 16 / s)
        ),
        Rotation = new FastVec3f(
          (float)Wrap(euler.X),
          (float)Wrap(euler.Y + HandYaw),
          (float)Wrap(euler.Z)
        ),
        Origin = new FastVec3f(
          (float)(grip.X / 16),
          (float)(grip.Y / 16),
          (float)(grip.Z / 16)
        ),
        Scale = (float)s,
        Rotate = true,
      };
    }
    string? idle =
      carry
      ?? (
        hold != null
          ? null
          : kind switch {
            ItemViewKind.Longtool => SpearIdle,
            ItemViewKind.Bulk => BulkHold,
            _ => null,
          }
      );
    string? ready =
      carry
      ?? (
        hold != null
          ? knife!.HeldRightReadyAnimation == DefaultReady
            ? null
            : knife.HeldRightReadyAnimation
          : idle
      );
    return new ItemViewSet(
      kind,
      Slot(kind, slotLay, reference, slotTurn, guiRotation),
      hand,
      Ground(slotLay, reference),
      idle,
      ready,
      carry ?? (kind == ItemViewKind.Longtool ? SpearHit : null),
      isLong ? BlockUse : null,
      new Vec3d(lay.Lo[0], lay.Lo[1], lay.Lo[2]),
      new Vec3d(lay.Hi[0], lay.Hi[1], lay.Hi[2]),
      lay.Axes,
      grip
    );
  }

  // The height of the block's up axis in the carry, of one, under which it lies level.
  private const double LevelUp = 0.5;

  /// <summary>The lay a long item's hand is solved on: oriented to its tip when it has one, else to its working end
  /// for a longtool or tool, else the unoriented lay of a bar or bulk item. A long block the turn onto the carry would lay
  /// with its up axis level has its two shorter axes swapped where that stands it up, and a block whose up axis would
  /// point down has its longest axis turned end for end.</summary>
  /// <param name="kind">The kind of the item; a block's is a block kind.</param>
  /// <param name="box">The drawn box.</param>
  /// <param name="tip">The working end as a sign and an axis letter ("+y"), or null.</param>
  internal static Lay LongLay(ItemViewKind kind, ViewBox box, string? tip) {
    if (tip != null)
      return Lay.Of(box, true, tip);
    Lay lay = Lay.Of(
      box,
      kind is ItemViewKind.Longtool or ItemViewKind.Tool,
      null
    );
    if (kind != ItemViewKind.Multicell)
      return lay;
    double up = LongUpOf(LongTurn(lay)).Y;
    if (Math.Abs(up) < LevelUp && IsLong(kind, box.Extents())) {
      Lay rolled = lay.Roll();
      double over = LongUpOf(LongTurn(rolled)).Y;
      if (Math.Abs(over) >= LevelUp)
        (lay, up) = (rolled, over);
    }
    return up < 0 ? lay.FlipLongest() : lay;
  }

  /// <summary>The two-handed hold of a long item: its longest axis level along the seraph's left-right, resting on the
  /// hands of the carry its length picks, its box centre above the hands' midpoint by the height of the centre over the
  /// drawn underside at the two hand stations, at true size.</summary>
  /// <param name="lay">The lay of the item's drawn box.</param>
  /// <param name="box">The drawn box, whose elements give the underside.</param>
  /// <param name="centre">The box centre in voxels in the shape's frame, the point the hand transform puts above the hands.</param>
  /// <param name="carry">The carry clip of the item's length band.</param>
  internal static ModelTransform LongHand(
    Lay lay,
    ViewBox box,
    out Vec3d centre,
    out string carry
  ) {
    double[,] r = LongTurn(lay);
    Vec3d euler = Euler(r);
    double[] mid = [.. lay.Lo.Select((lo, k) => (lo + lay.Hi[k]) / 2)];
    centre = lay.Point(mid);
    LongCarry band = LongCarries.First(b =>
      lay.Extent(0) <= b.Longest + LongTolerance
    );
    carry = band.Clip;
    Vec3d up = LongUpOf(r);
    double centreHeight = Dot(centre, up);
    double rest = new[] { mid[0] - band.Half, mid[0] + band.Half }
      .Select(station =>
        centreHeight - UndersideOrLowest(lay, box, up, station)
      )
      .Max();
    double s = LongHold.Scale;
    return new ModelTransform {
      Translation = new FastVec3f(
        (float)(
          (band.Half * LongHandsAxis.X + rest * LongUp.X - centre.X) / 16 / s
        ),
        (float)(
          (band.Half * LongHandsAxis.Y + rest * LongUp.Y - centre.Y) / 16 / s
        ),
        (float)(
          (band.Half * LongHandsAxis.Z + rest * LongUp.Z - centre.Z) / 16 / s
        )
      ),
      Rotation = new FastVec3f(
        (float)Wrap(euler.X),
        (float)Wrap(euler.Y + HandYaw),
        (float)Wrap(euler.Z)
      ),
      Origin = new FastVec3f(
        (float)(centre.X / 16),
        (float)(centre.Y / 16),
        (float)(centre.Z / 16)
      ),
      Scale = (float)s,
      Rotate = true,
    };
  }

  private static double[,] LongTurn(Lay lay) =>
    Mul(
      Rotation(
        new Vec3d(
          LongHold.Rotation.X,
          LongHold.Rotation.Y - HandYaw,
          LongHold.Rotation.Z
        )
      ),
      Turn(lay, LongHold, out _)
    );

  private static Vec3d LongUpOf(double[,] r) =>
    new(
      r[0, 0] * LongUp.X + r[1, 0] * LongUp.Y + r[2, 0] * LongUp.Z,
      r[0, 1] * LongUp.X + r[1, 1] * LongUp.Y + r[2, 1] * LongUp.Z,
      r[0, 2] * LongUp.X + r[1, 2] * LongUp.Y + r[2, 2] * LongUp.Z
    );

  /// <summary>The points of a long item that rest on the two hands of its carry: at the carry's two stations, a half
  /// spread either side of the box centre along the longest axis, on the drawn underside.</summary>
  /// <param name="lay">The lay of the item's drawn box.</param>
  /// <param name="box">The drawn box, whose elements give the underside.</param>
  /// <returns>The points at the lower and the higher station along the longest axis, in voxels in the shape's frame.
  /// A station no drawn element reaches takes the lowest drawn point.</returns>
  internal static Vec3d[] LongGrips(Lay lay, ViewBox box) {
    Vec3d up = LongUpOf(LongTurn(lay));
    double[] mid = [.. lay.Lo.Select((lo, k) => (lo + lay.Hi[k]) / 2)];
    LongCarry band = LongCarries.First(b =>
      lay.Extent(0) <= b.Longest + LongTolerance
    );
    return
    [
      .. new[] { mid[0] - band.Half, mid[0] + band.Half }.Select(station =>
      {
        Vec3d at = lay.Point([station, mid[1], mid[2]]);
        double lift = UndersideOrLowest(lay, box, up, station) - Dot(at, up);
        return new Vec3d(
          at.X + lift * up.X,
          at.Y + lift * up.Y,
          at.Z + lift * up.Z
        );
      }),
    ];
  }

  private static double Dot(Vec3d a, Vec3d b) =>
    a.X * b.X + a.Y * b.Y + a.Z * b.Z;

  // The underside at the station; the lowest drawn point when no element reaches it.
  private static double UndersideOrLowest(
    Lay lay,
    ViewBox box,
    Vec3d up,
    double station
  ) =>
    Underside(lay, box, up, station)
    ?? box.Drawn.SelectMany(p => p).Min(p => Dot(p, up));

  // The lowest height along up of the drawn elements' cross-section at the station, a position along the lay's longest
  // axis; null when no element reaches it.
  private static double? Underside(
    Lay lay,
    ViewBox box,
    Vec3d up,
    double station
  ) {
    double? lowest = null;
    foreach (Vec3d[] corners in box.Drawn)
      for (int i = 0; i < 8; i++)
        for (int bit = 1; bit < 8; bit <<= 1) {
          if ((i & bit) != 0)
            continue;
          Vec3d a = corners[i];
          Vec3d b = corners[i | bit];
          double ua = lay.Coords(a)[0];
          double ub = lay.Coords(b)[0];
          if (station < Math.Min(ua, ub) || station > Math.Max(ua, ub))
            continue;
          double t = ua == ub ? 0 : (station - ua) / (ub - ua);
          double height = Dot(
            new Vec3d(
              a.X + t * (b.X - a.X),
              a.Y + t * (b.Y - a.Y),
              a.Z + t * (b.Z - a.Z)
            ),
            up
          );
          if (ua == ub)
            height = Math.Min(height, Dot(b, up));
          lowest = lowest == null ? height : Math.Min(lowest.Value, height);
        }
    return lowest;
  }

  // The matrix that carries the lay's axes onto the reference's, mirrored about the shortest where the two
  // frames differ in handedness.
  private static double[,] Turn(
    Lay lay,
    HandReference reference,
    out bool mirrored
  ) {
    var turn = new double[3, 3];
    for (int k = 0; k < 3; k++)
      for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
          turn[i, j] +=
            Lay.Component(reference.Axes[k], i) * Lay.Component(lay.Axes[k], j);
    mirrored = Det(turn) < 0;
    if (mirrored)
      for (int i = 0; i < 3; i++)
        for (int j = 0; j < 3; j++)
          turn[i, j] -=
            2
            * Lay.Component(reference.Axes[2], i)
            * Lay.Component(lay.Axes[2], j);
    return turn;
  }

  // The reference's slot rotation after the lay's turn, or the declared one, the origin on the box centre (a longtool's on the
  // spear's close-up), and a translation that puts the origin on the slot centre.
  private static ModelTransform Slot(
    ItemViewKind kind,
    Lay lay,
    HandReference reference,
    double[,] turn,
    Vec3d? guiRotation
  ) {
    double[,] r =
      guiRotation != null
        ? Rotation(guiRotation)
        : Mul(Rotation(reference.GuiRotation), turn);
    double[] mid = [.. lay.Lo.Select((lo, k) => (lo + lay.Hi[k]) / 2)];
    bool longtool = kind == ItemViewKind.Longtool;
    if (longtool)
      mid[0] = lay.Lo[0] + SpearSlotOrigin * lay.Extent(0);
    Vec3d o = lay.Point(mid);
    double reach = 0,
      deepest = 0;
    for (int c = 0; c < 8; c++) {
      Vec3d corner = lay.Point([
        (c & 1) == 0 ? lay.Lo[0] : lay.Hi[0],
        (c & 2) == 0 ? lay.Lo[1] : lay.Hi[1],
        (c & 4) == 0 ? lay.Lo[2] : lay.Hi[2],
      ]);
      Vec3d v = Mul(
        r,
        new Vec3d(corner.X - o.X, corner.Y - o.Y, corner.Z - o.Z)
      );
      reach = Math.Max(reach, Math.Max(Math.Abs(v.X), Math.Abs(v.Y)));
      deepest = Math.Min(deepest, v.Z);
    }
    double span = 2 * reach / 16;
    double s = longtool
      ? SpearSlotScale * SpearLength / lay.Extent(0)
      : SlotSpan * SlotPixels / (SlotItemPixels * span);
    Vec3d euler = Euler(r);
    Vec3d centre = lay.Point([
      .. lay.Lo.Select((lo, k) => (lo + lay.Hi[k]) / 2),
    ]);
    double centreDepth =
      s
      * Mul(r, new Vec3d(centre.X - o.X, centre.Y - o.Y, centre.Z - o.Z)).Z
      / 16;
    return new ModelTransform {
      Translation = new FastVec3f(
        (float)(SlotShiftX - o.X / 16),
        (float)(SlotShiftY - o.Y / 16),
        (float)SlotDepthShift(
          o.Z / 16 + centreDepth,
          centreDepth - s * deepest / 16
        )
      ),
      Rotation = new FastVec3f(
        (float)Wrap(euler.X),
        (float)Wrap(euler.Y),
        (float)Wrap(euler.Z)
      ),
      Origin = new FastVec3f(
        (float)(o.X / 16),
        (float)(o.Y / 16),
        (float)(o.Z / 16)
      ),
      Scale = (float)s,
      Rotate = true,
    };
  }

  /// <summary>The slot translation along z, in pixels at GUI scale 1, that brings a box centre at
  /// <paramref name="depth"/> to the depth the game draws its own block's centre at, or nearer when the box reaches
  /// farther behind its centre than that depth lies in front of the stack.</summary>
  /// <param name="depth">The depth of the box centre in blocks, as the origin's z and the turned offset of the centre
  /// from the origin give it at slot scale.</param>
  /// <param name="behind">How far the deepest corner of the box lies behind its centre, in blocks at slot scale; 0
  /// leaves the centre at the block's depth.</param>
  /// <remarks>The game moves the origin by its z times the item size, so a box reaching behind the depth the stack
  /// draws at can sink behind the slot's background, which covers it.</remarks>
  internal static double SlotDepthShift(double depth, double behind = 0) =>
    SlotItemPixels * (Math.Max(SlotCentreDepth, behind) - depth);

  // The short axis vertical and the long axis along x, the origin on the box centre, resting on y 0.
  private static ModelTransform Ground(Lay lay, HandReference reference) {
    double handed =
      Det(
        new double[,]
        {
          { lay.Axes[0].X, lay.Axes[0].Y, lay.Axes[0].Z },
          { lay.Axes[1].X, lay.Axes[1].Y, lay.Axes[1].Z },
          { lay.Axes[2].X, lay.Axes[2].Y, lay.Axes[2].Z },
        }
      ) > 0
        ? -1
        : 1;
    double[,] target =
    {
      { 1, 0, 0 },
      { 0, 0, 1 },
      { 0, handed, 0 },
    };
    var r = new double[3, 3];
    for (int i = 0; i < 3; i++)
      for (int j = 0; j < 3; j++)
        for (int k = 0; k < 3; k++)
          r[i, j] += target[i, k] * Lay.Component(lay.Axes[k], j);
    // The game turns about y, then z, then x: the angles of Ry * Rz * Rx are Euler's of the relabelled matrix.
    int[] next = [1, 2, 0];
    var relabelled = new double[3, 3];
    for (int i = 0; i < 3; i++)
      for (int j = 0; j < 3; j++)
        relabelled[i, j] = r[next[i], next[j]];
    Vec3d euler = Euler(relabelled);
    Vec3d o = lay.Point([.. lay.Lo.Select((lo, k) => (lo + lay.Hi[k]) / 2)]);
    double s = reference.GroundScale;
    return new ModelTransform {
      Translation = new FastVec3f(
        0,
        (float)(GroundUnit * s * lay.Extent(2) / 32),
        0
      ),
      Rotation = new FastVec3f(
        (float)Wrap(euler.Z),
        (float)Wrap(euler.X),
        (float)Wrap(euler.Y)
      ),
      Origin = new FastVec3f(
        (float)(o.X / 16),
        (float)(o.Y / 16),
        (float)(o.Z / 16)
      ),
      Scale = (float)s,
      Rotate = true,
    };
  }

  // Fractions along the lay's two longer axes, a clearance across the shortest; a point farther
  // from the drawn elements than the reference's own is moved onto the nearest drawn point.
  private static Vec3d Grip(
    Lay lay,
    ViewBox box,
    HandReference reference,
    bool mirrored
  ) {
    double[] u = new double[3];
    for (int k = 0; k < 2; k++)
      u[k] = lay.Lo[k] + reference.Grip[k] * lay.Extent(k);
    double f = reference.Grip[2];
    bool referenceTop = f >= 0.5;
    double clearance = referenceTop
      ? (f - 1) * reference.Thickness
      : -f * reference.Thickness;
    u[2] =
      referenceTop != mirrored ? lay.Hi[2] + clearance : lay.Lo[2] - clearance;
    Vec3d grip = lay.Point(u);
    Vec3d near = box.Nearest(grip, out double distance);
    return distance > reference.OffDrawn + 1e-6 ? near : grip;
  }

  /// <summary>The lay with the one of its two shorter axes along which <paramref name="grip"/> lies farther off the box
  /// centre second, pointing toward the grip, so that the turn onto the knife's hold stands the handle above the
  /// working end; a tie keeps the middle axis.</summary>
  /// <param name="lay">The lay oriented to the working end.</param>
  /// <param name="grip">The declared grip, in voxels in the shape's frame.</param>
  internal static Lay GripUp(Lay lay, Vec3d grip) {
    double[] u = lay.Coords(grip);
    double Off(int k) => u[k] - (lay.Lo[k] + lay.Hi[k]) / 2;
    Lay up =
      Math.Abs(Off(2)) > Math.Abs(Off(1)) + 1e-6
        ? new Lay(
          [lay.Axes[0], lay.Axes[2], lay.Axes[1]],
          [lay.Lo[0], lay.Lo[2], lay.Lo[1]],
          [lay.Hi[0], lay.Hi[2], lay.Hi[1]]
        )
        : lay;
    double[] v = up.Coords(grip);
    return v[1] < (up.Lo[1] + up.Hi[1]) / 2 ? up.Flip(1) : up;
  }

  /// <summary>The lay turned over, by the fewest axis flips, so that the shape's +Y points up in the slot and, where the
  /// ground view stands the shape on its Y axis, on the ground.</summary>
  /// <param name="lay">The unoriented lay of a bulk or lump box.</param>
  /// <param name="reference">The reference the slot view follows.</param>
  /// <param name="guiRotation">The declared slot rotation, or null.</param>
  /// <returns>The lay itself when no flip puts +Y up in both views.</returns>
  internal static Lay Upright(
    Lay lay,
    HandReference reference,
    Vec3d? guiRotation
  ) {
    int[][] flips =
    [
      [],
      [1],
      [0],
      [2],
      [0, 1],
      [1, 2],
      [0, 2],
      [0, 1, 2],
    ];
    foreach (int[] flip in flips) {
      Lay candidate = lay;
      foreach (int k in flip)
        candidate = candidate.Flip(k);
      if (GuiUp(candidate, reference, guiRotation) && GroundUp(candidate))
        return candidate;
    }
    return lay;
  }

  // Whether the shape's +Y points up on screen in the slot view, whose pixel rows grow downward.
  private static bool GuiUp(
    Lay lay,
    HandReference reference,
    Vec3d? guiRotation
  ) =>
    (
      guiRotation != null
        ? Rotation(guiRotation)
        : Mul(Rotation(reference.GuiRotation), Turn(lay, reference, out _))
    )[1, 1] < 0;

  // Whether the ground view, which stands the lay's shortest axis up, leaves +Y up; true when that axis is not Y.
  private static bool GroundUp(Lay lay) =>
    Math.Abs(lay.Axes[2].Y) < 0.5 || lay.Axes[2].Y > 0;

  private static Vec3d BulkGrip(Lay lay, ViewBox box) =>
    box.Nearest(
      lay.Point([.. lay.Lo.Select((lo, k) => (lo + lay.Hi[k]) / 2)]),
      out _
    );

  private static double Det(double[,] m) =>
    m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
    - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
    + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

  // The angles in degrees whose Rx * Ry * Rz is r.
  private static Vec3d Euler(double[,] r) {
    double b = Math.Asin(Math.Clamp(r[0, 2], -1, 1));
    double a,
      c = 0;
    if (Math.Abs(r[0, 2]) < 1 - 1e-9) {
      a = Math.Atan2(-r[1, 2], r[2, 2]);
      c = Math.Atan2(-r[0, 1], r[0, 0]);
    } else {
      a = Math.Atan2(r[2, 1], r[1, 1]);
    }
    return new Vec3d(a * 180 / Math.PI, b * 180 / Math.PI, c * 180 / Math.PI);
  }

  private static double Wrap(double degrees) =>
    degrees - 360 * Math.Round(degrees / 360);
}
