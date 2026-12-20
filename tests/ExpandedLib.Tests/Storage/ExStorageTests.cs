using System;
using System.Linq;
using ExpandedLib.Definitions;
using ExpandedLib.Storage;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="ExStorage"/>: the class table, the pose, the pile and the lean.
/// </summary>
public class ExStorageTests {
  private static StorageFacts Facts(
    double a,
    double b = 1,
    double c = 1,
    double fill = 0.5,
    int maxStack = 1,
    bool stock = false
  ) => new(a, b, c, fill, maxStack, StockPiece: stock);

  private static StorageClass ClassOf(StorageFacts f) =>
    ExStorage.Classify(f).Class;

  private static Cuboidf Box(
    float x,
    float y,
    float z,
    float w,
    float h,
    float d
  ) => new(x, y, z, x + w, y + h, z + d);

  private static readonly Cuboidf Cell = new(0, 0, 0, 16, 16, 16);

  #region Classify

  // Fails when a row of the table moves or its edge shifts, or a stock code is tested after the
  // loose and quadrant rows.
  [Fact]
  public void Class_follows_the_table() {
    Assert.Equal(StorageClass.Quadrants, ClassOf(Facts(8, 8)));
    Assert.Equal(StorageClass.Halves, ClassOf(Facts(8.01, 8)));
    Assert.Equal(StorageClass.Halves, ClassOf(Facts(16, 8)));
    Assert.Equal(StorageClass.Single, ClassOf(Facts(16, 8.01)));
    Assert.Equal(StorageClass.Single, ClassOf(Facts(17, 16)));
    Assert.Equal(StorageClass.SingleLong, ClassOf(Facts(17.01, 2)));
    Assert.Equal(StorageClass.SingleLong, ClassOf(Facts(24, 2)));
    Assert.Equal(StorageClass.Exempt, ClassOf(Facts(24.01, 2)));

    Assert.Equal(StorageClass.Pile, ClassOf(Facts(7.5, 3, 1, 0.6, 64)));
    Assert.NotEqual(StorageClass.Pile, ClassOf(Facts(7.49, 3, 1, 0.6, 64)));
    Assert.NotEqual(StorageClass.Pile, ClassOf(Facts(7.5, 3, 1, 0.59, 64)));
    Assert.Equal(StorageClass.Pile, ClassOf(Facts(12, 10, 2, 0.85, 64)));
    Assert.NotEqual(StorageClass.Pile, ClassOf(Facts(12, 10, 2, 0.84, 64)));
    Assert.NotEqual(StorageClass.Pile, ClassOf(Facts(7.5, 3, 1, 0.6, 1)));

    Assert.Equal(StorageClass.Loose, ClassOf(Facts(6, 6, 6, 1, 64)));
    Assert.NotEqual(StorageClass.Loose, ClassOf(Facts(6, 6, 6, 1, 63)));
    Assert.Equal(
      StorageClass.Piece,
      ClassOf(Facts(6, 6, 6, 1, 64, stock: true))
    );
    Assert.Equal(
      StorageClass.Piece,
      ClassOf(Facts(8, 4, 4, 1, 1, stock: true))
    );
  }

  // Fails when the stock row cannot reach slot size or hands an over-long piece a layout.
  [Fact]
  public void A_stock_piece_is_classed_by_its_largest_piece() {
    Assert.Equal(
      "Quadrants",
      ExStorage.Classify(Facts(8, 4, 4, stock: true)).Layout
    );
    Assert.Equal(
      "Halves",
      ExStorage.Classify(Facts(16, 8, 4, stock: true)).Layout
    );
    Assert.Equal(
      "SingleCenter",
      ExStorage.Classify(Facts(17, 9, 4, stock: true)).Layout
    );
    StorageSpec over = ExStorage.Classify(Facts(17.01, 2, 2, stock: true));
    Assert.Equal(StorageClass.Exempt, over.Class);
    Assert.Equal(ExStorage.RackReason, over.Reason);
  }

  // Fails when Kept, a tool or an unplaceable def is read as a size.
  [Fact]
  public void Kept_tools_and_unplaceables_come_before_the_size_rows() {
    Assert.Equal(StorageClass.Kept, ClassOf(Facts(30) with { Kept = true }));
    Assert.Equal(
      StorageClass.Lean,
      ClassOf(Facts(30) with { UnderTools = true })
    );
    StorageSpec none = ExStorage.Classify(
      Facts(0) with {
        Unplaceable = "no shape",
      }
    );
    Assert.Equal(StorageClass.Exempt, none.Class);
    Assert.Equal("no shape", none.Reason);
  }

