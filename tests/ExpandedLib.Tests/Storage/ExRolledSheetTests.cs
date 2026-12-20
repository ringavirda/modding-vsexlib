using ExpandedLib.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NSubstitute;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace ExpandedLib.Tests;

/// <summary>
/// <see cref="ExRolledSheet"/>: the rolled mesh in a scroll rack, the item's own elsewhere.
/// </summary>
public class ExRolledSheetTests {
  private static readonly BlockPos At = new(1, 2, 3);

  private static (ExRolledSheet Sheet, ICoreClientAPI Api, ItemSlot Slot) Sheet(
    BlockEntity? there,
    string? shape = null
  ) {
    var item = new Item { Code = new AssetLocation("test", "diagram") };
    var sheet = new ExRolledSheet(item);
    sheet.Initialize(
      new JsonObject(
        shape == null ? new JObject() : new JObject { ["rolledShape"] = shape }
      )
    );
    var capi = Substitute.For<ICoreClientAPI>();
    capi.World.BlockAccessor.GetBlockEntity(At).Returns(there);
    var asset = Substitute.For<IAsset>();
    asset
      .ToObject<Shape>(Arg.Any<JsonSerializerSettings>())
      .Returns(new Shape { Textures = [] });
    capi.Assets.TryGet(
        Arg.Is<AssetLocation>(l =>
          l.ToString() == "game:shapes/item/lore/scroll-unbound.json"
        ),
        Arg.Any<bool>()
      )
      .Returns(asset);
    var rolled = new MeshData(4, 6);
    capi.Tesselator.When(t =>
        t.TesselateShape(
          Arg.Any<TesselationMetaData>(),
          Arg.Any<Shape>(),
          out Arg.Any<MeshData>()
        )
      )
      .Do(ci => ci[2] = rolled);
    sheet.OnLoaded(capi);
    return (sheet, capi, new DummySlot(new ItemStack(item)));
  }

  // Fails when the rack test is dropped and every container draws the roll (mutant: the
  // BlockEntityScrollRack check removed), or no position is read as a rack.
  [Fact]
  public void Rolled_only_in_a_scroll_rack() {
    var shelf = Sheet(new BlockEntityShelf());
    Assert.Null(shelf.Sheet.GenMesh(shelf.Slot, null!, At));
    Assert.Null(shelf.Sheet.GenMesh(shelf.Slot, null!, null));

    var rack = Sheet(new BlockEntityScrollRack());
    Assert.NotNull(rack.Sheet.GenMesh(rack.Slot, null!, At));
  }

  // Fails when the shape named in the properties is ignored (mutant: _shape left at the default).
  [Fact]
  public void The_rolled_shape_comes_from_the_properties() {
    var other = Sheet(new BlockEntityScrollRack(), "test:item/roll");
    Assert.Null(other.Sheet.GenMesh(other.Slot, null!, At));
    Assert.Equal(
      "test:diagram-test:item/roll",
      other.Sheet.GetMeshCacheKey(other.Slot)
    );

    var plain = Sheet(null);
    Assert.Equal(
      "test:diagram-" + ExRolledSheet.DefaultShape,
      plain.Sheet.GetMeshCacheKey(plain.Slot)
    );
  }
}