  #endregion

  #region Pose

  // Fails when the translation ignores where the box sits or what the turn did to it.
  [Fact]
  public void Pose_centres_and_floors() {
    Cuboidf bounds = new(1, 2, 3, 4, 7, 12);
    ModelTransform t = ExStorage.Pose(bounds, Cell);
    Cuboidf posed = ExStorage.Posed(bounds, t);

    Assert.Equal(8, (posed.X1 + posed.X2) / 2, 3);
    Assert.Equal(8, (posed.Z1 + posed.Z2) / 2, 3);
    Assert.Equal(0, posed.Y1, 3);
    Assert.Equal(3, posed.Y2 - posed.Y1, 3);
    Assert.Equal(9, posed.X2 - posed.X1, 3);
    Assert.Equal(5, posed.Z2 - posed.Z1, 3);
  }

  // Fails when a slot centre or floor other than the block's is ignored.
  [Fact]
  public void Pose_follows_the_slot_box() {
    Cuboidf slot = new(2, 4, 6, 10, 9, 12);
    Cuboidf bounds = Box(0, 0, 0, 3, 2, 6);
    Cuboidf posed = ExStorage.Posed(bounds, ExStorage.Pose(bounds, slot));

    Assert.Equal(6, (posed.X1 + posed.X2) / 2, 3);
    Assert.Equal(9, (posed.Z1 + posed.Z2) / 2, 3);
    Assert.Equal(4, posed.Y1, 3);
    Assert.Equal(6, posed.X2 - posed.X1, 3);
  }

  // Fails when a turn is not a multiple of 90 degrees: a square plan box would turn 45.
  [Fact]
  public void Pose_turns_in_quarters() {
    Cuboidf[] boxes =
    [
      Box(0, 0, 0, 5, 1, 5),
      Box(0, 0, 0, 3, 5, 9),
      Box(2, 1, 0, 9, 3, 5),
      Box(0, 0, 0, 4, 4, 4),
    ];
    foreach (Cuboidf box in boxes) {
      ModelTransform t = ExStorage.Pose(box, Cell);
      foreach (
        float angle in new[] { t.Rotation.X, t.Rotation.Y, t.Rotation.Z }
      )
        Assert.Equal(0, Math.Abs(angle) % 90, 3);
    }
  }

  #endregion

  #region Pile

  // Fails when layers round up or the capacity is capped below a full block (mutant: Math.Min(64,
  // perLayer * layers)).
  [Fact]
  public void Pile_capacity() {
    StorageSpec pigs = ExStorage.Classify(Facts(15.25, 2, 1, 0.9, 64));
    Assert.Equal(128, pigs.Capacity);
    Assert.Equal(16, pigs.Layers);
    Assert.Equal(16, ExStorage.Classify(Facts(12, 10, 1, 1, 64)).Capacity);
    Assert.Equal((8, 16), ExStorage.Pile(15.25, 2, 1, bar: true));
    Assert.Equal((1, 5), ExStorage.Pile(12, 10, 3, bar: false));
  }

  // Fails when the layer scale is set by the thickness or the layers are not counted into the height.
  [Fact]
  public void Pile_box_height() {
    StorageSpec pigs = ExStorage.Classify(Facts(15.25, 2, 1, 0.9, 64));
    Assert.Equal(0.125, pigs.CbScaleYByLayer, 6);
    Assert.Equal(0.5, ExStorage.BoxHeight(pigs, 64), 6);
    Assert.Equal(0.0625, ExStorage.BoxHeight(pigs, 1), 6);

    StorageSpec plates = ExStorage.Classify(Facts(12, 10, 2, 1, 64));
    Assert.Equal(1, plates.ItemsPerLayer);
    Assert.Equal(1.0, ExStorage.BoxHeight(plates, 8), 6);
  }

  // Fails when a pile whose thickness does not divide the block stops short of its top (mutant:
  // CollisionY2 y2, the thickness), or a full pile is not solid on top (mutant: UpSolid false).
  [Theory]
  [InlineData(15.25, 2, 1)]
  [InlineData(12, 4, 3)]
  [InlineData(9, 3, 2.5)]
  [InlineData(7, 6, 1.5)]
  public void A_full_pile_reaches_the_top_of_its_block(
    double a,
    double b,
    double c
  ) {
    StorageSpec pile = ExStorage.Classify(Facts(a, b, c, 1, 64));
    Assert.Equal(StorageClass.Pile, pile.Class);
    Assert.Equal(1.0, ExStorage.BoxHeight(pile, pile.Capacity), 6);
    Assert.True(pile.CollisionY2 * 16 >= c - 1e-6);
    Assert.True(pile.UpSolid);
  }

  // Fails when a class that cannot carry a block is marked solid on top (mutant: UpSolid true for
  // the quadrant row).
  [Fact]
  public void Only_a_pile_is_solid_on_top() {
    Assert.False(ExStorage.Classify(Facts(6, 6, 6, 1, 64)).UpSolid);
    Assert.False(ExStorage.Classify(Facts(8, 8)).UpSolid);
    Assert.False(ExStorage.Classify(Facts(16, 8.01)).UpSolid);
    Assert.False(
      ExStorage.Classify(Facts(30) with { UnderTools = true }).UpSolid
    );
  }

  private static double[] At(JArray elements, int i, string key) =>
    [.. elements[i][key]!.Select(v => (double)v)];

  // Fails when layers stop short of the top (mutant: y = layer * height), a pile's layers stop
  // turning (mutant: turned false) or a square plate pile turns (mutant: Crossed true).
  [Fact]
  public void The_pile_model_fills_its_block_layer_by_layer() {
    StorageFacts bars = Facts(9, 3, 2.5, 1, 64);
    StorageSpec spec = ExStorage.Classify(bars);
    var elements = (JArray)
      ExStorage.PileModel(bars, "metal", "game:t")["elements"]!;
    Assert.Equal(spec.Capacity, elements.Count);
    Assert.Equal(5, spec.ItemsPerLayer);
    Assert.Equal(6, spec.Layers);
    Assert.Equal(16, At(elements, elements.Count - 1, "to")[1], 3);
    Assert.Equal(13.5 / 5, At(elements, 5, "from")[1], 3);
    Assert.Equal(9, At(elements, 0, "to")[2] - At(elements, 0, "from")[2], 3);
    Assert.Equal(9, At(elements, 5, "to")[0] - At(elements, 5, "from")[0], 3);
    foreach (JToken e in elements) {
      Assert.InRange((double)e["from"]![0]!, 0, 16);
      Assert.InRange((double)e["to"]![2]!, 0, 16);
      Assert.Equal("#metal", (string?)e["faces"]!["up"]!["texture"]);
    }

    StorageFacts plates = Facts(7, 6, 1, 1, 64);
    var plated = (JArray)
      ExStorage.PileModel(plates, "metal", "game:t")["elements"]!;
    Assert.Equal(4 * 16, plated.Count);
    Assert.Equal(7, At(plated, 0, "to")[2] - At(plated, 0, "from")[2], 3);
    Assert.Equal(5.76, At(plated, 4, "to")[2] - At(plated, 4, "from")[2], 3);
    Assert.Throws<ArgumentException>(() =>
      ExStorage.PileModel(Facts(8, 8), "metal", "game:t")
    );
  }

  // Fails when a layer lies like the one below it (mutant: turned false), when only some layers turn
  // (mutant: layer % 2 == 1 replaced by layer == 1) or when a pile of a piece as wide as long turns
  // (mutant: Crossed true for every pile).
  [Theory]
  [InlineData(9, 3, 2.5, true)]
  [InlineData(7, 6, 1, true)]
  [InlineData(8, 8, 1, false)]
  [InlineData(12, 4, 1, true)]
  public void Every_layer_of_a_long_piece_turns_over_the_one_below(
    double a,
    double b,
    double c,
    bool crossed
  ) {
    StorageFacts facts = Facts(a, b, c, 1, 64);
    StorageSpec spec = ExStorage.Classify(facts);
    Assert.Equal(StorageClass.Pile, spec.Class);
    Assert.Equal(crossed, spec.Crossed);
    var elements = (JArray)
      ExStorage.PileModel(facts, "metal", "game:t")["elements"]!;
    for (int layer = 0; layer < spec.Layers; layer++) {
      int i = layer * spec.ItemsPerLayer;
      double dx = At(elements, i, "to")[0] - At(elements, i, "from")[0];
      double dz = At(elements, i, "to")[2] - At(elements, i, "from")[2];
      if (crossed)
        Assert.Equal(layer % 2 == 0, dz > dx);
      else
        Assert.Equal(
          At(elements, 0, "to")[0] - At(elements, 0, "from")[0],
          dx,
          3
        );
    }
  }

  #endregion

  #region Props

  // Fails when a pile's props lose a key the game reads for it (mutant: stackingCapacity not
  // written) or its box is the item's thickness (mutant: CollisionY2 y2).
  [Fact]
  public void A_pile_writes_its_whole_props() {
    StorageSpec pigs = ExStorage.Classify(Facts(15.25, 2, 1, 0.9, 64));
    JObject props = ExStorage.GroundProps(
      pigs,
      "game:sounds/block/ingot",
      "iiex:block/pile/pig",
      new System.Collections.Generic.Dictionary<string, string> {
        ["metal"] = "game:block/metal/ingot/iron",
      }
    );
    Assert.Equal("Stacking", (string?)props["layout"]);
    Assert.Equal("game:sounds/block/ingot", (string?)props["placeRemoveSound"]);
    Assert.True((bool)props["upSolid"]!);
    Assert.Equal("iiex:block/pile/pig", (string?)props["stackingModel"]);
    Assert.Equal(
      "game:block/metal/ingot/iron",
      (string?)props["stackingTextures"]!["metal"]
    );
    Assert.Equal(128, (int)props["stackingCapacity"]!);
    Assert.Equal(1, (int)props["transferQuantity"]!);
    Assert.Equal(4, (int)props["bulkTransferQuantity"]!);
    Assert.Equal(0.125, (double)props["cbScaleYByLayer"]!, 6);
    Assert.Equal(1.0 / 16, (double)props["collisionBox"]!["y2"]!, 6);
    Assert.Throws<ArgumentException>(() => ExStorage.GroundProps(pigs));
  }

  // Fails when a leaning tool loses the wall keys (mutant: the Lean branch dropped), a plain item
  // its box height, or a spec with no layout is written.
  [Fact]
  public void Lean_and_plain_props() {
    JObject lean = ExStorage.GroundProps(
      ExStorage.Classify(Facts(30) with { UnderTools = true })
    );
    Assert.Equal("WallHalves", (string?)lean["layout"]);
    Assert.True((bool)lean["ctrlKey"]!);
    Assert.Equal(1, (int)lean["wallOffY"]!);
    Assert.Equal(0.1, (double)lean["selectionBox"]!["y2"]!, 6);
    Assert.Equal(0, (double)lean["collisionBox"]!["x2"]!, 6);
    Assert.Equal(ExStorage.DefaultSound, (string?)lean["placeRemoveSound"]);

    JObject plain = ExStorage.GroundProps(
      ExStorage.Classify(Facts(16, 8.01, 3))
    );
    Assert.Equal("SingleCenter", (string?)plain["layout"]);
    Assert.False((bool)plain["upSolid"]!);
    Assert.Equal(3.0 / 16, (double)plain["collisionBox"]!["y2"]!, 6);
    Assert.Null(plain["stackingCapacity"]);
    Assert.Null(plain["ctrlKey"]);

    Assert.Throws<ArgumentException>(() =>
      ExStorage.GroundProps(ExStorage.Classify(Facts(30)))
    );
  }

  // Fails when the exemption is written under another key or a blank reason is let through
  // (mutant: the blank check dropped).
  [Fact]
  public void An_exemption_names_its_reason() {
    ExItemDef def = ExItemDef.Create("test", "thing");
    ExStorage.Exempt(def, "a work item, as vanilla's");
    Assert.Equal(
      "a work item, as vanilla's",
      (string?)def.ToJson()["attributes"]![ExStorage.ExemptKey]
    );
    Assert.Throws<ArgumentException>(() => ExStorage.Exempt(def, " "));
  }

  #endregion

  #region Scroll rack

  private static readonly Cuboidf Scroll = new(1.99f, 0, 7, 14, 2, 9.1f);

  // Fails when the rolled mesh is not centred where the slot matrix puts the slot's middle (mutant:
  // the Z target 0) or the long axis is left off X (mutant: identity turn kept).
  [Fact]
  public void A_rolled_sheet_lies_along_the_slot() {
    ModelTransform t = ExStorage.OnScrollRack(Scroll)!;
    Cuboidf posed = ExStorage.Posed(Scroll, t);
    Assert.Equal(0, (posed.X1 + posed.X2) / 2, 3);
    Assert.Equal(0, (posed.Y1 + posed.Y2) / 2, 3);
    Assert.Equal(16, (posed.Z1 + posed.Z2) / 2, 3);
    Assert.Equal(12.01, posed.X2 - posed.X1, 2);

    Cuboidf alongZ = Box(7, 0, 2, 2, 2, 12);
    Cuboidf turned = ExStorage.Posed(alongZ, ExStorage.OnScrollRack(alongZ)!);
    Assert.Equal(12, turned.X2 - turned.X1, 3);
  }

  // Fails when the fit check lets a flat sheet, an over-thick roll or an over-long one through
  // (mutant: each of the three checks dropped).
  [Fact]
  public void Only_what_fits_the_slot_goes_on_the_rack() {
    Assert.Null(ExStorage.OnScrollRack(Box(0, 0, 0, 16, 0.5f, 14)));
    Assert.Null(ExStorage.OnScrollRack(Box(0, 0, 0, 12, 4.01f, 2)));
    Assert.Null(ExStorage.OnScrollRack(Box(0, 0, 0, 16.01f, 2, 2)));
    Assert.NotNull(ExStorage.OnScrollRack(Box(0, 0, 0, 16, 4, 4)));
  }

  // Fails when the rack's flag, transform or rolled behaviour is not written, or a sheet that does
  // not fit is given them.
  [Fact]
  public void A_scroll_rack_item_gets_flag_pose_and_roll() {
    ExItemDef def = ExItemDef.Create("test", "sheet");
    ExStorage.ScrollRack(def, ExRolledSheet.DefaultShape, Scroll);
    JObject json = def.ToJson();
    Assert.True((bool)json["attributes"]!["scrollrackable"]!);
    Assert.Equal(
      ExStorage.OnScrollRack(Scroll)!.Translation.Z,
      (double)
        json["attributes"]!["onscrollrackTransform"]!["translation"]!["z"]!,
      3
    );
    JToken roll = json["behaviors"]!.Single();
    Assert.Equal("exlib.ExRolledSheet", (string?)roll["name"]);
    Assert.Equal(
      ExRolledSheet.DefaultShape,
      (string?)roll["properties"]!["rolledShape"]
    );
    Assert.Throws<ArgumentException>(() =>
      ExStorage.ScrollRack(
        ExItemDef.Create("test", "flat"),
        "x",
        Box(0, 0, 0, 16, 0.5f, 14)
      )
    );
  }

  #endregion

  #region Lean

  // Fails when the lean returns the lying pose.
  [Fact]
  public void Lean_stands_the_item() {
    Cuboidf bounds = Box(0, 0, 0, 12, 2, 1);
    ModelTransform t = ExStorage.Lean(bounds);
    Cuboidf posed = ExStorage.Posed(bounds, t);
    float height = posed.Y2 - posed.Y1;

    Assert.InRange(height, 11.5, 12.5);
    Assert.True(height > posed.X2 - posed.X1);
    Assert.True(height > posed.Z2 - posed.Z1);
    Assert.Equal(0, posed.Y1, 3);
    Assert.Equal(0, posed.Z1, 3);
    Assert.Equal(8, (posed.X1 + posed.X2) / 2, 3);
  }

  #endregion

  #region Shelf

  // Fails when the shelf rule picks a bigger slot than the smallest that holds the item.
  [Fact]
  public void Shelf_takes_the_smallest_slot_that_holds() {
    Cuboidf q = Box(0, 0, 0, 6, 6, 5);
    Cuboidf h = Box(0, 0, 0, 12, 6, 5);
    Cuboidf s = Box(0, 0, 0, 14, 6, 6);
    Assert.Equal("Quadrants", ExStorage.ShelfFor(6, 5, 5, q, h, s));
    Assert.Equal("Halves", ExStorage.ShelfFor(12, 5, 5, q, h, s));
    Assert.Equal("SingleCenter", ExStorage.ShelfFor(14, 6, 6, q, h, s));
    Assert.Null(ExStorage.ShelfFor(14.1, 6, 6, q, h, s));
    Assert.Null(ExStorage.ShelfFor(6, 5, 6.1, q, h, s));
  }

  #endregion

  #region ExFitsOneBlock

  private sealed class Sized(double length) : Item, IStoredSize {
    public double PosedLength(ItemStack stack) => length;
  }

  private static EnumHandling Placed(double length) {
    var world = new ExpandedLib.Testing.TestWorld();
    ExpandedLib.Testing.TestPlayer player = world.Player();
    player.Entity.Controls.ShiftKey = true;
    var item = new Sized(length);
    var slot = new DummySlot(new ItemStack(item));
    var behavior = new ExFitsOneBlock(item);
    var handHandling = EnumHandHandling.NotHandled;
    var handling = EnumHandling.PassThrough;
    behavior.OnHeldInteractStart(
      slot,
      player.Entity,
      new BlockSelection { Position = new BlockPos(0, 1, 0) },
      null!,
      true,
      ref handHandling,
      ref handling
    );
    return handling;
  }

  // Fails when a piece of exactly one block is refused or a longer one is let through.
  [Fact]
  public void Too_long_a_piece_is_refused() {
    Assert.Equal(EnumHandling.PreventSubsequent, Placed(17.5));
    Assert.Equal(EnumHandling.PassThrough, Placed(17));
  }

  #endregion
}
